using System.Text;
using System.Text.Json;
using StorageHub.Contracts.Ipc;
using StorageHub.Desktop.Localization;

namespace StorageHub.Desktop;

public enum RemoteBrowserOperationStatus
{
    Succeeded,
    Failed,
    Canceled,
    Superseded,
    NoTarget
}

public enum RemoteBrowserNavigationKind
{
    Navigate,
    Back,
    Forward,
    Up,
    Refresh
}

public sealed record RemoteBrowserSnapshot(
    ConnectionSummary Connection,
    string RelativePath,
    IReadOnlyList<StorageListItem> Entries,
    string? ContinuationToken,
    string? RootIdentity = null,
    long IndexedEntryCount = 0)
{
    public bool HasMore => !string.IsNullOrEmpty(ContinuationToken);

    public string DisplayPath => RelativePath.Length == 0 ? "/" : "/" + RelativePath;
}

public sealed record RemoteConnectionLoadResult(
    RemoteBrowserOperationStatus Status,
    IReadOnlyList<ConnectionSummary> Connections,
    string? ErrorMessage = null);

public sealed record RemoteBrowserNavigationResult(
    RemoteBrowserOperationStatus Status,
    RemoteBrowserSnapshot? Snapshot = null,
    string? ErrorMessage = null,
    string? UnavailablePath = null,
    bool AppendedPage = false,
    bool NeedsTrust = false);

public static class RemoteBrowserPath
{
    public static bool TryNormalize(string? value, out string path, out string? errorMessage)
    {
        path = string.Empty;
        errorMessage = null;
        if (value is null)
        {
            errorMessage = Ui.Validation.EnterAPathRelativeToTheConnection;
            return false;
        }

        var candidate = value;
        if (candidate.Length > StorageIpcLimits.MaximumRelativePathLength || candidate.Any(char.IsControl))
        {
            errorMessage = Ui.Validation.TheRemotePathIsTooLongOr;
            return false;
        }

        if (candidate.StartsWith("//", StringComparison.Ordinal) ||
            candidate.StartsWith("\\\\", StringComparison.Ordinal) ||
            candidate.Length >= 2 && char.IsAsciiLetter(candidate[0]) && candidate[1] == ':')
        {
            errorMessage = Ui.Validation.EnterAPathRelativeToTheSelected;
            return false;
        }

        candidate = candidate.Replace('\\', '/');
        if (candidate.Length > 0 && candidate[0] == '/')
        {
            candidate = candidate[1..];
        }

        var segments = candidate.Normalize(NormalizationForm.FormC)
            .Split('/', StringSplitOptions.RemoveEmptyEntries);
        var canonical = new List<string>(segments.Length);
        foreach (var segment in segments)
        {
            if (segment == ".")
            {
                continue;
            }

            if (segment == ".." || ContainsEncodedTraversal(segment))
            {
                errorMessage = Ui.Validation.ParentTraversalIsNotAllowedInA;
                return false;
            }

            canonical.Add(segment);
        }

        path = string.Join('/', canonical);
        if (path.Length > StorageIpcLimits.MaximumRelativePathLength)
        {
            path = string.Empty;
            errorMessage = Ui.Validation.TheNormalizedRemotePathIsTooLong;
            return false;
        }

        return true;
    }

    public static string GetParent(string path)
    {
        var separator = path.LastIndexOf('/');
        return separator < 0 ? string.Empty : path[..separator];
    }

    private static bool ContainsEncodedTraversal(string segment)
    {
        if (!segment.Contains('%', StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            var decoded = segment;
            for (var pass = 0; pass < 2; pass++)
            {
                var previous = decoded;
                decoded = Uri.UnescapeDataString(decoded).Replace('\\', '/');
                if (decoded.Split('/', StringSplitOptions.RemoveEmptyEntries)
                    .Any(static part => part == ".."))
                {
                    return true;
                }

                if (decoded == previous)
                {
                    break;
                }
            }

            return decoded is "." or "..";
        }
        catch (UriFormatException)
        {
            return true;
        }
    }
}

public sealed class RemoteBrowserController : IAsyncDisposable
{
    public const int DefaultPageSize = StorageIpcLimits.MaximumStableIdentityPageSize;

    private readonly IRemoteStorageAgentClient _client;

