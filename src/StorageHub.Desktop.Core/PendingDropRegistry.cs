using StorageHub.Contracts.Results;
using StorageHub.Desktop.Localization;

namespace StorageHub.Desktop;

/// <summary>
/// How far a dragged-out selection has got before it becomes durable agent work.
/// </summary>
public enum PendingDropState
{
    /// <summary>The drag has started; Explorer has not yet reported where it was dropped.</summary>
    AwaitingDestination = 1,

    /// <summary>The destination is known and the agent has accepted the export.</summary>
    Queued = 2,

    /// <summary>The gesture ended without a usable drop.</summary>
    Cancelled = 3,

    /// <summary>The drop could not be turned into agent work.</summary>
    Failed = 4,

    /// <summary>
    /// The destination is known and the folders that were dropped are being read. Files reach the
    /// queue as they are found, so this entry stands beside the rows it is producing.
    /// </summary>
    Gathering = 5
}

public sealed record PendingDropEntry(
    string Token,
    string Source,
    int ItemCount,
    PendingDropState State,
    string? Destination,
    string? Detail,
    DateTimeOffset StartedUtc,
    DateTimeOffset UpdatedUtc)
{
    /// <summary>Files queued so far, while <see cref="State"/> is <see cref="PendingDropState.Gathering"/>.</summary>
    public int FilesFound { get; init; }

    /// <summary>Folders created so far, while <see cref="State"/> is <see cref="PendingDropState.Gathering"/>.</summary>
    public int FoldersFound { get; init; }

    public bool IsTerminal => State is PendingDropState.Cancelled or PendingDropState.Queued
        or PendingDropState.Failed;

    /// <summary>
    /// The job this drop fills: its token, which is a job's id written as 32 hex digits. The
    /// queue shows the drop and its job as one row once the job has transfers.
    /// </summary>
    public Guid? JobId => Guid.TryParseExact(Token, "N", out var id) ? id : null;

    public string Describe() => State switch
    {
        PendingDropState.AwaitingDestination => Ui.Transfer.DropWaitingForDestination,
        PendingDropState.Gathering => FilesFound == 0 && FoldersFound == 0
            ? Ui.Transfer.DropGathering
            : Ui.Format(Ui.Transfer.DropGatheringFormat, FilesFound, FoldersFound),
        PendingDropState.Queued => Ui.Transfer.DropQueued,
        PendingDropState.Cancelled => Detail is null
            ? Ui.Transfer.DropCancelled
            : Ui.Format(Ui.Transfer.DropCancelledFormat, Detail),
        _ => Detail is null
            ? Ui.Transfer.DropFailed
            : Ui.Format(Ui.Transfer.DropFailedFormat, Detail)
    };

    public string DescribeSource() => ItemCount == 1
        ? Source
        : Ui.Format(Ui.Transfer.DropItemsFromFormat, ItemCount, Source);
}

/// <summary>
/// Tracks drags out to File Explorer between the moment the gesture starts and the moment the agent
/// turns them into durable transfers.
///
/// These entries are deliberately desktop-local and never durable: until Explorer reports a
/// destination there is no transfer intent to record, which is why the agent cannot create a real
/// job yet. Surfacing them anyway closes the window where a drag looked like it had done nothing,
/// but they are always labelled as pending so they cannot be mistaken for committed work.
/// </summary>
public sealed class PendingDropRegistry
{
    /// <summary>
    /// A failure or a cancellation lingers long enough to be read, then clears itself. The reason is
    /// the one thing the row has that nothing else will show.
    /// </summary>
    public static readonly TimeSpan TerminalLifetime = TimeSpan.FromMinutes(1);

    /// <summary>
    /// A drop handed to the agent clears sooner. Its row only said that the agent had it; the
    /// transfers take over from there, and they have their own rows. Left for a minute it sat in
    /// Active saying "Queued" with no progress long after the file had arrived, which read as a
    /// transfer that never started.
    /// </summary>
    public static readonly TimeSpan QueuedLifetime = TimeSpan.FromSeconds(8);

    private const int MaximumEntries = 32;

    private readonly object _gate = new();
    private readonly Dictionary<string, PendingDropEntry> _entries = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider;

