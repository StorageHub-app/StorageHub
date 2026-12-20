using StorageHub.Contracts.Agent;
using System.Collections.Concurrent;
using StorageHub.Agent;
using StorageHub.Contracts.Results;
using StorageHub.Domain.Storage;
using StorageHub.Transfers;

namespace StorageHub.Agent.Transfers;

/// <summary>
/// Claims and executes the durable transfer queue with bounded concurrency. All state,
/// checkpoint, and renewal writes retain the store-issued lease fence and attempt identity.
/// </summary>
public sealed class TransferQueueAgentSubsystem
    : IAgentSubsystem, IActiveTransferCancellation, IActiveTransferProgress, IAsyncDisposable
{
    private readonly ITransferJobStore _store;
    private readonly ITransferEndpointConnector _connector;
    private readonly TransferQueueWorkerOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly string _ownerId;
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly SemaphoreSlim _claimGate = new(1, 1);

    /// <summary>
    /// Told, for each connection a transfer uses, when somebody cancels or pauses it while it runs.
    /// Stopping a read part way drops the session it was on, and whoever watches the connection
    /// needs to know that was asked for, or it reads as the connection failing.
    /// </summary>
    private readonly Action<Domain.Identifiers.ConnectionProfileId>? _onInterrupted;
    private readonly AdaptiveConcurrencyController _adaptiveConcurrency;

    /// <summary>
    /// Transfers running on each connection. Counted rather than held in a fixed-size semaphore so
    /// the per-connection limit can change while they run: a lower one only keeps new transfers
    /// from starting until the count has fallen under it. Taken only under the claim gate, given
    /// back under this lock.
    /// </summary>
    private readonly Dictionary<Domain.Identifiers.ConnectionProfileId, int> _connectionSlots = new();
    private int _perConnectionLimit;
    private readonly ConcurrentDictionary<Domain.Identifiers.TransferJobId, ActiveExecutionControl> _activeExecutions = new();
    private CancellationTokenSource? _lifetime;
    private Task[] _workers = [];
    private string? _lastInfrastructureFailure;
    private string? _lastLeaseLoss;
    private long _completed;
    private long _failed;
    private long _retried;
    private long _interrupted;
    private long _cancelled;
    private long _leaseLosses;
    private int _recoveredInterruptedCount;
    private int _activeExecutionCount;

    // Bumped whenever a connection slot frees or the limits change: the two things that can make
    // a connection that was full claimable again.
    private long _slotEpoch;

    // When a claim last found nothing with full connections left out, and the slot epoch then.
    // Read and written under the claim gate.
    private (long Epoch, DateTimeOffset At)? _fruitlessClaim;

    /// <summary>
    /// How long a claim that found nothing for the connections with room is trusted. Work queued
    /// for another connection meanwhile waits at most this long to start.
    /// </summary>
    private static readonly TimeSpan FruitlessClaimLifetime = TimeSpan.FromSeconds(2);
    private bool _initialized;
    private bool _started;
    private bool _disposed;

    public TransferQueueAgentSubsystem(
        ITransferJobStore store,
        ITransferEndpointConnector connector,
        TransferQueueWorkerOptions? options = null,
        TimeProvider? timeProvider = null,
        string? ownerId = null,
        Action<Domain.Identifiers.ConnectionProfileId>? onInterrupted = null)
    {
        _onInterrupted = onInterrupted;
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _connector = connector ?? throw new ArgumentNullException(nameof(connector));
        _options = options ?? new TransferQueueWorkerOptions();
        _options.Validate();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _adaptiveConcurrency = new AdaptiveConcurrencyController(
            _options.AdaptiveConcurrency,
            _options.MinimumConcurrency,
            _options.MaximumConcurrency,
            _timeProvider);
        _perConnectionLimit = _options.PerConnectionConcurrency;
        _ownerId = ownerId ?? $"storagehub-agent-{Guid.NewGuid():N}";
        if (string.IsNullOrWhiteSpace(_ownerId) || _ownerId.Length > 256 || _ownerId.Any(char.IsControl))
        {
            throw new ArgumentException(
                "The transfer worker owner ID must be at most 256 characters and contain no control characters.",
                nameof(ownerId));
        }
    }

    public string Name => "transfer queue";

    public bool CanRunInRecoveryMode => false;

    public int ActiveExecutionCount => Volatile.Read(ref _activeExecutionCount);

    public int RecoveredInterruptedCount => Volatile.Read(ref _recoveredInterruptedCount);

    public int CurrentConcurrencyLimit => _adaptiveConcurrency.CurrentLimit;

    public int MaximumConcurrencyLimit => _adaptiveConcurrency.MaximumLimit;

    public int PerConnectionLimit => Volatile.Read(ref _perConnectionLimit);

    /// <summary>
    /// Takes new concurrency limits while the queue runs. Nothing running is stopped: the limits
    /// decide only whether the next transfer may start, so a lower one takes effect as running
    /// transfers finish, and a higher one at the workers' next look at the queue.
    /// </summary>
    public void ApplyConcurrency(TransferConcurrencyLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        limits.Validate();
        lock (_connectionSlots)
        {
            Volatile.Write(ref _perConnectionLimit, limits.PerConnection);
        }

        _ = Interlocked.Increment(ref _slotEpoch);

        _adaptiveConcurrency.Reconfigure(limits.Adaptive, limits.Minimum, limits.Maximum);
    }

    /// <summary>
    /// Requests cancellation of a currently streaming attempt. The durable transition remains
    /// owned by that attempt and therefore retains its lease fence and revision CAS.
    /// </summary>
    /// <summary>
    /// Reads the live byte count for a transfer that is executing in this process, or null when the
    /// job is not currently running here. Durable checkpoints are written on a slow timer because
    /// they are a recovery control; reading the in-memory counter lets callers report progress
    /// immediately without making that timer any faster.
    /// </summary>
    public long? TryGetLiveProgressBytes(Domain.Identifiers.TransferJobId transferJobId) =>
        _activeExecutions.TryGetValue(transferJobId, out var active)
            ? active.Progress?.BytesTransferred
            : null;

    public long? TryGetLiveBytesPerSecond(Domain.Identifiers.TransferJobId transferJobId) =>
        _activeExecutions.TryGetValue(transferJobId, out var active)
            ? active.Progress?.BytesPerSecond()
            : null;

    public long? TryGetTotalLiveBytesPerSecond()
    {
        long? total = null;
        foreach (var active in _activeExecutions.Values)
        {
            if (active.Progress?.BytesPerSecond() is { } rate)
            {
                total = (total ?? 0) + rate;
            }
        }

        return total;
    }

    public ActiveTransferCancellationResult TryRequestActiveCancellation(
        Domain.Identifiers.TransferJobId transferJobId,
        long expectedRevision)
    {
        if (transferJobId.IsEmpty)
        {
            throw new ArgumentException("A transfer job ID is required.", nameof(transferJobId));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(expectedRevision);
        if (!_activeExecutions.TryGetValue(transferJobId, out var active))
        {
            return ActiveTransferCancellationResult.NotActive;
        }

        if (active.ExpectedRevision != expectedRevision)
        {
            return ActiveTransferCancellationResult.RevisionConflict;
        }

        // Said before the transfer is stopped: the session it is on is dropped as it stops.
        Interrupt(active);
        return active.RequestCancellation()
            ? ActiveTransferCancellationResult.Accepted
            : ActiveTransferCancellationResult.AlreadyRequested;
    }

    /// <summary>
    /// Stops a running transfer at its next safe point and leaves it paused, keeping what it staged
    /// so Retry goes on from there. A cancel already asked for wins: it is the stronger request.
    /// </summary>
    public ActiveTransferCancellationResult TryRequestActivePause(
        Domain.Identifiers.TransferJobId transferJobId,
        long expectedRevision)
    {
        if (transferJobId.IsEmpty)
        {
            throw new ArgumentException("A transfer job ID is required.", nameof(transferJobId));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(expectedRevision);
        if (!_activeExecutions.TryGetValue(transferJobId, out var active))
        {
            return ActiveTransferCancellationResult.NotActive;
        }

        if (active.ExpectedRevision != expectedRevision)
        {
            return ActiveTransferCancellationResult.RevisionConflict;
        }

        Interrupt(active);
        return active.RequestPause()
            ? ActiveTransferCancellationResult.Accepted
            : ActiveTransferCancellationResult.AlreadyRequested;
    }

    /// <summary>Tells whoever watches the connections that this transfer is about to be stopped on purpose.</summary>
    private void Interrupt(ActiveExecutionControl active)
    {
        foreach (var profile in active.Profiles)
        {
            try
            {
                _onInterrupted?.Invoke(profile);
            }
            catch (Exception)
            {
                // A courtesy to the connection cards; stopping the transfer does not depend on it.
            }
        }
    }

    public async Task<SubsystemInitializationResult> InitializeAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_initialized)
        {
            throw new InvalidOperationException("The transfer queue is already initialized.");
        }

        var recovered = await _store
            .RecoverInterruptedAsync(_timeProvider.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false);
        _ = Interlocked.Add(ref _recoveredInterruptedCount, recovered);
        _initialized = true;
        return SubsystemInitializationResult.Ready();
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_initialized)
            {
                throw new InvalidOperationException("The transfer queue must be initialized before it is started.");
            }

            if (_started)
            {
                throw new InvalidOperationException("The transfer queue is already started.");
            }

            _lifetime = new CancellationTokenSource();
            // Every worker the largest limit could use, started now: one past the current limit
            // only waits, so raising the limit later needs nothing more than the limit.
            _workers = Enumerable.Range(0, AdaptiveConcurrencyController.AbsoluteMaximum)
                .Select(index => Task.Run(() => WorkerLoopAsync(index, _lifetime.Token), CancellationToken.None))
                .ToArray();
            _started = true;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_disposed)
        {
            return;
        }

        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_started)
            {
                return;
            }

            _lifetime!.Cancel();
            await Task.WhenAll(_workers).WaitAsync(cancellationToken).ConfigureAwait(false);
            _workers = [];
            _lifetime.Dispose();
            _lifetime = null;
            _started = false;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <summary>Claims and fully processes at most one due transfer.</summary>
    public async ValueTask<bool> RunClaimOnceAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_initialized)
        {
            throw new InvalidOperationException("The transfer queue must be initialized before claiming work.");
        }

        TransferJobClaim? claim;
        ConnectionSlotLease? claimedSlots = null;

        // Choosing a job, claiming it and taking its connection slots happen as one step. Done
        // apart, a worker could claim a job for a connection that had just filled and then wait on
        // it for as long as the transfers there ran, holding the claim, while jobs for idle
        // connections stayed queued. The claim itself is a short write the store serialises
        // anyway, so this costs nothing.
        await _claimGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var recoveryObservedAt = _timeProvider.GetUtcNow();
            var recovered = await _store.RecoverInterruptedAsync(recoveryObservedAt, cancellationToken)
                .ConfigureAwait(false);
            _ = Interlocked.Add(ref _recoveredInterruptedCount, recovered);
            // The limit counts what runs, not which worker asks. Lowered while transfers run,
            // a worker that finished could otherwise start another beside ones that have not, so
            // nothing new starts until the running ones are under the limit. Counted under this
            // gate, with the claim, so two workers cannot both see room for one.
            if (Volatile.Read(ref _activeExecutionCount) >= _adaptiveConcurrency.CurrentLimit)
            {
                return false;
            }

            // Recovery can wait behind durable-store work. A claim must start from a fresh
            // observation or a slow recovery could issue a lease that is already expired.
            var claimObservedAt = _timeProvider.GetUtcNow();
            var excluded = FullConnections();
            var epoch = Interlocked.Read(ref _slotEpoch);

            // With a connection full, the pending rows for it all have to be read past to find
            // none for anyone else -- 45 ms at 50,000 queued -- and every idle worker asked again
            // each second, one at a time through this gate, so a slot that freed waited behind
            // them. Nothing for anybody else a moment ago, and no slot freed since, is still
            // nothing.
            if (excluded.Length > 0 && _fruitlessClaim is { } fruitless && fruitless.Epoch == epoch &&
                claimObservedAt - fruitless.At < FruitlessClaimLifetime)
            {
                return false;
            }

            claim = await _store.TryClaimNextAsync(
                new TransferClaimRequest(_ownerId, claimObservedAt, _options.LeaseDuration)
                {
                    ExcludedProfileIds = excluded,
                },
                cancellationToken).ConfigureAwait(false);
            _fruitlessClaim = claim is null && excluded.Length > 0 ? (epoch, claimObservedAt) : null;
            Volatile.Write(ref _lastInfrastructureFailure, null);
            if (claim is not null)
            {
                // Never waits: the connections were checked above under the same gate, and
                // nothing else takes a slot without it.
                claimedSlots = AcquireConnectionSlots(
                    claim.Job.Intent.Source.ProfileId,
                    claim.Job.Intent.Destination.ProfileId);
                _ = Interlocked.Increment(ref _activeExecutionCount);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            Volatile.Write(ref _lastInfrastructureFailure, "The durable transfer queue could not claim work.");
            throw;
        }
        finally
        {
            _ = _claimGate.Release();
        }

        if (claim is null || claimedSlots is null)
        {
            return false;
        }

        await using var connectionLease = claimedSlots;

        var succeeded = false;
        try
        {
            try
            {
                succeeded = await ExecuteClaimAsync(claim, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                Volatile.Write(
                    ref _lastInfrastructureFailure,
                    "The transfer worker could not persist or execute a claimed job.");
                throw;
            }

            return true;
        }
        finally
        {
            if (succeeded)
            {
                _adaptiveConcurrency.ReportSuccess(claim.Job.Intent.ExpectedLength ?? 0);
            }
            else if (!cancellationToken.IsCancellationRequested)
            {
                _adaptiveConcurrency.ReportFailure();
            }

            _ = Interlocked.Decrement(ref _activeExecutionCount);
        }
    }

    public Task<SubsystemHealth> CheckHealthAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_initialized)
        {
            return Task.FromResult(SubsystemHealth.Unhealthy("The transfer queue is not initialized."));
        }

        var infrastructure = Volatile.Read(ref _lastInfrastructureFailure);
        if (infrastructure is not null)
        {
            return Task.FromResult(SubsystemHealth.Degraded(infrastructure));
        }

        var leaseLoss = Volatile.Read(ref _lastLeaseLoss);
        if (leaseLoss is not null)
        {
            return Task.FromResult(SubsystemHealth.Degraded(leaseLoss));
        }

        return Task.FromResult(SubsystemHealth.Healthy(string.Create(
            provider: null,
            $"Transfer queue healthy; active={ActiveExecutionCount}, concurrency={CurrentConcurrencyLimit}/{MaximumConcurrencyLimit}, per-connection={PerConnectionLimit}, completed={Interlocked.Read(ref _completed)}, failed={Interlocked.Read(ref _failed)}, retried={Interlocked.Read(ref _retried)}, interrupted={Interlocked.Read(ref _interrupted)}, cancelled={Interlocked.Read(ref _cancelled)}, lease-lost={Interlocked.Read(ref _leaseLosses)}, recovered={RecoveredInterruptedCount}.")));
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        _disposed = true;
        lock (_connectionSlots)
        {
            _connectionSlots.Clear();
        }

        _lifecycleGate.Dispose();
        _claimGate.Dispose();
    }

    private async Task WorkerLoopAsync(int workerIndex, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            if (workerIndex >= _adaptiveConcurrency.CurrentLimit)
            {
                await DelayForNextPollAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            var claimed = false;
            try
            {
                claimed = await RunClaimOnceAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                // A safe health diagnostic has already been recorded. Polling retries.
            }

            if (claimed)
            {
                continue;
            }

            await DelayForNextPollAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task DelayForNextPollAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(_options.PollInterval, _timeProvider, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>The connections already running as many transfers as they are allowed.</summary>
    private string[] FullConnections()
    {
        lock (_connectionSlots)
        {
            var limit = _perConnectionLimit;
            return
            [
                .. _connectionSlots
                    .Where(slot => slot.Value >= limit)
                    .Select(static slot => slot.Key.ToString()),
            ];
        }
    }

    /// <summary>
    /// Counts the transfer against its connections. Never waits: the claim that chose it excluded
    /// full connections under the same claim gate, and nothing else takes a slot without it.
    /// </summary>
    private ConnectionSlotLease AcquireConnectionSlots(
        Domain.Identifiers.ConnectionProfileId source,
        Domain.Identifiers.ConnectionProfileId destination)
    {
        Domain.Identifiers.ConnectionProfileId[] ids = source == destination ? [source] : [source, destination];
        lock (_connectionSlots)
        {
            foreach (var id in ids)
            {
                _connectionSlots[id] = _connectionSlots.GetValueOrDefault(id) + 1;
            }
        }

        return new ConnectionSlotLease(this, ids);
    }

    private void ReleaseConnectionSlots(IReadOnlyList<Domain.Identifiers.ConnectionProfileId> ids)
    {
        _ = Interlocked.Increment(ref _slotEpoch);
        lock (_connectionSlots)
        {
            foreach (var id in ids)
            {
                var remaining = _connectionSlots.GetValueOrDefault(id) - 1;
                if (remaining > 0)
                {
                    _connectionSlots[id] = remaining;
                }
                else
                {
                    _ = _connectionSlots.Remove(id);
                }
            }
        }
    }

    private async Task<bool> ExecuteClaimAsync(TransferJobClaim claim, CancellationToken hostCancellationToken)
    {
        var context = new ClaimContext(claim);
        if (!await ClearPriorCheckpointAsync(context, hostCancellationToken).ConfigureAwait(false))
        {
            RecordLeaseLoss();
            return false;
        }

        if (!await TryTransitionAsync(context, TransferState.Connecting, cancellationToken: hostCancellationToken)
                .ConfigureAwait(false))
        {
            RecordLeaseLoss();
            return false;
        }

        ITransferEndpointConnection? sourceConnection = null;
        ITransferEndpointConnection? destinationConnection = null;
        try
        {
            var source = await OpenEndpointAsync(
                context,
                context.Job.Intent.Source,
                hostCancellationToken).ConfigureAwait(false);
            if (source is null)
            {
                return false;
            }

            sourceConnection = source;
            var destination = await OpenEndpointAsync(
                context,
                context.Job.Intent.Destination,
                hostCancellationToken).ConfigureAwait(false);
            if (destination is null)
            {
                return false;
            }

            destinationConnection = destination;
            if (!await TryTransitionAsync(context, TransferState.Transferring, cancellationToken: hostCancellationToken)
                    .ConfigureAwait(false))
            {
                RecordLeaseLoss();
                return false;
            }

            using var executionLifetime = CancellationTokenSource.CreateLinkedTokenSource(hostCancellationToken);
            var activeControl = new ActiveExecutionControl(context.Job.State.Revision, executionLifetime)
            {
                Profiles = [context.Job.Intent.Source.ProfileId, context.Job.Intent.Destination.ProfileId],
            };
            if (!_activeExecutions.TryAdd(context.Lease.TransferJobId, activeControl))
            {
                throw new InvalidOperationException("The transfer already has an active local execution.");
            }

            var progress = new LatestTransferProgress(_timeProvider);
            activeControl.Progress = progress;
            var leaseMonitor = MonitorLeaseAsync(context.Lease, executionLifetime);
            var checkpointMonitor = MonitorCheckpointAsync(context, progress, executionLifetime);
            StorageResult<TransferExecutionReport>? executionResult = null;
            Exception? unexpectedFailure = null;
            MonitorOutcome leaseOutcome;
            MonitorOutcome checkpointOutcome;
            try
            {
                try
                {
                    executionResult = await TransferExecutor.ExecuteAsync(
                        context.Job.Intent,
                        sourceConnection.Session,
                        destinationConnection.Session,
                        // Non-atomic writes are allowed, as a sync profile can allow them: the
                        // person confirmed this copy, and the executor still looks before it
                        // writes. Without it nothing could be uploaded to SFTP or FTP at all,
                        // since neither can create a file atomically. An endpoint that can is
                        // written atomically as before.
                        //
                        // Resumable wherever both ends can: an interruption keeps what was
                        // staged and the retry sends the rest, unless somebody cancelled the
                        // transfer, whose staged bytes nobody will continue.
                        new TransferExecutionOptions(
                            Overwrite: context.Job.Intent.ReplaceExisting ||
                                       context.Job.Intent.ExpectedDestinationVersionId is not null ||
                                       context.Job.Intent.ExpectedDestinationEntityTag is not null,
                            BufferSize: _options.BufferSize,
                            AllowNonAtomicDestinationWrites: true,
                            Resumable: true,
                            DiscardStagedOnCancellation: () => activeControl.IsCancellationRequestedByUser,
                            ResumeReady: point =>
                            {
                                context.ResumePoint = point;
                                progress.StartFrom(point.ResumedBytes);
                            }),
                        progress,
                        executionLifetime.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (executionLifetime.IsCancellationRequested)
                {
                }
                catch (Exception)
                {
                    unexpectedFailure = new InvalidOperationException("The transfer executor failed unexpectedly.");
                }
                finally
                {
                    executionLifetime.Cancel();
                }

                leaseOutcome = await leaseMonitor.ConfigureAwait(false);
                checkpointOutcome = await checkpointMonitor.ConfigureAwait(false);
            }
            finally
            {
                _ = _activeExecutions.TryRemove(context.Lease.TransferJobId, out _);
            }

            if (leaseOutcome == MonitorOutcome.LeaseLost || checkpointOutcome == MonitorOutcome.LeaseLost)
            {
                RecordLeaseLoss();
                return false;
            }

            if (leaseOutcome == MonitorOutcome.InfrastructureFailure ||
                checkpointOutcome == MonitorOutcome.InfrastructureFailure)
            {
                Volatile.Write(
                    ref _lastInfrastructureFailure,
                    "The transfer worker could not maintain its durable execution lease or checkpoint.");
                return false;
            }

            if (executionResult is null)
            {
                if (activeControl.IsCancellationRequestedByUser)
                {
                    await TransitionCancelledAsync(context).ConfigureAwait(false);
                    return false;
                }

                if (activeControl.IsPauseRequestedByUser)
                {
                    await TransitionPausedAsync(context).ConfigureAwait(false);
                    return false;
                }

                if (hostCancellationToken.IsCancellationRequested)
                {
                    await TransitionInterruptedAsync(context).ConfigureAwait(false);
                    return false;
                }

                await TransitionUncertainAsync(context, unexpectedFailure is null
                    ? "Transfer execution was cancelled after its ownership monitor stopped."
                    : "The transfer executor stopped unexpectedly after provider I/O began.").ConfigureAwait(false);
                return false;
            }

            if (executionResult.IsFailure)
            {
                await HandleExecutionFailureAsync(context, executionResult.Error).ConfigureAwait(false);
                return false;
            }

            using var completionTimeout = CreateStoreWriteTimeout();
            if (!await SaveLatestCheckpointAsync(context, progress.BytesTransferred, completionTimeout.Token)
                    .ConfigureAwait(false))
            {
                RecordLeaseLoss();
                return false;
            }

            if (!await TryTransitionAsync(
                    context,
                    TransferState.Verifying,
                    cancellationToken: completionTimeout.Token).ConfigureAwait(false) ||
                !await TryTransitionAsync(
                    context,
                    TransferState.Finalizing,
                    cancellationToken: completionTimeout.Token).ConfigureAwait(false) ||
                !await TryTransitionAsync(
                    context,
                    TransferState.Completed,
                    cancellationToken: completionTimeout.Token).ConfigureAwait(false))
            {
                RecordLeaseLoss();
                return false;
            }

            _ = Interlocked.Increment(ref _completed);
            Volatile.Write(ref _lastLeaseLoss, null);
            return true;
        }
        finally
        {
            if (destinationConnection is not null)
            {
                await destinationConnection.DisposeAsync().ConfigureAwait(false);
            }

            if (sourceConnection is not null)
            {
                await sourceConnection.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private async ValueTask<ITransferEndpointConnection?> OpenEndpointAsync(
        ClaimContext context,
        StorageAddress address,
        CancellationToken cancellationToken)
    {
        StorageResult<ITransferEndpointConnection> opened;
        try
        {
            opened = await _connector.OpenAsync(address, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await TransitionInterruptedAsync(context).ConfigureAwait(false);
            return null;
        }
        catch (Exception)
        {
            await HandleConnectionFailureAsync(context, new StorageFailure(
                "transfer.connection.unexpected",
                StorageFailureKind.Unexpected,
                "The runtime connection could not be opened.")).ConfigureAwait(false);
            return null;
        }

        if (opened.IsSuccess)
        {
            return opened.Value;
        }

        await HandleConnectionFailureAsync(context, opened.Error).ConfigureAwait(false);
        return null;
    }

    private async Task HandleConnectionFailureAsync(ClaimContext context, StorageFailure failure)
    {
        if (failure.Code.StartsWith("storage.trust.", StringComparison.Ordinal))
        {
            if (!await TryTransitionAsync(
                context,
                TransferState.BlockedTrust,
                TransferStatusCode.TrustRequired,
                SafeError("transfer.trust.required", "Endpoint trust approval is required."))
                .ConfigureAwait(false))
            {
                RecordLeaseLoss();
            }

            return;
        }

        if (failure.Kind == StorageFailureKind.Unauthorized ||
            failure.Code.StartsWith("storage.credential.", StringComparison.Ordinal))
        {
            if (!await TryTransitionAsync(
                context,
                TransferState.BlockedCredential,
                TransferStatusCode.CredentialUnavailable,
                SafeError("transfer.credential.unavailable", "A required endpoint credential is unavailable."))
                .ConfigureAwait(false))
            {
                RecordLeaseLoss();
            }

            return;
        }

        await RetryOrFailAsync(context, failure).ConfigureAwait(false);
    }

    private async Task HandleExecutionFailureAsync(ClaimContext context, StorageFailure failure)
    {
        if (failure.Code is "transfer.move.cleanup_failed" or "transfer.promote.failed" ||
            failure.Kind is StorageFailureKind.Integrity or StorageFailureKind.Conflict)
        {
            await TransitionUncertainAsync(
                context,
                "Provider side effects require reconciliation before this transfer can continue.")
                .ConfigureAwait(false);
            return;
        }

        await RetryOrFailAsync(context, failure).ConfigureAwait(false);
    }

    private async Task RetryOrFailAsync(ClaimContext context, StorageFailure failure)
    {
        if (failure.IsTransient && context.Lease.Attempt < _options.MaximumAttempts)
        {
            var now = NextTransitionTime(context.Job.State);
            var retryAt = now.Add(CalculateRetryDelay(context.Lease.Attempt));
            if (await TryTransitionAsync(
                    context,
                    TransferState.Retrying,
                    error: SafeError("transfer.retry.transient", "A transient endpoint failure will be retried."),
                    retryAt: retryAt,
                    transitionedAtUtc: now).ConfigureAwait(false))
            {
                _ = Interlocked.Increment(ref _retried);
            }
            else
            {
                RecordLeaseLoss();
            }

            return;
        }

        if (await TryTransitionAsync(
                context,
                TransferState.Failed,
                TransferStatusCode.ProviderFailure,
                SafeError("transfer.provider.failed", DescribeFailure(failure)))
                .ConfigureAwait(false))
        {
            _ = Interlocked.Increment(ref _failed);
        }
        else
        {
            RecordLeaseLoss();
        }
    }

    private async Task TransitionInterruptedAsync(ClaimContext context)
    {
        using var storeWriteTimeout = CreateStoreWriteTimeout();
        if (await TryTransitionAsync(
                context,
                TransferState.Interrupted,
                TransferStatusCode.Interrupted,
                SafeError("transfer.worker.stopped", "The transfer owner stopped before completion."),
                cancellationToken: storeWriteTimeout.Token).ConfigureAwait(false))
        {
            _ = Interlocked.Increment(ref _interrupted);
        }
        else
        {
            RecordLeaseLoss();
        }
    }

    private async Task TransitionCancelledAsync(ClaimContext context)
    {
        using var storeWriteTimeout = CreateStoreWriteTimeout();
        if (await TryTransitionAsync(
                context,
                TransferState.Cancelled,
                cancellationToken: storeWriteTimeout.Token).ConfigureAwait(false))
        {
            _ = Interlocked.Increment(ref _cancelled);
        }
        else
        {
            RecordLeaseLoss();
        }
    }

    /// <summary>
    /// Leaves a transfer somebody paused where it stopped. Its staged bytes are kept, since only a
    /// cancel discards them, so a Retry resumes it wherever both ends can.
    /// </summary>
    private async Task TransitionPausedAsync(ClaimContext context)
    {
        using var storeWriteTimeout = CreateStoreWriteTimeout();
        if (!await TryTransitionAsync(
                context,
                TransferState.Paused,
                cancellationToken: storeWriteTimeout.Token).ConfigureAwait(false))
        {
            RecordLeaseLoss();
        }
    }

    private async Task TransitionUncertainAsync(ClaimContext context, string summary)
    {
        using var storeWriteTimeout = CreateStoreWriteTimeout();
        if (await TryTransitionAsync(
                context,
                TransferState.NeedsReconciliation,
                TransferStatusCode.StateUncertain,
                SafeError("transfer.state.uncertain", summary),
                cancellationToken: storeWriteTimeout.Token).ConfigureAwait(false))
        {
            _ = Interlocked.Increment(ref _failed);
        }
        else
        {
            RecordLeaseLoss();
        }
    }

    private async ValueTask<bool> TryTransitionAsync(
        ClaimContext context,
        TransferState nextState,
        TransferStatusCode statusCode = TransferStatusCode.None,
        TransferSafeError? error = null,
        DateTimeOffset? retryAt = null,
        DateTimeOffset? transitionedAtUtc = null,
        CancellationToken cancellationToken = default)
    {
        var observedAt = transitionedAtUtc ?? NextTransitionTime(context.Job.State);
        var result = await _store.TryTransitionAsync(
            new TransferStateTransitionRequest(
                context.Lease,
                context.Job.State.Revision,
                nextState,
                observedAt,
                statusCode,
                error,
                retryAt),
            cancellationToken).ConfigureAwait(false);
        if (result.Status != TransferStoreMutationStatus.Applied)
        {
            return false;
        }

        context.Job = result.Value!;
        return true;
    }

    private async ValueTask<bool> ClearPriorCheckpointAsync(
        ClaimContext context,
        CancellationToken cancellationToken)
    {
        var existing = await _store.FindCheckpointAsync(
            context.Lease.TransferJobId,
            cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            return true;
        }

        var result = await _store.TryClearCheckpointAsync(
            new TransferCheckpointClearRequest(
                context.Lease,
                existing.Version,
                NextTransitionTime(context.Job.State)),
            cancellationToken).ConfigureAwait(false);
        return result == TransferStoreMutationStatus.Applied;
    }

    private async Task<MonitorOutcome> MonitorLeaseAsync(
        TransferJobLease lease,
        CancellationTokenSource executionLifetime)
    {
        var currentExpiry = lease.ExpiresAtUtc;
        try
        {
            while (!executionLifetime.IsCancellationRequested)
            {
                await Task.Delay(
                    _options.LeaseRenewalInterval,
                    _timeProvider,
                    executionLifetime.Token).ConfigureAwait(false);
                var renewedAt = _timeProvider.GetUtcNow();
                if (renewedAt >= currentExpiry)
                {
                    executionLifetime.Cancel();
                    return MonitorOutcome.LeaseLost;
                }

                var renewal = await _store.TryRenewLeaseAsync(
                    new TransferLeaseRenewal(lease, renewedAt, renewedAt.Add(_options.LeaseDuration)),
                    executionLifetime.Token).ConfigureAwait(false);
                if (renewal.Status != TransferStoreMutationStatus.Applied)
                {
                    executionLifetime.Cancel();
                    return MonitorOutcome.LeaseLost;
                }

                currentExpiry = renewal.Value!.ExpiresAtUtc;
            }

            return MonitorOutcome.Stopped;
        }
        catch (OperationCanceledException) when (executionLifetime.IsCancellationRequested)
        {
            return MonitorOutcome.Stopped;
        }
        catch (Exception)
        {
            executionLifetime.Cancel();
            return MonitorOutcome.InfrastructureFailure;
        }
    }

    private async Task<MonitorOutcome> MonitorCheckpointAsync(
        ClaimContext context,
        LatestTransferProgress progress,
        CancellationTokenSource executionLifetime)
    {
        long lastSaved = -1;
        try
        {
            while (!executionLifetime.IsCancellationRequested)
            {
                await Task.Delay(
                    _options.CheckpointInterval,
                    _timeProvider,
                    executionLifetime.Token).ConfigureAwait(false);
                var latest = progress.BytesTransferred;
                if (latest == lastSaved)
                {
                    continue;
                }

                if (!await SaveLatestCheckpointAsync(context, latest, executionLifetime.Token)
                        .ConfigureAwait(false))
                {
                    executionLifetime.Cancel();
                    return MonitorOutcome.LeaseLost;
                }

                lastSaved = latest;
            }

            return MonitorOutcome.Stopped;
        }
        catch (OperationCanceledException) when (executionLifetime.IsCancellationRequested)
        {
            return MonitorOutcome.Stopped;
        }
        catch (Exception)
        {
            executionLifetime.Cancel();
            return MonitorOutcome.InfrastructureFailure;
        }
    }

    private async ValueTask<bool> SaveLatestCheckpointAsync(
        ClaimContext context,
        long bytesTransferred,
        CancellationToken cancellationToken)
    {
        var expectedLength = context.Job.Intent.ExpectedLength;
        if (expectedLength is { } length)
        {
            bytesTransferred = Math.Min(bytesTransferred, length);
        }

        // A resumable transfer records where its staged bytes are, as the source looked when they
        // were read. The next attempt does not depend on it -- the endpoint measures what is
        // staged -- but it says what an interrupted transfer has to continue from.
        var resume = context.ResumePoint;
        var checkpoint = TransferCheckpoint.Create(
            context.Lease.TransferJobId,
            context.Lease.Attempt,
            Math.Max(0, bytesTransferred),
            expectedLength,
            resume?.Source ?? context.Job.Intent.Source,
            CreateCheckpointDestination(context.Job.Intent),
            resume is null ? TransferResumeMode.None : TransferResumeMode.Offset,
            sourceDigest: context.Job.Intent.ExpectedSourceDigest is null
                ? null
                : new TransferContentDigest(
                    context.Job.Intent.ExpectedSourceDigest.AlgorithmName,
                    context.Job.Intent.ExpectedSourceDigest.Value),
            providerResumeId: resume?.ResumeToken,
            completedParts: [],
            NextTransitionTime(context.Job.State));
        var saved = await _store.TrySaveCheckpointAsync(
            new TransferCheckpointWriteRequest(context.Lease, checkpoint, context.CheckpointVersion),
            cancellationToken).ConfigureAwait(false);
        if (saved.Status != TransferStoreMutationStatus.Applied)
        {
            return false;
        }

        context.CheckpointVersion = saved.Value!.Version;
        return true;
    }

    private static StorageAddress CreateCheckpointDestination(TransferIntent intent)
    {
        if (intent.ExpectedDestinationVersionId is null &&
            intent.ExpectedDestinationEntityTag is null)
        {
            return intent.Destination;
        }

        var staging = intent.Destination.Parent.Append($".storagehub-{intent.TransferJobId.Value:N}.staging");
        return staging.IsSuccess ? staging.Value : intent.Destination;
    }

    private TimeSpan CalculateRetryDelay(int attempt)
    {
        var exponent = Math.Min(30, Math.Max(0, attempt - 1));
        var multiplier = 1L << exponent;
        var ticks = _options.InitialRetryDelay.Ticks > long.MaxValue / multiplier
            ? long.MaxValue
            : _options.InitialRetryDelay.Ticks * multiplier;
        return TimeSpan.FromTicks(Math.Min(ticks, _options.MaximumRetryDelay.Ticks));
    }

    private DateTimeOffset NextTransitionTime(TransferStateSnapshot current)
    {
        var now = _timeProvider.GetUtcNow();
        return now < current.TransitionedAtUtc ? current.TransitionedAtUtc : now;
    }

    /// <summary>
    /// Deadline for a terminal state write. These writes intentionally do not observe the host
    /// token — abandoning one would leave the job in an ambiguous state — so they carry their own
    /// bound to keep a wedged store from hanging the worker and blocking shutdown.
    /// </summary>
    private CancellationTokenSource CreateStoreWriteTimeout() => new(_options.StoreWriteTimeout);

    private void RecordLeaseLoss()
    {
        _ = Interlocked.Increment(ref _leaseLosses);
        Volatile.Write(
            ref _lastLeaseLoss,
            "A transfer lost its durable lease; the stale worker did not record completion.");
    }

    private static TransferSafeError SafeError(string code, string summary) => new(code, summary);

    /// <summary>
    /// Why a transfer failed, in the words of the endpoint that refused it.
    /// </summary>
    /// <remarks>
    /// Every failure used to be stored as "The transfer could not be completed safely." and nothing
    /// else, so the queue, the job and the log all said the same and nobody could tell a refused
    /// write from a missing folder. A storage failure's message is safe to show by contract, so it
    /// goes after the sentence, as 1.x showed the server's reason.
    /// </remarks>
    internal static string DescribeFailure(StorageFailure failure)
    {
        const string Generic = "The transfer could not be completed safely.";
        var reason = new string(failure.Message.Where(static character => !char.IsControl(character)).ToArray()).Trim();
        if (reason.Length == 0) return Generic;
        var summary = $"{Generic} {reason}";
        return summary.Length <= 1_024 ? summary : summary[..1_021] + "...";
    }

    private sealed class ClaimContext(TransferJobClaim claim)
    {
        public TransferJobLease Lease { get; } = claim.Lease;
        public DurableTransferJob Job { get; set; } = claim.Job;
        public long? CheckpointVersion { get; set; }

        /// <summary>Where a resumable execution stages its bytes, once the executor has said.</summary>
        public TransferResumePoint? ResumePoint { get; set; }
    }

    private sealed class LatestTransferProgress(TimeProvider timeProvider) : IProgress<TransferProgress>
    {
        private readonly TransferRateMeter _rate = new(timeProvider);
        private long _bytesTransferred;

        public long BytesTransferred => Interlocked.Read(ref _bytesTransferred);

        public long? BytesPerSecond() => _rate.BytesPerSecond();

        /// <summary>
        /// Counts from what an earlier attempt staged, which this one does not send again, and
        /// measures the speed from there.
        /// </summary>
        public void StartFrom(long resumedBytes)
        {
            if (resumedBytes <= 0)
            {
                return;
            }

            _rate.Restart(resumedBytes);
            Report(new TransferProgress(resumedBytes, null));
        }

        public void Report(TransferProgress value)
        {
            if (value.BytesTransferred < 0)
            {
                return;
            }

            _rate.Record(value.BytesTransferred);

            while (true)
            {
                var current = Interlocked.Read(ref _bytesTransferred);
                if (value.BytesTransferred <= current ||
                    Interlocked.CompareExchange(
                        ref _bytesTransferred,
                        value.BytesTransferred,
                        current) == current)
                {
                    return;
                }
            }
        }
    }

    private sealed class ActiveExecutionControl(
        long expectedRevision,
        CancellationTokenSource executionLifetime)
    {
        private int _cancellationRequestedByUser;
        private int _pauseRequestedByUser;

        /// <summary>The connections this execution reads from and writes to.</summary>
        public Domain.Identifiers.ConnectionProfileId[] Profiles { get; init; } = [];

        public long ExpectedRevision { get; } = expectedRevision;

        /// <summary>
        /// The live byte counter for this execution, published so that callers can read progress
        /// without waiting for the next durable checkpoint to be written.
        /// </summary>
        public LatestTransferProgress? Progress { get; set; }

        public bool IsCancellationRequestedByUser =>
            Volatile.Read(ref _cancellationRequestedByUser) != 0;

        public bool RequestCancellation()
        {
            if (Interlocked.Exchange(ref _cancellationRequestedByUser, 1) != 0)
            {
                return false;
            }

            executionLifetime.Cancel();
            return true;
        }

        public bool IsPauseRequestedByUser =>
            Volatile.Read(ref _pauseRequestedByUser) != 0;

        public bool RequestPause()
        {
            if (IsCancellationRequestedByUser || Interlocked.Exchange(ref _pauseRequestedByUser, 1) != 0)
            {
                return false;
            }

            executionLifetime.Cancel();
            return true;
        }
    }

    private sealed class ConnectionSlotLease(
        TransferQueueAgentSubsystem owner,
        IReadOnlyList<Domain.Identifiers.ConnectionProfileId> ids) : IAsyncDisposable
    {
        private IReadOnlyList<Domain.Identifiers.ConnectionProfileId>? _ids = ids;

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _ids, null) is { } held)
            {
                owner.ReleaseConnectionSlots(held);
            }

            return ValueTask.CompletedTask;
        }
    }

    private enum MonitorOutcome
    {
        Stopped,
        LeaseLost,
        InfrastructureFailure
    }
}

public enum ActiveTransferCancellationResult
{
    NotActive,
    RevisionConflict,
    Accepted,
    AlreadyRequested
}

public interface IActiveTransferCancellation
{
    ActiveTransferCancellationResult TryRequestActiveCancellation(
        Domain.Identifiers.TransferJobId transferJobId,
        long expectedRevision);

    /// <summary>
    /// Asks a running transfer to stop and stay paused rather than cancelled. Defaulted so a host
    /// that cannot pause one reports it as not running here, and the request is refused.
    /// </summary>
    ActiveTransferCancellationResult TryRequestActivePause(
        Domain.Identifiers.TransferJobId transferJobId,
        long expectedRevision) => ActiveTransferCancellationResult.NotActive;
}

/// <summary>
/// Reads live byte counts for transfers executing in this process. Durable checkpoints are written
/// on a deliberately slow timer because they exist for crash recovery; this contract lets status
/// queries report current progress without making those writes more frequent.
/// </summary>
public interface IActiveTransferProgress
{
    long? TryGetLiveProgressBytes(Domain.Identifiers.TransferJobId transferJobId);

    /// <summary>
    /// How fast a transfer running in this process is moving over the last few seconds, or null when
    /// it is not running here or has not run long enough to say.
    /// </summary>
    long? TryGetLiveBytesPerSecond(Domain.Identifiers.TransferJobId transferJobId) => null;

    /// <summary>All transfers running in this process together, or null when none can say yet.</summary>
    long? TryGetTotalLiveBytesPerSecond() => null;
}