    /// <summary>
    /// A pipe of its own for the folder tree's scan, so reading folders ahead never queues in front
    /// of the pane's own next navigation, which waits its turn on <see cref="_client"/>. Where a
    /// client was handed in, as a test does, the scan shares it.
    /// </summary>
    private readonly NamedPipeRemoteStorageAgentClient? _scanClient;
    private readonly object _operationLock = new();
    private readonly RemoteBrowserHistory _history = new();
    private CancellationTokenSource? _activeOperation;
    private long _operationSequence;
    private bool _disposed;

    public RemoteBrowserController(IRemoteStorageAgentClient? client = null)
    {
        _client = client ?? new NamedPipeRemoteStorageAgentClient();
        _scanClient = client is null ? new NamedPipeRemoteStorageAgentClient() : null;
    }

    public IReadOnlyList<ConnectionSummary> Connections { get; private set; } = [];

    public ConnectionSummary? SelectedConnection { get; private set; }

    public RemoteBrowserSnapshot? CurrentSnapshot { get; private set; }

    public bool CanGoBack => SelectedConnection is not null && _history.CanGoBack;

    public bool CanGoForward => SelectedConnection is not null && _history.CanGoForward;

    public bool CanGoUp => CurrentSnapshot is { RelativePath.Length: > 0 };