    public PendingDropRegistry(TimeProvider? timeProvider = null) =>
        _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>Raised whenever an entry is added or changes state, so views can refresh promptly.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised when somebody cancels a drop that is still being read. The registry records gestures
    /// and owns no work, so whoever is doing the reading listens for this and stops.
    /// </summary>
    public event EventHandler<string>? CancelRequested;

    /// <summary>Whether the named drop is still reading folders, and so can be stopped.</summary>
    public bool IsGathering(string token)
    {
        lock (_gate)
        {
            return _entries.TryGetValue(token, out var entry) && entry.State == PendingDropState.Gathering;
        }
    }

    /// <summary>Asks whoever is reading this drop's folders to stop.</summary>
    public void RequestCancel(string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        if (IsGathering(token))
        {
            CancelRequested?.Invoke(this, token);
        }
    }

    public void Begin(string token, string source, int itemCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        var now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            PruneExpired(now);
            if (_entries.Count >= MaximumEntries && !_entries.ContainsKey(token))
            {
                // Drop the oldest terminal entry rather than refuse to record a live gesture.
                var stale = _entries.Values
                    .Where(static entry => entry.IsTerminal)
                    .OrderBy(static entry => entry.UpdatedUtc)
                    .FirstOrDefault();
                if (stale is not null)
                {
                    _entries.Remove(stale.Token);
                }
                else
                {
                    return;
                }
            }

            _entries[token] = new PendingDropEntry(
                token,
                string.IsNullOrWhiteSpace(source) ? Ui.Transfer.DropSelection : source,
                itemCount < 1 ? 1 : itemCount,
                PendingDropState.AwaitingDestination,
                Destination: null,
                Detail: null,
                now,
                now);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Records that the drop's folders are being read, and how far that has got. Called on every
    /// page, so it leaves the entry alone when nothing has changed rather than making the views
    /// redraw an identical row.
    /// </summary>
    public void MarkGathering(string token, string? destination, int filesFound, int foldersFound)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        var now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            if (!_entries.TryGetValue(token, out var entry))
            {
                return;
            }

            if (entry.State == PendingDropState.Gathering &&
                entry.FilesFound == filesFound &&
                entry.FoldersFound == foldersFound)
            {
                return;
            }

            _entries[token] = entry with
            {
                State = PendingDropState.Gathering,
                Destination = destination ?? entry.Destination,
                Detail = null,
                FilesFound = filesFound,
                FoldersFound = foldersFound,
                UpdatedUtc = now
            };
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Forgets a marker whose gesture went somewhere else. A drag out to Explorer that lands on a
    /// StorageHub pane instead was never Explorer's work, and the in-app drop keeps a row of its
    /// own, so leaving a second row behind -- reading as cancelled, for a drop that succeeded --
    /// says something untrue about a gesture that worked.
    /// </summary>
    public void Discard(string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        lock (_gate)
        {
            if (!_entries.Remove(token))
            {
                return;
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void MarkQueued(string token, string? destination) =>
        Transition(token, PendingDropState.Queued, destination, detail: null);

    public void MarkCancelled(string token, string? reason) =>
        Transition(token, PendingDropState.Cancelled, destination: null, reason);

    public void MarkFailed(string token, string? reason) =>
        Transition(token, PendingDropState.Failed, destination: null, reason);

    /// <summary>
    /// Returns live entries newest first, pruning any terminal entry whose display window has
    /// passed. Reading is what expires them, so no timer is needed.
    /// </summary>
    public IReadOnlyList<PendingDropEntry> Snapshot()
    {
        var now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            PruneExpired(now);
            return [.. _entries.Values.OrderByDescending(static entry => entry.StartedUtc)];
        }
    }

    private void Transition(string token, PendingDropState state, string? destination, string? detail)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return;
        }

        var now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            if (!_entries.TryGetValue(token, out var existing))
            {
                return;
            }

            // A gesture only settles once. Reporting cancellation after a successful queue would
            // otherwise overwrite the outcome the user needs to see.
            if (existing.IsTerminal)
            {
                return;
            }

            _entries[token] = existing with
            {
                State = state,
                Destination = destination ?? existing.Destination,
                Detail = detail,
                UpdatedUtc = now
            };
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void PruneExpired(DateTimeOffset now)
    {
        List<string>? expired = null;
        foreach (var entry in _entries.Values)
        {
            var lifetime = entry.State == PendingDropState.Queued ? QueuedLifetime : TerminalLifetime;
            if (entry.IsTerminal && now - entry.UpdatedUtc >= lifetime)
            {
                (expired ??= []).Add(entry.Token);
            }
        }

        if (expired is null)
        {
            return;
        }

        foreach (var token in expired)
        {
            _entries.Remove(token);
        }
    }
}

/// <summary>
/// A folder transfer being read, from the moment it is confirmed until its files are all queued:
/// its row in the registry, and the way that row's Cancel reaches the reading.
/// </summary>
/// <remarks>
/// <para>
/// A dropped or pasted folder cannot be queued until it has been read, and reading a large tree
/// takes minutes. 1.x showed that wait as a row on the queue's Active tab and in its log, which
/// Cancel stopped, keeping the files already queued, since those are real work by then.
/// </para>
/// <para>
/// Disposing it settles a row that nothing else settled as failed, so a row never goes on reading
/// after the work behind it has gone. 1.x settled that row as queued, which said the opposite of
/// what had happened.
/// </para>
/// </remarks>
internal sealed class PendingGathering : IDisposable
{
    private readonly PendingDropRegistry _registry;
    private readonly string _destination;
    private readonly CancellationTokenSource _stop = new();
    private bool _disposed;

    private PendingGathering(PendingDropRegistry registry, string destination)
    {
        _registry = registry;
        _destination = destination;
    }

    /// <summary>
    /// The row's name in the registry. A bare id, so the log's Item column shows eight hex digits
    /// as it does for a transfer; 1.x put "gather:" in front, and the column read "gather:3".
    /// </summary>
    internal string Token => JobId.ToString("N");

    /// <summary>The job the reading fills, which the queue shows as the same row.</summary>
    internal Guid JobId { get; } = Guid.NewGuid();

    /// <summary>Cancelled when somebody stops the reading from the queue.</summary>
    internal CancellationToken Stopped => _stop.Token;

    /// <summary>Puts the row up, reading, for a selection on its way to a destination.</summary>
    /// <param name="destination">
    /// The folder it is going to, by its path alone, as 1.x named it; the source is named by its
    /// path too, and a connection on one side only would read as a difference between them.
    /// </param>
    internal static PendingGathering Begin(
        PendingDropRegistry registry,
        PaneSelectionSnapshot selection,
        string? destination)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(selection);

        var gathering = new PendingGathering(
            registry,
            string.IsNullOrWhiteSpace(destination) ? "/" : destination);
        registry.Begin(gathering.Token, DescribeSource(selection), selection.Items.Count);
        registry.MarkGathering(gathering.Token, destination, 0, 0);
        registry.CancelRequested += gathering.OnCancelRequested;
        return gathering;
    }

    /// <summary>How far the reading has got: files queued, and folders made at the destination.</summary>
    internal void Report(int files, int folders) =>
        _registry.MarkGathering(Token, _destination, files, folders);

    /// <summary>Says how it ended: queued, stopped by somebody, or failed and why.</summary>
    internal void Settle(StorageFailure? failure)
    {
        if (failure is null)
        {
            _registry.MarkQueued(Token, _destination);
        }
        else if (failure.Kind == StorageFailureKind.Cancelled)
        {
            _registry.MarkCancelled(Token, failure.Message);
        }
        else
        {
            _registry.MarkFailed(Token, failure.Message);
        }
    }

    internal void Fail(string? reason) => _registry.MarkFailed(Token, reason);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _registry.CancelRequested -= OnCancelRequested;
        if (_registry.IsGathering(Token)) _registry.MarkFailed(Token, reason: null);
        _stop.Dispose();
    }

    private void OnCancelRequested(object? sender, string token)
    {
        if (!_disposed && string.Equals(token, Token, StringComparison.Ordinal)) _stop.Cancel();
    }

    /// <summary>
    /// What is being read: one item by its own name, several by the folder they are in, as 1.x
    /// named them.
    /// </summary>
    internal static string DescribeSource(PaneSelectionSnapshot selection)
    {
        if (selection.Items.Count == 1 && !string.IsNullOrWhiteSpace(selection.Items[0].Name))
        {
            return selection.Items[0].Name;
        }

        var location = selection.Context.RelativePath;
        return string.IsNullOrWhiteSpace(location) ? "/" : location;
    }
}
