using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using StorageHub.Ipc;
using StorageHub.Agent.Transfers;
using StorageHub.Contracts.Ipc;
using StorageHub.Domain.Identifiers;
using StorageHub.Domain.Storage;
using StorageHub.Transfers;

namespace StorageHub.Agent.Host;

/// <summary>
/// Versioned, bounded control surface for the durable transfer queue. The wire model contains
/// stable storage identities and user-safe errors only; leases, resume IDs, provider exceptions,
/// and credential material never cross this normal IPC boundary.
/// </summary>
public sealed class TransferQueueIpcCommandService : IAgentIpcCommandHandler
{
    private const string InvalidRequestCode = "transfer.request.invalid";
    private readonly ITransferJobStore _store;
    private readonly ITransferQueueQueryStore _queries;
    private readonly IActiveTransferCancellation? _activeCancellation;
    private readonly IActiveTransferProgress? _activeProgress;
    private readonly TimeProvider _timeProvider;

    public TransferQueueIpcCommandService(
        ITransferJobStore store,
        ITransferQueueQueryStore queries,
        IActiveTransferCancellation? activeCancellation = null,
        TimeProvider? timeProvider = null,
        IActiveTransferProgress? activeProgress = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));
        _activeCancellation = activeCancellation;
        _activeProgress = activeProgress ?? activeCancellation as IActiveTransferProgress;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public bool CanHandle(string messageType) => messageType is
        TransferQueueIpcMessageTypes.EnqueueRequest or
        TransferQueueIpcMessageTypes.ListRequest or
        TransferQueueIpcMessageTypes.StatusRequest or
        TransferQueueIpcMessageTypes.CancelRequest or
        TransferQueueIpcMessageTypes.RetryRequest or
        TransferQueueIpcMessageTypes.ReconcileRequest or
        TransferQueueIpcMessageTypes.ClearHistoryRequest or
        TransferQueueIpcMessageTypes.PauseRequest or
        TransferQueueIpcMessageTypes.GroupListRequest or
        TransferQueueIpcMessageTypes.GroupMutationRequest or
        TransferQueueIpcMessageTypes.GroupFoldersRequest;

    public ValueTask<AgentIpcCommandResponse> HandleAsync(
        IpcEnvelope request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.MessageType switch
        {
            TransferQueueIpcMessageTypes.EnqueueRequest => EnqueueAsync(request, cancellationToken),
            TransferQueueIpcMessageTypes.ListRequest => ListAsync(request, cancellationToken),
            TransferQueueIpcMessageTypes.StatusRequest => StatusAsync(request, cancellationToken),
            TransferQueueIpcMessageTypes.CancelRequest => CancelAsync(request, cancellationToken),
            TransferQueueIpcMessageTypes.RetryRequest => RetryAsync(request, cancellationToken),
            TransferQueueIpcMessageTypes.ReconcileRequest => ReconcileAsync(request, cancellationToken),
            TransferQueueIpcMessageTypes.ClearHistoryRequest => ClearHistoryAsync(request, cancellationToken),
            TransferQueueIpcMessageTypes.PauseRequest => PauseAsync(request, cancellationToken),
            TransferQueueIpcMessageTypes.GroupListRequest => ListGroupsAsync(request, cancellationToken),
            TransferQueueIpcMessageTypes.GroupMutationRequest => MutateGroupAsync(request, cancellationToken),
            TransferQueueIpcMessageTypes.GroupFoldersRequest => ListGroupFoldersAsync(request, cancellationToken),
            _ => ValueTask.FromResult(AgentIpcCommandResponse.Error(
                "ipc.message.unsupported",
                "The requested IPC operation is not supported by this agent version."))
        };
    }

    private async ValueTask<AgentIpcCommandResponse> EnqueueAsync(
        IpcEnvelope envelope,
        CancellationToken cancellationToken)
    {
        var request = envelope.DeserializePayload<TransferEnqueueRequest>();
        var validation = ValidateRequest(request.ContractVersion, request.HasValidBounds);
        if (validation is not null)
        {
            return validation;
        }

        if (!TryCreateAddress(request.Source, out var source) ||
            !TryCreateAddress(request.Destination, out var destination))
        {
            return EnqueueFailure(request.TransferId, ValidationFailure(
                "Source and destination must use canonical root-relative storage addresses."));
        }

        // An unverified request is one the person approved without version evidence, as the
        // relaxed default allows: SFTP and FTP carry none, so nothing could be replaced or moved
        // there otherwise. A strict request is held to the evidence as before.
        if (!request.Unverified &&
            (request.Operation == TransferQueueOperation.Move && !HasStableIdentity(source) ||
             (HasOverwritePrecondition(request, destination) || request.ReplaceExisting) &&
             (!HasStableIdentity(source) || !HasExactDestinationIdentity(request, destination))))
        {
            return EnqueueFailure(request.TransferId, ValidationFailure(
                "Move and overwrite operations require immutable source and destination identity evidence."));
        }

        // A local folder may be one side of a transfer, never both. The desktop enforces this too,
        // but a local path arrives from the UI rather than from a saved profile the agent already
        // trusts, so the rule is checked here as well rather than assumed upstream.
        var localSides =
            (LocalUserPathTransferEndpoint.IsUserPath(source) ? 1 : 0) +
            (LocalUserPathTransferEndpoint.IsUserPath(destination) ? 1 : 0);
        if (localSides == 2)
        {
            return EnqueueFailure(request.TransferId, ValidationFailure(
                "A queued transfer cannot have a local folder on both sides."));
        }

        if (localSides == 1)
        {
            var localAddress = LocalUserPathTransferEndpoint.IsUserPath(source) ? source : destination;
            var approved = LocalUserPathTransferEndpoint.Approve(localAddress);
            if (approved is not null)
            {
                return EnqueueFailure(request.TransferId, ValidationFailure(approved.Message));
            }
        }

        TransferIntent intent;
        try
        {
            intent = new TransferIntent(
                new TransferJobId(request.TransferId),
                Map(request.Operation),
                source,
                destination,
                request.ExpectedLength,
                Map(request.Verification),
                _timeProvider.GetUtcNow(),
                request.ExpectedDestinationVersionId,
                request.ExpectedDestinationEntityTag,
                replaceExisting: request.ReplaceExisting,
                unverified: request.Unverified)
            {
                Group = request.Group is { } group
                    ? new TransferGroup(group.Id, group.Name, group.SourcePath, group.DestinationPath)
                    : null,
            };
        }
        catch (ArgumentException)
        {
            return EnqueueFailure(request.TransferId, ValidationFailure(
                "The transfer intent is not valid for the selected source and destination."));
        }

        try
        {
            var inserted = await _store.TryEnqueueAsync(intent, request.Priority, cancellationToken)
                .ConfigureAwait(false);
            var job = await _store.FindAsync(intent.TransferJobId, cancellationToken).ConfigureAwait(false);
            if (job is null)
            {
                return EnqueueFailure(request.TransferId, UnavailableFailure());
            }

            if (!inserted && !IsSameIntent(job, intent, request.Priority))
            {
                return EnqueueFailure(request.TransferId, new StorageIpcFailure(
                    "transfer.id.conflict",
                    StorageIpcFailureCategory.Conflict,
                    "The transfer ID is already assigned to a different operation.",
                    IsTransient: false));
            }

            var summary = await MapSummaryAsync(job, cancellationToken).ConfigureAwait(false);
            return AgentIpcCommandResponse.Create(
                TransferQueueIpcMessageTypes.EnqueueResponse,
                new TransferEnqueueResponse(
                    TransferQueueIpcContract.CurrentVersion,
                    request.TransferId,
                    Accepted: true,
                    AlreadyExisted: !inserted,
                    summary));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return EnqueueFailure(request.TransferId, UnavailableFailure());
        }
    }

    private async ValueTask<AgentIpcCommandResponse> ListAsync(
        IpcEnvelope envelope,
        CancellationToken cancellationToken)
    {
        var request = envelope.DeserializePayload<TransferListRequest>();
        var validation = ValidateRequest(request.ContractVersion, request.HasValidBounds);
        if (validation is not null)
        {
            return validation;
        }

        if (!TryDecodeCursor(request.ContinuationToken, out var cursor))
        {
            return ListFailure(ValidationFailure("The transfer queue continuation token is invalid."));
        }

        try
        {
            var page = await _queries.ListAsync(
                new TransferQueueQuery(request.States.Select(Map), request.PageSize, cursor)
                {
                    Scope = request.Scope switch
                    {
                        TransferListScope.Ungrouped => TransferQueueScope.Ungrouped,
                        TransferListScope.Group => TransferQueueScope.Group,
                        _ => TransferQueueScope.All,
                    },
                    GroupId = request.GroupId,
                },
                cancellationToken).ConfigureAwait(false);
            if (page.Jobs.Count > request.PageSize)
            {
                return ListFailure(new StorageIpcFailure(
                    "transfer.response.invalid",
                    StorageIpcFailureCategory.Integrity,
                    "The transfer queue returned more items than requested.",
                    IsTransient: false));
            }

            var transfers = new TransferQueueSummary[page.Jobs.Count];
            for (var index = 0; index < page.Jobs.Count; index++)
            {
                transfers[index] = await MapSummaryAsync(page.Jobs[index], cancellationToken)
                    .ConfigureAwait(false);
            }

            var counts = await _queries.CountByStateAsync(cancellationToken).ConfigureAwait(false);
            return AgentIpcCommandResponse.Create(
                TransferQueueIpcMessageTypes.ListResponse,
                new TransferListResponse(
                    TransferQueueIpcContract.CurrentVersion,
                    transfers,
                    EncodeCursor(page.Continuation),
                    StateCounts: counts.ToDictionary(pair => Map(pair.Key), pair => pair.Value),
                    TotalBytesPerSecond: _activeProgress?.TryGetTotalLiveBytesPerSecond()));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return ListFailure(UnavailableFailure());
        }
    }

    private async ValueTask<AgentIpcCommandResponse> ClearHistoryAsync(
        IpcEnvelope envelope,
        CancellationToken cancellationToken)
    {
        var request = envelope.DeserializePayload<TransferHistoryClearRequest>();
        var validation = ValidateRequest(request.ContractVersion, request.HasValidBounds);
        if (validation is not null) return validation;
        if (_store is not ITransferHistoryStore history)
        {
            return AgentIpcCommandResponse.Create(
                TransferQueueIpcMessageTypes.ClearHistoryResponse,
                new TransferHistoryClearResponse(TransferQueueIpcContract.CurrentVersion, 0, UnavailableFailure()));
        }
        try
        {
            var ids = request.ClearAll
                ? null
                : request.TransferIds.Select(id => new TransferJobId(id)).ToArray();
            var cleared = await history.ClearTerminalHistoryAsync(ids, cancellationToken).ConfigureAwait(false);
            return AgentIpcCommandResponse.Create(
                TransferQueueIpcMessageTypes.ClearHistoryResponse,
                new TransferHistoryClearResponse(TransferQueueIpcContract.CurrentVersion, cleared));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            return AgentIpcCommandResponse.Create(
                TransferQueueIpcMessageTypes.ClearHistoryResponse,
                new TransferHistoryClearResponse(TransferQueueIpcContract.CurrentVersion, 0, UnavailableFailure()));
        }
    }

    private async ValueTask<AgentIpcCommandResponse> StatusAsync(
        IpcEnvelope envelope,
        CancellationToken cancellationToken)
    {
        var request = envelope.DeserializePayload<TransferStatusRequest>();
        var validation = ValidateRequest(request.ContractVersion, request.HasValidBounds);
        if (validation is not null)
        {
            return validation;
        }

        try
        {
            var job = await _store.FindAsync(new TransferJobId(request.TransferId), cancellationToken)
                .ConfigureAwait(false);
            return job is null
                ? StatusFailure(request.TransferId, NotFoundFailure())
                : AgentIpcCommandResponse.Create(
                    TransferQueueIpcMessageTypes.StatusResponse,
                    new TransferStatusResponse(
                        TransferQueueIpcContract.CurrentVersion,
                        request.TransferId,
                        await MapSummaryAsync(job, cancellationToken).ConfigureAwait(false)));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return StatusFailure(request.TransferId, UnavailableFailure());
        }
    }

    private async ValueTask<AgentIpcCommandResponse> CancelAsync(
        IpcEnvelope envelope,
        CancellationToken cancellationToken)
    {
        var request = envelope.DeserializePayload<TransferCancelRequest>();
        var validation = ValidateRequest(request.ContractVersion, request.HasValidBounds);
        if (validation is not null)
        {
            return validation;
        }

        var transferId = new TransferJobId(request.TransferId);
        try
        {
            var current = await _store.FindAsync(transferId, cancellationToken).ConfigureAwait(false);
            if (current is null)
            {
                return MutationResponse(
                    TransferQueueIpcMessageTypes.CancelResponse,
                    request.TransferId,
                    TransferQueueMutationOutcome.NotFound,
                    failure: NotFoundFailure());
            }

            if (current.State.Revision != request.ExpectedRevision)
            {
                return await RevisionConflictAsync(
                    TransferQueueIpcMessageTypes.CancelResponse,
                    current,
                    cancellationToken).ConfigureAwait(false);
            }

            if (!TransferStateMachine.CanTransition(current.State.State, TransferState.Cancelled))
            {
                return await InvalidStateAsync(
                    TransferQueueIpcMessageTypes.CancelResponse,
                    current,
                    cancellationToken).ConfigureAwait(false);
            }

            if (current.ActiveLease is not null)
            {
                var activeResult = _activeCancellation?.TryRequestActiveCancellation(
                    transferId,
                    request.ExpectedRevision) ?? ActiveTransferCancellationResult.NotActive;
                return activeResult switch
                {
                    ActiveTransferCancellationResult.Accepted or
                    ActiveTransferCancellationResult.AlreadyRequested => MutationResponse(
                        TransferQueueIpcMessageTypes.CancelResponse,
                        request.TransferId,
                        TransferQueueMutationOutcome.Accepted,
                        await MapSummaryAsync(current, cancellationToken).ConfigureAwait(false)),
                    ActiveTransferCancellationResult.RevisionConflict => await RevisionConflictAsync(
                        TransferQueueIpcMessageTypes.CancelResponse,
                        current,
                        cancellationToken).ConfigureAwait(false),
                    _ => MutationResponse(
                        TransferQueueIpcMessageTypes.CancelResponse,
                        request.TransferId,
                        TransferQueueMutationOutcome.RevisionConflict,
                        await MapSummaryAsync(current, cancellationToken).ConfigureAwait(false),
                        ConflictFailure())
                };
            }

            return await ApplyControlTransitionAsync(
                TransferQueueIpcMessageTypes.CancelResponse,
                current,
                request.ExpectedRevision,
                TransferState.Cancelled,
                TransferStatusCode.None,
                error: null,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return MutationResponse(
                TransferQueueIpcMessageTypes.CancelResponse,
                request.TransferId,
                TransferQueueMutationOutcome.InvalidState,
                failure: UnavailableFailure());
        }
    }

    /// <summary>
    /// Pauses one transfer: a waiting one at once, a running one at its next safe point by the
    /// worker that holds it, which answers Accepted and writes Paused when the copy has stopped.
    /// </summary>
    /// <remarks>
    /// Shaped like Cancel, revision-checked the same way, so a pause meant for the transfer as it
    /// was shown is refused once it has moved on. Only a waiting or a copying transfer can pause: one
    /// still connecting, or already verifying what it wrote, is refused as not valid in its state,
    /// and the next Pause all finds it copying or finished.
    /// </remarks>
    private async ValueTask<AgentIpcCommandResponse> PauseAsync(
        IpcEnvelope envelope,
        CancellationToken cancellationToken)
    {
        var request = envelope.DeserializePayload<TransferPauseRequest>();
        var validation = ValidateRequest(request.ContractVersion, request.HasValidBounds);
        if (validation is not null)
        {
            return validation;
        }

        var transferId = new TransferJobId(request.TransferId);
        try
        {
            var current = await _store.FindAsync(transferId, cancellationToken).ConfigureAwait(false);
            if (current is null)
            {
                return MutationResponse(
                    TransferQueueIpcMessageTypes.PauseResponse,
                    request.TransferId,
                    TransferQueueMutationOutcome.NotFound,
                    failure: NotFoundFailure());
            }

            if (current.State.Revision != request.ExpectedRevision)
            {
                return await RevisionConflictAsync(
                    TransferQueueIpcMessageTypes.PauseResponse,
                    current,
                    cancellationToken).ConfigureAwait(false);
            }

            if (!TransferStateMachine.CanTransition(current.State.State, TransferState.Paused))
            {
                return await InvalidStateAsync(
                    TransferQueueIpcMessageTypes.PauseResponse,
                    current,
                    cancellationToken).ConfigureAwait(false);
            }

            if (current.ActiveLease is not null)
            {
                var activeResult = _activeCancellation?.TryRequestActivePause(
                    transferId,
                    request.ExpectedRevision) ?? ActiveTransferCancellationResult.NotActive;
                return activeResult switch
                {
                    ActiveTransferCancellationResult.Accepted or
                    ActiveTransferCancellationResult.AlreadyRequested => MutationResponse(
                        TransferQueueIpcMessageTypes.PauseResponse,
                        request.TransferId,
                        TransferQueueMutationOutcome.Accepted,
                        await MapSummaryAsync(current, cancellationToken).ConfigureAwait(false)),
                    _ => await RevisionConflictAsync(
                        TransferQueueIpcMessageTypes.PauseResponse,
                        current,
                        cancellationToken).ConfigureAwait(false)
                };
            }

            return await ApplyControlTransitionAsync(
                TransferQueueIpcMessageTypes.PauseResponse,
                current,
                request.ExpectedRevision,
                TransferState.Paused,
                TransferStatusCode.None,
                error: null,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return MutationResponse(
                TransferQueueIpcMessageTypes.PauseResponse,
                request.TransferId,
                TransferQueueMutationOutcome.InvalidState,
                failure: UnavailableFailure());
        }
    }

    private async ValueTask<AgentIpcCommandResponse> RetryAsync(
        IpcEnvelope envelope,
        CancellationToken cancellationToken)
    {
        var request = envelope.DeserializePayload<TransferRetryRequest>();
        var validation = ValidateRequest(request.ContractVersion, request.HasValidBounds);
        if (validation is not null)
        {
            return validation;
        }

        return await ExecuteInactiveControlAsync(
            TransferQueueIpcMessageTypes.RetryResponse,
            request.TransferId,
            request.ExpectedRevision,
            TransferState.Pending,
            TransferStatusCode.None,
            error: null,
            cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<AgentIpcCommandResponse> ReconcileAsync(
        IpcEnvelope envelope,
        CancellationToken cancellationToken)
    {
        var request = envelope.DeserializePayload<TransferReconcileRequest>();
        var validation = ValidateRequest(request.ContractVersion, request.HasValidBounds);
        if (validation is not null)
        {
            return validation;
        }

        var (nextState, status, error) = request.Action switch
        {
            TransferReconciliationAction.Review => (
                TransferState.NeedsReconciliation,
                TransferStatusCode.StateUncertain,
                (TransferSafeError?)null),
            TransferReconciliationAction.Restart => (
                TransferState.RestartRequired,
                TransferStatusCode.ResumeNotSupported,
                null),
            TransferReconciliationAction.MarkCompleted => (
                TransferState.Completed,
                TransferStatusCode.None,
                null),
            TransferReconciliationAction.MarkFailed => (
                TransferState.Failed,
                TransferStatusCode.ProviderFailure,
                new TransferSafeError(
                    "transfer.reconciliation.failed",
                    "The operator marked the transfer as failed during reconciliation.")),
            TransferReconciliationAction.Cancel => (
                TransferState.Cancelled,
                TransferStatusCode.None,
                null),
            _ => throw new InvalidOperationException("Unsupported reconciliation action.")
        };

        return await ExecuteInactiveControlAsync(
            TransferQueueIpcMessageTypes.ReconcileResponse,
            request.TransferId,
            request.ExpectedRevision,
            nextState,
            status,
            error,
            cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<AgentIpcCommandResponse> ExecuteInactiveControlAsync(
        string responseType,
        Guid requestTransferId,
        long expectedRevision,
        TransferState nextState,
        TransferStatusCode statusCode,
        TransferSafeError? error,
        CancellationToken cancellationToken)
    {
        try
        {
            var transferId = new TransferJobId(requestTransferId);
            var current = await _store.FindAsync(transferId, cancellationToken).ConfigureAwait(false);
            if (current is null)
            {
                return MutationResponse(
                    responseType,
                    requestTransferId,
                    TransferQueueMutationOutcome.NotFound,
                    failure: NotFoundFailure());
            }

            if (current.State.Revision != expectedRevision)
            {
                return await RevisionConflictAsync(responseType, current, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (current.ActiveLease is not null ||
                !TransferStateMachine.CanTransition(current.State.State, nextState))
            {
                return await InvalidStateAsync(responseType, current, cancellationToken)
                    .ConfigureAwait(false);
            }

            return await ApplyControlTransitionAsync(
                responseType,
                current,
                expectedRevision,
                nextState,
                statusCode,
                error,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return MutationResponse(
                responseType,
                requestTransferId,
                TransferQueueMutationOutcome.InvalidState,
                failure: UnavailableFailure());
        }
    }

    private async ValueTask<AgentIpcCommandResponse> ApplyControlTransitionAsync(
        string responseType,
        DurableTransferJob current,
        long expectedRevision,
        TransferState nextState,
        TransferStatusCode statusCode,
        TransferSafeError? error,
        CancellationToken cancellationToken)
    {
        var result = await _store.TryTransitionControlStateAsync(
            new TransferControlStateTransitionRequest(
                current.Intent.TransferJobId,
                expectedRevision,
                nextState,
                _timeProvider.GetUtcNow(),
                statusCode,
                error),
            cancellationToken).ConfigureAwait(false);
        if (result.Status == TransferStoreMutationStatus.Applied)
        {
            return MutationResponse(
                responseType,
                current.Intent.TransferJobId.Value,
                TransferQueueMutationOutcome.Applied,
                await MapSummaryAsync(result.Value!, cancellationToken).ConfigureAwait(false));
        }

        var latest = await _store.FindAsync(current.Intent.TransferJobId, cancellationToken)
            .ConfigureAwait(false);
        return result.Status == TransferStoreMutationStatus.NotFound || latest is null
            ? MutationResponse(
                responseType,
                current.Intent.TransferJobId.Value,
                TransferQueueMutationOutcome.NotFound,
                failure: NotFoundFailure())
            : await RevisionConflictAsync(responseType, latest, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<AgentIpcCommandResponse> RevisionConflictAsync(
        string responseType,
        DurableTransferJob current,
        CancellationToken cancellationToken) => MutationResponse(
            responseType,
            current.Intent.TransferJobId.Value,
            TransferQueueMutationOutcome.RevisionConflict,
            await MapSummaryAsync(current, cancellationToken).ConfigureAwait(false),
            ConflictFailure());

    private async ValueTask<AgentIpcCommandResponse> InvalidStateAsync(
        string responseType,
        DurableTransferJob current,
        CancellationToken cancellationToken) => MutationResponse(
            responseType,
            current.Intent.TransferJobId.Value,
            TransferQueueMutationOutcome.InvalidState,
            await MapSummaryAsync(current, cancellationToken).ConfigureAwait(false),
            new StorageIpcFailure(
                "transfer.state.invalid",
                StorageIpcFailureCategory.Conflict,
                "The requested action is not valid in the transfer's current state.",
                IsTransient: false));

    private async ValueTask<TransferQueueSummary> MapSummaryAsync(
        DurableTransferJob job,
        CancellationToken cancellationToken)
    {
        var checkpoint = await _store.FindCheckpointAsync(job.Intent.TransferJobId, cancellationToken)
            .ConfigureAwait(false);
        var expectedBytes = checkpoint?.Checkpoint.ExpectedLength ?? job.Intent.ExpectedLength;
        var progressBytes = checkpoint?.Checkpoint.VerifiedBytes ?? 0;

        // A running transfer reports its live counter, which is always at least as current as the
        // last checkpoint. Without this, a job showed 0% until the first checkpoint timer fired.
        if (_activeProgress?.TryGetLiveProgressBytes(job.Intent.TransferJobId) is { } live &&
            live > progressBytes)
        {
            progressBytes = live;
        }

        if (expectedBytes is long length && progressBytes > length)
        {
            progressBytes = length;
        }

        return new TransferQueueSummary(
            job.Intent.TransferJobId.Value,
            Map(job.Intent.Operation),
            job.Intent.Source.ProfileId.Value,
            job.Intent.Source.CanonicalRelativePath,
            job.Intent.Destination.ProfileId.Value,
            job.Intent.Destination.CanonicalRelativePath,
            Map(job.State.State),
            job.State.Revision,
            job.State.Attempt,
            job.Priority,
            expectedBytes,
            progressBytes,
            job.State.TransitionedAtUtc,
            job.RetryAvailableAtUtc,
            job.LastError?.Code,
            job.LastError?.Summary,
            TransferStateMachine.CanTransition(job.State.State, TransferState.Cancelled),
            CanRetry(job.State.State) && job.ActiveLease is null,
            job.State.State is TransferState.Interrupted or TransferState.NeedsReconciliation,
            _activeProgress?.TryGetLiveBytesPerSecond(job.Intent.TransferJobId),
            job.Intent.Group?.Id);
    }

    private static readonly TransferState[] RunningStates =
    [
        TransferState.Preparing, TransferState.Connecting, TransferState.Transferring,
        TransferState.Verifying, TransferState.Finalizing,
    ];

    /// <summary>The groups a tab has transfers of, each counted whole.</summary>
    private async ValueTask<AgentIpcCommandResponse> ListGroupsAsync(
        IpcEnvelope envelope,
        CancellationToken cancellationToken)
    {
        var request = envelope.DeserializePayload<TransferGroupListRequest>();
        var validation = ValidateRequest(request.ContractVersion, request.HasValidBounds);
        if (validation is not null)
        {
            return validation;
        }

        try
        {
            var groups = await _queries.ListGroupsAsync(
                [.. request.States.Select(Map)], request.MaximumGroups, cancellationToken).ConfigureAwait(false);
            var summaries = new Contracts.Ipc.TransferGroupSummary[groups.Count];
            for (var index = 0; index < groups.Count; index++)
            {
                var group = groups[index];
                var completedBytes = group.CompletedBytes;
                long? rate = null;

                // What the running ones have copied so far, and how fast, from their live
                // counters: without it the bar stood still until a whole file had finished.
                if (_activeProgress is { } progress && RunningStates.Any(state => group.StateCounts.ContainsKey(state)))
                {
                    var running = await _queries.ListGroupMembersAsync(group.Group.Id, RunningStates, cancellationToken)
                        .ConfigureAwait(false);
                    foreach (var member in running)
                    {
                        completedBytes += progress.TryGetLiveProgressBytes(member.TransferJobId) ?? 0;
                        if (progress.TryGetLiveBytesPerSecond(member.TransferJobId) is { } each)
                            rate = (rate ?? 0) + each;
                    }
                }

                summaries[index] = new Contracts.Ipc.TransferGroupSummary(
                    new TransferQueueGroup(group.Group.Id, group.Group.Name, group.Group.SourcePath, group.Group.DestinationPath),
                    Map(group.Operation),
                    Guid.TryParse(group.SourceProfileId, out var source) ? source : Guid.Empty,
                    Guid.TryParse(group.DestinationProfileId, out var destination) ? destination : Guid.Empty,
                    group.StateCounts.ToDictionary(pair => Map(pair.Key), pair => pair.Value),
                    group.ExpectedBytes,
                    Math.Min(completedBytes, group.ExpectedBytes),
                    group.UpdatedUtc,
                    rate);
            }

            return AgentIpcCommandResponse.Create(
                TransferQueueIpcMessageTypes.GroupListResponse,
                new TransferGroupListResponse(TransferQueueIpcContract.CurrentVersion, summaries));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return AgentIpcCommandResponse.Create(
                TransferQueueIpcMessageTypes.GroupListResponse,
                new TransferGroupListResponse(TransferQueueIpcContract.CurrentVersion, [], UnavailableFailure()));
        }
    }

    /// <summary>A job's transfers by the folder each came with, for its details window.</summary>
    private async ValueTask<AgentIpcCommandResponse> ListGroupFoldersAsync(
        IpcEnvelope envelope,
        CancellationToken cancellationToken)
    {
        var request = envelope.DeserializePayload<TransferGroupFoldersRequest>();
        var validation = ValidateRequest(request.ContractVersion, request.HasValidBounds);
        if (validation is not null)
        {
            return validation;
        }

        try
        {
            var folders = await _queries.ListGroupFoldersAsync(request.GroupId, request.MaximumFolders, cancellationToken)
                .ConfigureAwait(false);
            return AgentIpcCommandResponse.Create(
                TransferQueueIpcMessageTypes.GroupFoldersResponse,
                new TransferGroupFoldersResponse(
                    TransferQueueIpcContract.CurrentVersion,
                    request.GroupId,
                    [.. folders.Select(folder => new TransferGroupFolderSummary(
                        folder.Name,
                        folder.StateCounts.ToDictionary(pair => Map(pair.Key), pair => pair.Value),
                        folder.ExpectedBytes,
                        folder.CompletedBytes))]));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return AgentIpcCommandResponse.Create(
                TransferQueueIpcMessageTypes.GroupFoldersResponse,
                new TransferGroupFoldersResponse(TransferQueueIpcContract.CurrentVersion, request.GroupId, [], UnavailableFailure()));
        }
    }

    // One action at a time per group: a second Cancel while the first is still working through
    // fifty thousand transfers would only race it.
    private readonly ConcurrentDictionary<Guid, byte> _groupActions = new();

    /// <summary>
    /// Cancels or retries every transfer of a group that can be, each exactly as Cancel or Retry on
    /// its own row would, revision checks and all. A large group takes a while, so the answer says
    /// how many were asked of and the work goes on behind it; the queue shows them change.
    /// </summary>
    private async ValueTask<AgentIpcCommandResponse> MutateGroupAsync(
        IpcEnvelope envelope,
        CancellationToken cancellationToken)
    {
        var request = envelope.DeserializePayload<TransferGroupMutationRequest>();
        var validation = ValidateRequest(request.ContractVersion, request.HasValidBounds);
        if (validation is not null)
        {
            return validation;
        }

        try
        {
            var states = request.Action == TransferGroupAction.Cancel
                ? Enum.GetValues<TransferState>().Where(state => TransferStateMachine.CanTransition(state, TransferState.Cancelled))
                : Enum.GetValues<TransferState>().Where(CanRetry);
            var members = await _queries.ListGroupMembersAsync(request.GroupId, [.. states], cancellationToken)
                .ConfigureAwait(false);
            if (members.Count > 0)
            {
                if (_groupActions.TryAdd(request.GroupId, 0))
                {
                    _ = Task.Run(async () =>
                    {
                        try { await ApplyToMembersAsync(request.Action, members).ConfigureAwait(false); }
                        finally { _groupActions.TryRemove(request.GroupId, out _); }
                    }, CancellationToken.None);
                }
            }

            return AgentIpcCommandResponse.Create(
                TransferQueueIpcMessageTypes.GroupMutationResponse,
                new TransferGroupMutationResponse(TransferQueueIpcContract.CurrentVersion, request.GroupId, members.Count));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return AgentIpcCommandResponse.Create(
                TransferQueueIpcMessageTypes.GroupMutationResponse,
                new TransferGroupMutationResponse(TransferQueueIpcContract.CurrentVersion, request.GroupId, 0, UnavailableFailure()));
        }
    }

    private async Task ApplyToMembersAsync(TransferGroupAction action, IReadOnlyList<TransferGroupMember> members)
    {
        foreach (var member in members)
        {
            var id = member.TransferJobId.Value;
            var envelope = action == TransferGroupAction.Cancel
                ? IpcEnvelope.Create(TransferQueueIpcMessageTypes.CancelRequest, Guid.NewGuid(), 1,
                    new TransferCancelRequest(TransferQueueIpcContract.CurrentVersion, id, member.Revision))
                : IpcEnvelope.Create(TransferQueueIpcMessageTypes.RetryRequest, Guid.NewGuid(), 1,
                    new TransferRetryRequest(TransferQueueIpcContract.CurrentVersion, id, member.Revision));
            try
            {
                // A transfer that moved on since it was listed is refused on its revision and
                // left as it is, as it would be from its own row.
                _ = action == TransferGroupAction.Cancel
                    ? await CancelAsync(envelope, CancellationToken.None).ConfigureAwait(false)
                    : await RetryAsync(envelope, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // One that cannot be changed does not stop the rest.
            }
        }
    }

    private static bool TryCreateAddress(TransferQueueAddress wire, out StorageAddress address)
    {
        var result = StorageAddress.Create(
            new ConnectionProfileId(wire.ConnectionId),
            wire.RootIdentity,
            wire.RelativePath,
            wire.NativeItemId,
            wire.VersionId,
            wire.EntityTag);
        if (result.IsFailure ||
            !string.Equals(result.Value.CanonicalRelativePath, wire.RelativePath, StringComparison.Ordinal))
        {
            address = null!;
            return false;
        }

        address = result.Value;
        return true;
    }

    private static bool HasStableIdentity(StorageAddress address) =>
        address.VersionId is not null || address.EntityTag is not null;

    private static bool HasOverwritePrecondition(
        TransferEnqueueRequest request,
        StorageAddress destination) =>
        request.ExpectedDestinationVersionId is not null ||
        request.ExpectedDestinationEntityTag is not null ||
        destination.VersionId is not null ||
        destination.EntityTag is not null;

    private static bool HasExactDestinationIdentity(
        TransferEnqueueRequest request,
        StorageAddress destination)
    {
        var version = request.ExpectedDestinationVersionId ?? destination.VersionId;
        var entityTag = request.ExpectedDestinationEntityTag ?? destination.EntityTag;
        return (version is not null || entityTag is not null) &&
               (request.ExpectedDestinationVersionId is null || destination.VersionId is null ||
                string.Equals(request.ExpectedDestinationVersionId, destination.VersionId, StringComparison.Ordinal)) &&
               (request.ExpectedDestinationEntityTag is null || destination.EntityTag is null ||
                string.Equals(request.ExpectedDestinationEntityTag, destination.EntityTag, StringComparison.Ordinal));
    }

    private static bool IsSameIntent(DurableTransferJob job, TransferIntent intent, int priority) =>
        job.Priority == priority &&
        job.Intent.Operation == intent.Operation &&
        job.Intent.Source == intent.Source &&
        job.Intent.Destination == intent.Destination &&
        job.Intent.ExpectedLength == intent.ExpectedLength &&
        job.Intent.VerificationPolicy == intent.VerificationPolicy &&
        string.Equals(
            job.Intent.ExpectedDestinationVersionId,
            intent.ExpectedDestinationVersionId,
            StringComparison.Ordinal) &&
        string.Equals(
            job.Intent.ExpectedDestinationEntityTag,
            intent.ExpectedDestinationEntityTag,
            StringComparison.Ordinal) &&
        job.Intent.ReplaceExisting == intent.ReplaceExisting &&
        job.Intent.Unverified == intent.Unverified;

    private static bool CanRetry(TransferState state) => state is
        TransferState.Paused or
        TransferState.BlockedCredential or
        TransferState.BlockedTrust or
        TransferState.RestartRequired or
        TransferState.Failed;

    private static bool TryDecodeCursor(string? encoded, out TransferQueueCursor? cursor)
    {
        cursor = null;
        if (encoded is null)
        {
            return true;
        }

        try
        {
            var value = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
            var separator = value.IndexOf('|');
            if (separator <= 0 || separator == value.Length - 1 ||
                !DateTimeOffset.TryParseExact(
                    value[..separator],
                    "O",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var transitionedAtUtc) ||
                transitionedAtUtc.Offset != TimeSpan.Zero ||
                !Guid.TryParseExact(value[(separator + 1)..], "D", out var transferId) ||
                transferId == Guid.Empty)
            {
                return false;
            }

            cursor = new TransferQueueCursor(transitionedAtUtc, new TransferJobId(transferId));
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static string? EncodeCursor(TransferQueueCursor? cursor) => cursor is null
        ? null
        : Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Create(
            CultureInfo.InvariantCulture,
            $"{cursor.TransitionedAtUtc:O}|{cursor.TransferJobId.Value:D}")));

    private static TransferOperationKind Map(TransferQueueOperation operation) => operation switch
    {
        TransferQueueOperation.Copy => TransferOperationKind.Copy,
        TransferQueueOperation.Move => TransferOperationKind.Move,
        _ => throw new ArgumentOutOfRangeException(nameof(operation))
    };

    private static TransferQueueOperation Map(TransferOperationKind operation) => operation switch
    {
        TransferOperationKind.Copy => TransferQueueOperation.Copy,
        TransferOperationKind.Move => TransferQueueOperation.Move,
        _ => throw new ArgumentOutOfRangeException(nameof(operation))
    };

    private static TransferVerificationPolicy Map(TransferQueueVerification verification) => verification switch
    {
        TransferQueueVerification.Size => TransferVerificationPolicy.Size,
        TransferQueueVerification.StrongHashWhenAvailable => TransferVerificationPolicy.StrongHashWhenAvailable,
        TransferQueueVerification.StrongHashRequired => TransferVerificationPolicy.StrongHashRequired,
        _ => throw new ArgumentOutOfRangeException(nameof(verification))
    };

    private static TransferState Map(TransferQueueState state) => state switch
    {
        TransferQueueState.Pending => TransferState.Pending,
        TransferQueueState.Preparing => TransferState.Preparing,
        TransferQueueState.Connecting => TransferState.Connecting,
        TransferQueueState.Transferring => TransferState.Transferring,
        TransferQueueState.Verifying => TransferState.Verifying,
        TransferQueueState.Finalizing => TransferState.Finalizing,
        TransferQueueState.Paused => TransferState.Paused,
        TransferQueueState.Retrying => TransferState.Retrying,
        TransferQueueState.BlockedCredential => TransferState.BlockedCredential,
        TransferQueueState.BlockedTrust => TransferState.BlockedTrust,
        TransferQueueState.Interrupted => TransferState.Interrupted,
        TransferQueueState.NeedsReconciliation => TransferState.NeedsReconciliation,
        TransferQueueState.RestartRequired => TransferState.RestartRequired,
        TransferQueueState.CleanupPending => TransferState.CleanupPending,
        TransferQueueState.Completed => TransferState.Completed,
        TransferQueueState.Failed => TransferState.Failed,
        TransferQueueState.Cancelled => TransferState.Cancelled,
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };

    private static TransferQueueState Map(TransferState state) => state switch
    {
        TransferState.Pending => TransferQueueState.Pending,
        TransferState.Preparing => TransferQueueState.Preparing,
        TransferState.Connecting => TransferQueueState.Connecting,
        TransferState.Transferring => TransferQueueState.Transferring,
        TransferState.Verifying => TransferQueueState.Verifying,
        TransferState.Finalizing => TransferQueueState.Finalizing,
        TransferState.Paused => TransferQueueState.Paused,
        TransferState.Retrying => TransferQueueState.Retrying,
        TransferState.BlockedCredential => TransferQueueState.BlockedCredential,
        TransferState.BlockedTrust => TransferQueueState.BlockedTrust,
        TransferState.Interrupted => TransferQueueState.Interrupted,
        TransferState.NeedsReconciliation => TransferQueueState.NeedsReconciliation,
        TransferState.RestartRequired => TransferQueueState.RestartRequired,
        TransferState.CleanupPending => TransferQueueState.CleanupPending,
        TransferState.Completed => TransferQueueState.Completed,
        TransferState.Failed => TransferQueueState.Failed,
        TransferState.Cancelled => TransferQueueState.Cancelled,
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };

    private static AgentIpcCommandResponse? ValidateRequest(int version, bool hasValidBounds)
    {
        if (!TransferQueueIpcContract.IsSupported(version))
        {
            return AgentIpcCommandResponse.Error(
                "transfer.contract.unsupported",
                "The transfer queue contract version is not supported.");
        }

        return hasValidBounds
            ? null
            : AgentIpcCommandResponse.Error(InvalidRequestCode, "The transfer queue request is invalid.");
    }

    private static AgentIpcCommandResponse EnqueueFailure(Guid transferId, StorageIpcFailure failure) =>
        AgentIpcCommandResponse.Create(
            TransferQueueIpcMessageTypes.EnqueueResponse,
            new TransferEnqueueResponse(
                TransferQueueIpcContract.CurrentVersion,
                transferId,
                Accepted: false,
                AlreadyExisted: false,
                Failure: failure));

    private static AgentIpcCommandResponse ListFailure(StorageIpcFailure failure) =>
        AgentIpcCommandResponse.Create(
            TransferQueueIpcMessageTypes.ListResponse,
            new TransferListResponse(
                TransferQueueIpcContract.CurrentVersion,
                [],
                ContinuationToken: null,
                failure));

    private static AgentIpcCommandResponse StatusFailure(Guid transferId, StorageIpcFailure failure) =>
        AgentIpcCommandResponse.Create(
            TransferQueueIpcMessageTypes.StatusResponse,
            new TransferStatusResponse(
                TransferQueueIpcContract.CurrentVersion,
                transferId,
                Transfer: null,
                failure));

    private static AgentIpcCommandResponse MutationResponse(
        string messageType,
        Guid transferId,
        TransferQueueMutationOutcome outcome,
        TransferQueueSummary? transfer = null,
        StorageIpcFailure? failure = null) => AgentIpcCommandResponse.Create(
            messageType,
            new TransferMutationResponse(
                TransferQueueIpcContract.CurrentVersion,
                transferId,
                outcome,
                transfer,
                failure));

    private static StorageIpcFailure ValidationFailure(string message) => new(
        InvalidRequestCode,
        StorageIpcFailureCategory.Validation,
        message,
        IsTransient: false);

    private static StorageIpcFailure NotFoundFailure() => new(
        "transfer.not_found",
        StorageIpcFailureCategory.NotFound,
        "The requested transfer was not found.",
        IsTransient: false);

    private static StorageIpcFailure ConflictFailure() => new(
        "transfer.revision.conflict",
        StorageIpcFailureCategory.Conflict,
        "The transfer changed before the requested action was applied.",
        IsTransient: true);

    private static StorageIpcFailure UnavailableFailure() => new(
        "transfer.queue.unavailable",
        StorageIpcFailureCategory.Unavailable,
        "The transfer queue is temporarily unavailable.",
        IsTransient: true);
}