    public async Task<RemoteConnectionLoadResult> LoadConnectionsAsync(
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var operation = BeginOperation(cancellationToken);
        try
        {
            var response = await _client.ListConnectionsAsync(
                new ConnectionListRequest(
                    StorageIpcContract.CurrentVersion,
                    IncludeDisabled: false,
                    Limit: StorageIpcLimits.MaximumConnectionResults),
                operation.Cancellation.Token).ConfigureAwait(false);
            if (!IsCurrent(operation.Sequence))
            {
                return new(RemoteBrowserOperationStatus.Superseded, []);
            }

            if (response.Failure is not null)
            {
                return new(
                    RemoteBrowserOperationStatus.Failed,
                    [],
                    RemoteBrowserErrors.ForFailure(response.Failure));
            }

            Connections = response.Connections
                .Where(static connection => connection.IsEnabled)
                .OrderByDescending(static connection => connection.IsFavorite)
                .ThenBy(static connection => connection.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(static connection => connection.ConnectionId)
                .ToArray();
            if (SelectedConnection is not null &&
                !Connections.Any(connection => connection.ConnectionId == SelectedConnection.ConnectionId))
            {
                SelectedConnection = null;
                CurrentSnapshot = null;
                _history.Clear();
            }

            return new(RemoteBrowserOperationStatus.Succeeded, Connections);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(RemoteBrowserOperationStatus.Canceled, []);
        }
        catch (OperationCanceledException)
        {
            return new(RemoteBrowserOperationStatus.Superseded, []);
        }
        catch (Exception error) when (RemoteBrowserErrors.IsExpected(error))
        {
            return new(
                RemoteBrowserOperationStatus.Failed,
                [],
                RemoteBrowserErrors.ForException(error));
        }
        finally
        {
            EndOperation(operation);
        }
    }

    public async Task<RemoteBrowserNavigationResult> SelectConnectionAsync(
        Guid connectionId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var connection = Connections.FirstOrDefault(candidate =>
            candidate.ConnectionId == connectionId && candidate.IsEnabled);
        if (connection is null)
        {
            return new(
                RemoteBrowserOperationStatus.Failed,
                ErrorMessage: Ui.Validation.TheSavedConnectionIsNoLongerAvailable);
        }

        var operation = BeginOperation(cancellationToken);
        try
        {
            var test = await _client.TestConnectionAsync(
                new ConnectionTestRequest(StorageIpcContract.CurrentVersion, connectionId),
                operation.Cancellation.Token).ConfigureAwait(false);
            if (!IsCurrent(operation.Sequence))
            {
                return new(RemoteBrowserOperationStatus.Superseded);
            }

            if (!test.Succeeded || test.Failure is not null)
            {
                return new(
                    RemoteBrowserOperationStatus.Failed,
                    ErrorMessage: RemoteBrowserErrors.ForFailure(test.Failure),
                    NeedsTrust: RemoteBrowserErrors.NeedsTrust(test.Failure));
            }

            var listed = await ListPageAsync(connection, string.Empty, null, DefaultPageSize, operation.Cancellation.Token)
                .ConfigureAwait(false);
            if (!IsCurrent(operation.Sequence))
            {
                return new(RemoteBrowserOperationStatus.Superseded);
            }

            // The root of a bound profile always exists, so a NotFound root listing means the
            // namespace is empty rather than missing. Refusing selection here would make an empty
            // bucket impossible to open at all.
            if (listed.Failure is not null && listed.Failure.Category != StorageIpcFailureCategory.NotFound)
            {
                return new(
                    RemoteBrowserOperationStatus.Failed,
                    ErrorMessage: RemoteBrowserErrors.ForFailure(listed.Failure),
                    NeedsTrust: RemoteBrowserErrors.NeedsTrust(listed.Failure));
            }

            SelectedConnection = connection;
            _history.Reset(string.Empty);
            CurrentSnapshot = listed.Failure is null
                ? CreateSnapshot(connection, listed)
                : new RemoteBrowserSnapshot(connection, string.Empty, [], null, listed.RootIdentity, 0);
            return new(RemoteBrowserOperationStatus.Succeeded, CurrentSnapshot);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(RemoteBrowserOperationStatus.Canceled);
        }
        catch (OperationCanceledException)
        {
            return new(RemoteBrowserOperationStatus.Superseded);
        }
        catch (Exception error) when (RemoteBrowserErrors.IsExpected(error))
        {
            return new(
                RemoteBrowserOperationStatus.Failed,
                ErrorMessage: RemoteBrowserErrors.ForException(error));
        }
        finally
        {
            EndOperation(operation);
        }
    }

    public async Task<RemoteBrowserNavigationResult> NavigateAsync(
        RemoteBrowserNavigationKind kind,
        string? relativePath = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (SelectedConnection is null || CurrentSnapshot is null)
        {
            return new(RemoteBrowserOperationStatus.NoTarget);
        }

        string? normalizedPath = null;
        if (kind == RemoteBrowserNavigationKind.Navigate &&
            !RemoteBrowserPath.TryNormalize(relativePath, out normalizedPath, out var errorMessage))
        {
            return new(RemoteBrowserOperationStatus.Failed, ErrorMessage: errorMessage);
        }

        var target = _history.Resolve(kind, normalizedPath);
        if (target is null)
        {
            return new(RemoteBrowserOperationStatus.NoTarget);
        }

        var operation = BeginOperation(cancellationToken);
        try
        {
            var listed = await ListPageAsync(
                SelectedConnection,
                target,
                null,
                DefaultPageSize,
                operation.Cancellation.Token).ConfigureAwait(false);
            if (!IsCurrent(operation.Sequence))
            {
                return new(RemoteBrowserOperationStatus.Superseded);
            }

            if (listed.Failure is not null)
            {
                if (listed.Failure.Category == StorageIpcFailureCategory.NotFound)
                {
                    // An object store has no directory entry for a prefix that holds no keys, so a
                    // NotFound listing normally means "empty", not "deleted". The root of a bound
                    // profile always exists, and deeper containers are only treated as missing when
                    // the parent page positively proves their absence.
                    if (target.Length == 0)
                    {
                        return CommitEmptyContainer(kind, target, CurrentSnapshot.RootIdentity);
                    }

                    var missingPath = target;
                    var fallbackPath = RemoteBrowserPath.GetParent(target);
                    for (var depth = 0; depth < 256; depth++)
                    {
                        var fallback = await ListPageAsync(
                            SelectedConnection,
                            fallbackPath,
                            null,
                            DefaultPageSize,
                            operation.Cancellation.Token).ConfigureAwait(false);
                        if (!IsCurrent(operation.Sequence))
                        {
                            return new(RemoteBrowserOperationStatus.Superseded);
                        }

                        if (fallback.Failure is null)
                        {
                            if (depth == 0 && !ContainerIsAbsent(fallback, missingPath))
                            {
                                return CommitEmptyContainer(
                                    kind,
                                    missingPath,
                                    fallback.RootIdentity ?? CurrentSnapshot.RootIdentity);
                            }

                            _history.Commit(RemoteBrowserNavigationKind.Navigate, fallbackPath);
                            CurrentSnapshot = CreateSnapshot(SelectedConnection, fallback);
                            return new(
                                RemoteBrowserOperationStatus.Succeeded,
                                CurrentSnapshot,
                                Ui.Validation.ThatFolderNoLongerExistsStorageHubMoved,
                                missingPath);
                        }

                        if (fallback.Failure.Category != StorageIpcFailureCategory.NotFound || fallbackPath.Length == 0)
                        {
                            break;
                        }

                        fallbackPath = RemoteBrowserPath.GetParent(fallbackPath);
                    }
                }

                return new(
                    RemoteBrowserOperationStatus.Failed,
                    ErrorMessage: RemoteBrowserErrors.ForFailure(listed.Failure),
                    NeedsTrust: RemoteBrowserErrors.NeedsTrust(listed.Failure));
            }

            _history.Commit(kind, target);
            CurrentSnapshot = CreateSnapshot(SelectedConnection, listed);
            return new(RemoteBrowserOperationStatus.Succeeded, CurrentSnapshot);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(RemoteBrowserOperationStatus.Canceled);
        }
        catch (OperationCanceledException)
        {
            return new(RemoteBrowserOperationStatus.Superseded);
        }
        catch (Exception error) when (RemoteBrowserErrors.IsExpected(error))
        {
            return new(
                RemoteBrowserOperationStatus.Failed,
                ErrorMessage: RemoteBrowserErrors.ForException(error));
        }
        finally
        {
            EndOperation(operation);
        }
    }

    public async Task<RemoteBrowserNavigationResult> LoadMoreAsync(
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var current = CurrentSnapshot;
        if (SelectedConnection is null || current is null || !current.HasMore)
        {
            return new(RemoteBrowserOperationStatus.NoTarget);
        }

        var operation = BeginOperation(cancellationToken);
        try
        {
            var listed = await ListPageAsync(
                SelectedConnection,
                current.RelativePath,
                current.ContinuationToken,
                DefaultPageSize,
                operation.Cancellation.Token).ConfigureAwait(false);
            if (!IsCurrent(operation.Sequence) ||
                CurrentSnapshot != current ||
                SelectedConnection.ConnectionId != current.Connection.ConnectionId)
            {
                return new(RemoteBrowserOperationStatus.Superseded);
            }

            if (listed.Failure is not null)
            {
                return new(
                    RemoteBrowserOperationStatus.Failed,
                    ErrorMessage: RemoteBrowserErrors.ForFailure(listed.Failure),
                    NeedsTrust: RemoteBrowserErrors.NeedsTrust(listed.Failure));
            }

            if (!string.Equals(listed.RootIdentity, current.RootIdentity, StringComparison.Ordinal) ||
                string.Equals(listed.ContinuationToken, current.ContinuationToken, StringComparison.Ordinal) ||
                listed.Entries.Any(next => current.Entries.Any(existing =>
                    string.Equals(existing.RelativePath, next.RelativePath, StringComparison.Ordinal))))
            {
                return new(
                    RemoteBrowserOperationStatus.Failed,
                    ErrorMessage: Ui.Validation.TheProviderReturnedAnInconsistentNextPage);
            }

            CurrentSnapshot = current with
            {
                Entries = listed.Entries,
                ContinuationToken = listed.ContinuationToken,
                IndexedEntryCount = checked(current.IndexedEntryCount + listed.Entries.Length)
            };
            return new(RemoteBrowserOperationStatus.Succeeded, CurrentSnapshot, AppendedPage: true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new(RemoteBrowserOperationStatus.Canceled);
        }
        catch (OperationCanceledException)
        {
            return new(RemoteBrowserOperationStatus.Superseded);
        }
        catch (Exception error) when (RemoteBrowserErrors.IsExpected(error))
        {
            return new(
                RemoteBrowserOperationStatus.Failed,
                ErrorMessage: RemoteBrowserErrors.ForException(error));
        }
        finally
        {
            EndOperation(operation);
        }
    }

    /// <summary>How long a free-space read may hold the pane's pipe before it is given up.</summary>
    private static readonly TimeSpan SpaceTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The free space behind the folder being shown, or null wherever it is not known: a provider
    /// that does not report it, an agent too old to be asked, or one that did not answer in time.
    /// </summary>
    /// <remarks>
    /// Not an operation of its own, so it neither cancels a navigation nor is cancelled by one: the
    /// two queue on the pane's one pipe, and the deadline keeps a slow server from holding a
    /// navigation behind a figure that is only a nicety. A failure is never reported; the status
    /// line just leaves the figure out.
    /// </remarks>
    public async Task<FolderSpace?> GetSpaceAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || CurrentSnapshot is not { } snapshot) return null;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(SpaceTimeout);
        try
        {
            var response = await _client.GetSpaceAsync(
                new StorageSpaceRequest(
                    StorageIpcContract.CurrentVersion,
                    snapshot.Connection.ConnectionId,
                    snapshot.RelativePath),
                deadline.Token).ConfigureAwait(false);
            return FolderSpace.From(response.Space);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception error) when (error is NotSupportedException || RemoteBrowserErrors.IsExpected(error))
        {
            return null;
        }
    }

    public void CancelCurrentOperation()
    {
        CancellationTokenSource? operation;
        lock (_operationLock)
        {
            _operationSequence = checked(_operationSequence + 1);
            operation = _activeOperation;
            _activeOperation = null;
        }

        TryCancel(operation);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancellationTokenSource? operation;
        lock (_operationLock)
        {
            operation = _activeOperation;
            _activeOperation = null;
        }


        TryCancel(operation);

        if (_scanClient is not null) await _scanClient.DisposeAsync().ConfigureAwait(false);
        await _client.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// The folders directly inside a folder of the selected connection, for the folder tree. Never
    /// a navigation: nothing here touches the history or the current listing.
    /// </summary>
    /// <remarks>
    /// A few pages at most, so one folder of a million entries is not read to the end for the sake
    /// of a tree. A failure is an answer of null, not an error: it is a read made ahead of being
    /// asked for, and a server that refuses it should not put a message in front of anybody.
    /// </remarks>
    internal async Task<IReadOnlyList<PaneFolder>?> ListFoldersAsync(
        string path,
        int maximum,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (_disposed || SelectedConnection is not { } connection) return null;

        const int MaximumPages = 5;
        var folders = new List<PaneFolder>();
        string? continuation = null;
        try
        {
            for (var page = 0; page < MaximumPages && folders.Count < maximum; page++)
            {
                var listed = await ListPageAsync(
                    connection, path, continuation, DefaultPageSize, cancellationToken, _scanClient)
                    .ConfigureAwait(false);
                if (listed.Failure is not null) return folders.Count == 0 ? null : folders;

                foreach (var entry in listed.Entries)
                {
                    if (!entry.IsContainer) continue;
                    folders.Add(new PaneFolder(entry.Name, entry.RelativePath, entry.Name.StartsWith('.')));
                    if (folders.Count >= maximum) break;
                }

                continuation = listed.ContinuationToken;
                if (string.IsNullOrEmpty(continuation)) break;
            }

            return folders;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error) when (RemoteBrowserErrors.IsExpected(error))
        {
            return null;
        }
    }

    private async Task<StorageListPageResponse> ListPageAsync(
        ConnectionSummary connection,
        string path,
        string? continuationToken,
        int pageSize,
        CancellationToken cancellationToken,
        IRemoteStorageAgentClient? client = null)
    {
        var response = await (client ?? _client).ListStorageAsync(
            new StorageListPageRequest(
                StorageIpcContract.CurrentVersion,
                connection.ConnectionId,
                path,
                pageSize,
                continuationToken,
                IncludeVersions: false,
                Recursive: false),
            cancellationToken).ConfigureAwait(false);

        if (response.Failure is not null || connection.Provider != StorageConnectionProvider.S3)
            return response;

        // S3 may return the marker object for the folder being listed as a directory entry.
        // Match the full path so a real child such as v1/v1 is still shown under v1.
        return response with
        {
            Entries = [.. response.Entries.Where(entry =>
                !entry.IsContainer || !string.Equals(entry.RelativePath, response.RelativePath, StringComparison.Ordinal))]
        };
    }

    /// <summary>
    /// Commits a navigation to a container that exists but returned no listing, presenting it as
    /// an empty folder instead of redirecting the caller elsewhere.
    /// </summary>
    private RemoteBrowserNavigationResult CommitEmptyContainer(
        RemoteBrowserNavigationKind kind,
        string target,
        string? rootIdentity)
    {
        _history.Commit(kind, target);
        CurrentSnapshot = new RemoteBrowserSnapshot(
            SelectedConnection!,
            target,
            [],
            null,
            rootIdentity,
            0);
        return new(RemoteBrowserOperationStatus.Succeeded, CurrentSnapshot);
    }

    /// <summary>
    /// Reports whether a parent page proves that a child container no longer exists. Absence is
    /// only claimed for a complete page; an unread continuation could still hold the child, and
    /// presenting an empty folder is safer than moving the user somewhere they did not ask for.
    /// </summary>
    private static bool ContainerIsAbsent(StorageListPageResponse parent, string missingPath)
    {
        if (!string.IsNullOrEmpty(parent.ContinuationToken))
        {
            return false;
        }

        foreach (var entry in parent.Entries)
        {
            if (string.Equals(entry.RelativePath, missingPath, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static RemoteBrowserSnapshot CreateSnapshot(
        ConnectionSummary connection,
        StorageListPageResponse response) => new(
        connection,
        response.RelativePath,
        response.Entries,
        response.ContinuationToken,
        response.RootIdentity,
        response.Entries.Length);

    private RemoteBrowserOperation BeginOperation(CancellationToken cancellationToken)
    {
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        long sequence;
        CancellationTokenSource? previous;
        lock (_operationLock)
        {
            if (_disposed)
            {
                cancellation.Dispose();
                throw new ObjectDisposedException(nameof(RemoteBrowserController));
            }

            sequence = _operationSequence = checked(_operationSequence + 1);
            previous = _activeOperation;
            _activeOperation = cancellation;
        }

        TryCancel(previous);

        return new RemoteBrowserOperation(sequence, cancellation);
    }

    private bool IsCurrent(long sequence) =>
        Volatile.Read(ref _operationSequence) == sequence && !_disposed;

    private void EndOperation(RemoteBrowserOperation operation)
    {
        lock (_operationLock)
        {
            if (ReferenceEquals(_activeOperation, operation.Cancellation))
            {
                _activeOperation = null;
            }
        }

        operation.Cancellation.Dispose();
    }

    private sealed record RemoteBrowserOperation(long Sequence, CancellationTokenSource Cancellation);

    private static void TryCancel(CancellationTokenSource? cancellation)
    {
        try
        {
            cancellation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The superseded operation completed between capture and cancellation.
        }
    }
}

internal sealed class RemoteBrowserHistory
{
    private readonly List<string> _paths = [];
    private int _index = -1;

    public bool CanGoBack => _index > 0;

    public bool CanGoForward => _index >= 0 && _index < _paths.Count - 1;

    public void Reset(string path)
    {
        _paths.Clear();
        _paths.Add(path);
        _index = 0;
    }

    public void Clear()
    {
        _paths.Clear();
        _index = -1;
    }

    public string? Resolve(RemoteBrowserNavigationKind kind, string? explicitPath) => kind switch
    {
        RemoteBrowserNavigationKind.Navigate => explicitPath,
        RemoteBrowserNavigationKind.Back when CanGoBack => _paths[_index - 1],
        RemoteBrowserNavigationKind.Forward when CanGoForward => _paths[_index + 1],
        RemoteBrowserNavigationKind.Up when _index >= 0 && _paths[_index].Length > 0 =>
            RemoteBrowserPath.GetParent(_paths[_index]),
        RemoteBrowserNavigationKind.Refresh when _index >= 0 => _paths[_index],
        _ => null
    };

    public void Commit(RemoteBrowserNavigationKind kind, string path)
    {
        switch (kind)
        {
            case RemoteBrowserNavigationKind.Back:
                _index--;
                break;
            case RemoteBrowserNavigationKind.Forward:
                _index++;
                break;
            case RemoteBrowserNavigationKind.Refresh:
                break;
            case RemoteBrowserNavigationKind.Navigate:
            case RemoteBrowserNavigationKind.Up:
                if (_index >= 0 && string.Equals(_paths[_index], path, StringComparison.Ordinal))
                {
                    break;
                }

                if (_index < _paths.Count - 1)
                {
                    _paths.RemoveRange(_index + 1, _paths.Count - _index - 1);
                }

                _paths.Add(path);
                _index = _paths.Count - 1;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, Ui.Validation.UnknownRemoteNavigationKind);
        }
    }
}

internal static class RemoteBrowserErrors
{
    public static bool IsExpected(Exception error) => error is
        IOException or
        TimeoutException or
        UnauthorizedAccessException or
        InvalidDataException or
        InvalidOperationException or
        JsonException or
        ArgumentException;

    /// <summary>
    /// What to tell somebody about a failed call, and a note to the desktop that the agent could
    /// not be reached when that is what it was. The pane showing this text and the status bar have
    /// to agree: without the report the bar kept saying "connected" until its next poll, which
    /// found a healthy agent on a fresh connection and never saw the broken one the pane used.
    /// </summary>
    public static string ForException(Exception error)
    {
        if (DesktopAgentAvailability.IsTransportFault(error))
        {
            _ = DesktopAgentAvailability.ReportFailure(error);
        }

        return Describe(error);
    }

    private static string Describe(Exception error) => error switch
    {
        TimeoutException => Ui.Validation.TheBackgroundAgentDidNotRespondIn,
        UnauthorizedAccessException => Ui.Validation.StorageHubCouldNotAuthenticateToTheLocal,
        IOException => Ui.Validation.TheBackgroundAgentIsUnavailable,
        InvalidDataException or JsonException => Ui.Validation.TheBackgroundAgentReturnedAnInvalidResponse,
        _ => Ui.Validation.TheRemoteLocationCouldNotBeOpened
    };

    /// <remarks>
    /// The codes first: since CL.Storage 4.8.93 a failure says which of several things went wrong
    /// under one category -- a login refused versus a folder refused, a server that cannot be
    /// reached versus one that dropped the connection -- and the agent passes the code through.
    /// </remarks>
    /// <summary>
    /// Whether the failure is the server's identity: a host key or certificate that is not the
    /// trusted one, or none trusted yet. Somebody can fix that from the connection's Trust tab.
    /// </summary>
    public static bool NeedsTrust(StorageIpcFailure? failure) =>
        failure is not null &&
        (failure.Category == StorageIpcFailureCategory.Security ||
            failure.Code.StartsWith("storage.trust.", StringComparison.Ordinal));

    public static string ForFailure(StorageIpcFailure? failure) => failure?.Code switch
    {
        "storage.permission_denied" => Ui.Validation.TheProviderAcceptedTheLoginButRefused,
        "storage.connection_failed" => Ui.Validation.TheProviderCouldNotBeReached,
        "storage.connection_lost" => Ui.Validation.TheProviderDroppedTheConnection,
        "storage.server_busy" => Ui.Validation.TheProviderIsBusyOrLimitingConnections,
        "storage.quota_exceeded" => Ui.Validation.TheProviderIsOutOfSpaceOr,
        "storage.trust.host_key_rejected" => Ui.Validation.TheProviderPresentedAHostKeyThat,
        "storage.tls_failure" => Ui.Validation.TheSecureConnectionToTheProviderFailed,
        _ => ForCategory(failure)
    };

    private static string ForCategory(StorageIpcFailure? failure) => failure?.Category switch
    {
        StorageIpcFailureCategory.Validation => Ui.Validation.TheRemotePathOrConnectionSettingsAre,
        StorageIpcFailureCategory.NotFound => Ui.Validation.TheRemoteFolderOrSavedConnectionWas,
        StorageIpcFailureCategory.Unauthorized =>
            Ui.Validation.TheProviderRejectedTheSavedUsernameOr,
        StorageIpcFailureCategory.Security =>
            Ui.Validation.TheSavedServerIdentityTrustDecisionIs,
        StorageIpcFailureCategory.Timeout => Ui.Validation.TheRemoteProviderDidNotRespondIn,
        StorageIpcFailureCategory.Cancelled => Ui.Validation.TheRemoteRequestWasCancelled,
        StorageIpcFailureCategory.Unsupported => Ui.Validation.ThisProviderDoesNotSupportTheRequested,
        StorageIpcFailureCategory.Integrity => Ui.Validation.TheProviderReturnedAnInvalidListing,
        StorageIpcFailureCategory.Unavailable => Ui.Validation.TheRemoteProviderIsTemporarilyUnavailable,
        _ => Ui.Validation.TheRemoteLocationCouldNotBeOpened
    };
}
