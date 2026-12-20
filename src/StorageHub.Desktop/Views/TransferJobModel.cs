using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using StorageHub.Contracts.Ipc;
using StorageHub.Desktop.Localization;

namespace StorageHub.Desktop.Views;

/// <summary>
/// One job's details, read again every second while its window is open: how far it has got, as a
/// bar in parts and in figures; how fast, with the last minute drawn; whether its folders are
/// still being read; the two connections and how much of each it holds; and what is running, which
/// folders it is made of, and what failed.
/// </summary>
/// <remarks>
/// It reads the agent itself rather than the queue's rows, so it shows the job whichever tab the
/// queue is on. The reading of the folders is the desktop's own, from the registry the queue's
/// rows come from.
/// </remarks>
internal sealed class TransferJobModel : INotifyPropertyChanged, IAsyncDisposable
{
    /// <summary>How many speed samples the chart holds: a minute, one a second.</summary>
    internal const int SpeedSamples = 60;

    private const int RunningShown = 64;
    private const int FailedShown = 100;
    private const int FoldersShown = 100;

    private static readonly TransferQueueState[] FailedStates =
    [
        TransferQueueState.Failed,
        TransferQueueState.Interrupted,
        TransferQueueState.NeedsReconciliation,
        TransferQueueState.RestartRequired,
        TransferQueueState.BlockedCredential,
        TransferQueueState.BlockedTrust,
    ];

    private readonly TransferQueueModel _queue;
    private readonly ITransferQueueAgentClient _client;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly List<double> _speeds = [];
    private bool _reading;
    private int _ticks;
    private TransferGroupSummary? _job;
    private PendingDropEntry? _scan;
    private bool _unavailable;
    private string _message = string.Empty;

    internal TransferJobModel(TransferQueueModel queue, TransferRow row)
    {
        ArgumentNullException.ThrowIfNull(queue);
        ArgumentNullException.ThrowIfNull(row);
        _queue = queue;
        Id = row.Id;
        _job = row.Job;
        _scan = row.Scan;
        _client = queue.OpenClient();
        CancelCommand = new RelayCommand(_ => _ = ActAsync(TransferGroupAction.Cancel), _ => CanCancel);
        RetryCommand = new RelayCommand(_ => _ = ActAsync(TransferGroupAction.Retry), _ => CanRetry);
        CloseCommand = new RelayCommand(_ => CloseRequested?.Invoke(this, EventArgs.Empty));
        Recompute();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Raised when Close is pressed; the window closes itself.</summary>
    internal event EventHandler? CloseRequested;

    internal Guid Id { get; }

    public ICommand CancelCommand { get; }

    public ICommand RetryCommand { get; }

    public ICommand CloseCommand { get; }

    // Labels.
    public static string FromLabel => Ui.Transfer.JobFrom;
    public static string ToLabel => Ui.Transfer.JobTo;
    public static string FilesLabel => Ui.Transfer.JobMetricFiles;
    public static string DataLabel => Ui.Transfer.JobMetricData;
    public static string SpeedLabel => Ui.Transfer.JobMetricSpeed;
    public static string TimeLeftLabel => Ui.Transfer.JobMetricTimeLeft;
    public static string ConnectionsLabel => Ui.Transfer.JobMetricConnections;
    public static string FailedLabel => Ui.Transfer.JobMetricFailed;
    public static string SpeedHistoryLabel => Ui.Transfer.JobSpeedHistory;
    public static string RunningTabLabel => Ui.Transfer.JobTabRunning;
    public static string FoldersTabLabel => Ui.Transfer.JobTabFolders;
    public static string FailedTabLabel => Ui.Transfer.JobTabFailed;
    public static string NothingRunningText => Ui.Transfer.JobNothingRunning;
    public static string NoFailuresText => Ui.Transfer.JobNoFailures;
    public static string CancelLabel => Ui.Transfer.JobCancel;
    public static string RetryLabel => Ui.Transfer.JobRetryFailed;
    public static string CloseLabel => Ui.Transfer.JobClose;
    public static string LegendDone => Ui.Transfer.JobLegendDone;
    public static string LegendRunning => Ui.Transfer.JobLegendRunning;
    public static string LegendFailed => Ui.Transfer.JobLegendFailed;
    public static string LegendWaiting => Ui.Transfer.JobLegendWaiting;

    // The header.
    public string Title { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string Subtitle { get; private set; } = string.Empty;
    public string StateText { get; private set; } = string.Empty;
    public bool IsActive { get; private set; }
    public bool IsSuccess { get; private set; }
    public bool IsDanger { get; private set; }
    public bool IsWarning { get; private set; }

    // The two ends.
    public JobEndpoint? Source { get; private set; }
    public JobEndpoint? Destination { get; private set; }

    // The progress.
    public string Percent { get; private set; } = "0%";
    public string BytesLine { get; private set; } = string.Empty;
    public double BytesPercent { get; private set; }
    public JobShares? Shares { get; private set; }
    public string LegendDoneCount { get; private set; } = "0";
    public string LegendRunningCount { get; private set; } = "0";
    public string LegendFailedCount { get; private set; } = "0";
    public string LegendWaitingCount { get; private set; } = "0";

    // The figures.
    public string Files { get; private set; } = "-";
    public string Data { get; private set; } = "-";
    public string Speed { get; private set; } = "-";
    public string TimeLeft { get; private set; } = "-";
    public string TimeLeftLine => Ui.Format(Ui.Transfer.JobTimeLeftFormat, TimeLeft);
    public bool HasTimeLeft => TimeLeft != "-";
    public string ActiveConnections { get; private set; } = "0";
    public string FailedCount { get; private set; } = "0";
    public bool HasFailures { get; private set; }
    public IReadOnlyList<double> SpeedHistory { get; private set; } = [];
    public string PeakSpeed { get; private set; } = string.Empty;

    // The reading of the folders.
    public bool IsScanning { get; private set; }
    public string ScanText { get; private set; } = string.Empty;

    // The lists.
    public ObservableCollection<JobFileLine> Running { get; } = [];
    public ObservableCollection<JobFolderLine> Folders { get; } = [];
    public ObservableCollection<JobFileLine> Failures { get; } = [];
    public bool HasRunning => Running.Count > 0;
    public bool HasNoRunning => Running.Count == 0;
    public bool HasNoFailures => Failures.Count == 0;
    public string RunningTabHeader => Ui.Format(Ui.Transfer.JobTabCountFormat, RunningTabLabel, Running.Count.ToString("N0", CultureInfo.CurrentCulture));
    public string FoldersTabHeader => Ui.Format(Ui.Transfer.JobTabCountFormat, FoldersTabLabel, Folders.Count.ToString("N0", CultureInfo.CurrentCulture));
    public string FailedTabHeader => Ui.Format(Ui.Transfer.JobTabCountFormat, FailedTabLabel, FailedCount);

    /// <summary>Said under the buttons: an action's outcome, or that the agent cannot be read.</summary>
    public string Message
    {
        get => _message;
        private set
        {
            if (_message == value) return;
            _message = value;
            Raise(nameof(Message));
        }
    }

    public bool CanCancel { get; private set; }
    public bool CanRetry { get; private set; }

    /// <summary>Reads the job again. Every few seconds also its folders, which costs more.</summary>
    internal async Task RefreshAsync()
    {
        if (_reading || _lifetime.IsCancellationRequested) return;
        _reading = true;
        try
        {
            var token = _lifetime.Token;
            var listed = await _client.ListGroupsAsync(
                new TransferGroupListRequest(
                    TransferQueueIpcContract.CurrentVersion,
                    Enum.GetValues<TransferQueueState>()),
                token).ConfigureAwait(true);
            _job = listed.Groups.FirstOrDefault(group => group.Group.Id == Id)
                ?? _queue.FindJob(Id)?.Job
                ?? _job;
            _scan = _queue.PendingDrops?.Snapshot()
                .FirstOrDefault(drop => drop.JobId == Id && drop.State == PendingDropState.Gathering);

            var running = await ListAsync([.. TransferQueueModel.RunningStates], RunningShown, token).ConfigureAwait(true);
            Replace(Running, running.Select(Line));

            if (_ticks % 3 == 0)
            {
                var failed = await ListAsync(FailedStates, FailedShown, token).ConfigureAwait(true);
                Replace(Failures, failed.Select(Line));
                try
                {
                    var folders = await _client.ListGroupFoldersAsync(
                        new TransferGroupFoldersRequest(TransferQueueIpcContract.CurrentVersion, Id, FoldersShown),
                        token).ConfigureAwait(true);
                    if (folders.Failure is null) Replace(Folders, folders.Folders.Select(FolderLine));
                }
                catch (NotSupportedException)
                {
                    // An agent from before folders: the tab stays empty.
                }
            }

            _ticks++;
            _speeds.Add(_job?.BytesPerSecond ?? 0);
            if (_speeds.Count > SpeedSamples) _speeds.RemoveAt(0);
            _unavailable = false;
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error) when (error is IOException or TimeoutException or InvalidOperationException or
            InvalidDataException or NotSupportedException or ObjectDisposedException or UnauthorizedAccessException)
        {
            _unavailable = true;
        }
        finally
        {
            _reading = false;
        }

        Recompute();
    }

    private async Task<TransferQueueSummary[]> ListAsync(TransferQueueState[] states, int count, CancellationToken token)
    {
        var page = await _client.ListAsync(
            new TransferListRequest(
                TransferQueueIpcContract.CurrentVersion,
                states,
                PageSize: Math.Min(count, TransferQueueIpcLimits.MaximumPageSize),
                Scope: TransferListScope.Group,
                GroupId: Id),
            token).ConfigureAwait(true);
        return page.Failure is null ? page.Transfers : [];
    }

    private async Task ActAsync(TransferGroupAction action)
    {
        if (action == TransferGroupAction.Cancel && _scan is { } reading)
        {
            _queue.PendingDrops?.RequestCancel(reading.Token);
        }

        var affected = await _queue.MutateJobAsync(Id, action).ConfigureAwait(true);
        Message = affected is { } count
            ? Ui.Format(
                action == TransferGroupAction.Cancel ? Ui.Transfer.JobCancelledFormat : Ui.Transfer.JobRetriedFormat,
                count.ToString("N0", CultureInfo.CurrentCulture))
            : Ui.Transfer.JobActionFailed;
        await RefreshAsync().ConfigureAwait(true);
    }

    /// <summary>Works every figure out from what was last read, and says they changed.</summary>
    private void Recompute()
    {
        var job = _job;
        var counts = job?.StateCounts ?? [];
        int Count(params TransferQueueState[] states) =>
            states.Sum(state => counts.TryGetValue(state, out var value) ? value : 0);
        var total = counts.Values.Sum();
        var running = Count([.. TransferQueueModel.RunningStates]);
        var queued = Count(TransferQueueState.Pending, TransferQueueState.Retrying);
        var paused = Count(TransferQueueState.Paused);
        var failed = Count(FailedStates);
        var done = Count(TransferQueueState.Completed);
        var cancelled = Count(TransferQueueState.Cancelled);
        var scanning = _scan is not null;

        Name = job?.Group.Name ?? string.Empty;
        Title = Ui.Format(Ui.Transfer.JobDetailsTitleFormat, Name);
        var operation = job?.Operation == TransferQueueOperation.Move ? Ui.Transfer.JobMovingFormat : Ui.Transfer.JobCopyingFormat;
        Subtitle = job is null
            ? string.Empty
            : Ui.Format(
                Ui.Transfer.JobSubtitleFormat,
                Ui.Format(operation, Ui.Format(Ui.Transfer.JobFileCountFormat, total.ToString("N0", CultureInfo.CurrentCulture))),
                job.UpdatedUtc.ToLocalTime().ToString("T", CultureInfo.CurrentCulture));

        (StateText, IsActive, IsSuccess, IsDanger, IsWarning) =
            scanning ? (Ui.Transfer.JobStateScanning, true, false, false, false)
            : running > 0 ? (Ui.Transfer.JobStateRunning, true, false, false, false)
            : queued > 0 ? (Ui.Transfer.JobStateQueued, false, false, false, true)
            : paused > 0 ? (Ui.Transfer.JobStatePaused, false, false, false, true)
            : failed > 0 ? (Ui.Transfer.JobStateFailed, false, false, true, false)
            : cancelled > 0 && done == 0 ? (Ui.Transfer.JobStateCancelled, false, false, false, true)
            : (Ui.Transfer.JobStateCompleted, false, true, false, false);

        if (job is not null)
        {
            Source = Endpoint(job.SourceConnectionId, job.Group.SourcePath, running);
            Destination = Endpoint(job.DestinationConnectionId, job.Group.DestinationPath, running);
        }

        var expected = job?.ExpectedBytes ?? 0;
        var copied = job?.CompletedBytes ?? 0;
        double fraction = total > 0 && done == total ? 1
            : expected > 0 ? Math.Clamp((double)copied / expected, 0, 1)
            : total > 0 ? (double)done / total
            : 0;
        Percent = string.Create(CultureInfo.CurrentCulture, $"{fraction * 100:0.#}%");
        BytesPercent = fraction * 100;
        BytesLine = Ui.Format(Ui.Transfer.JobBytesFormat, UiFormatting.FormatBytes(copied), UiFormatting.FormatBytes(expected));
        Shares = new JobShares(done, running, failed, paused, total);
        LegendDoneCount = done.ToString("N0", CultureInfo.CurrentCulture);
        LegendRunningCount = running.ToString("N0", CultureInfo.CurrentCulture);
        LegendFailedCount = failed.ToString("N0", CultureInfo.CurrentCulture);
        LegendWaitingCount = (queued + paused).ToString("N0", CultureInfo.CurrentCulture);

        Files = Ui.Format(Ui.Transfer.JobOfFormat, done.ToString("N0", CultureInfo.CurrentCulture), total.ToString("N0", CultureInfo.CurrentCulture))
            + (scanning ? "+" : string.Empty);
        Data = UiFormatting.FormatBytes(copied);
        var rate = job?.BytesPerSecond ?? 0;
        Speed = rate > 0 ? Ui.Format(Ui.Shell.StatusTransferRateFormat, UiFormatting.FormatBytes(rate)) : "-";
        TimeLeft = rate > 0 && expected > copied && !scanning
            ? UiFormatting.FormatDuration(TimeSpan.FromSeconds((double)(expected - copied) / rate))
            : "-";
        ActiveConnections = running.ToString("N0", CultureInfo.CurrentCulture);
        FailedCount = failed.ToString("N0", CultureInfo.CurrentCulture);
        HasFailures = failed > 0;
        SpeedHistory = [.. _speeds];
        PeakSpeed = _speeds.Count > 0 && _speeds.Max() > 0
            ? Ui.Format(Ui.Transfer.JobPeakFormat, Ui.Format(Ui.Shell.StatusTransferRateFormat, UiFormatting.FormatBytes((long)_speeds.Max())))
            : string.Empty;

        IsScanning = scanning;
        ScanText = _scan is { } reading
            ? reading.FilesFound == 0 && reading.FoldersFound == 0
                ? Ui.Transfer.JobScanning
                : Ui.Format(
                    Ui.Transfer.JobScanningFormat,
                    reading.FilesFound.ToString("N0", CultureInfo.CurrentCulture),
                    reading.FoldersFound.ToString("N0", CultureInfo.CurrentCulture))
            : Ui.Format(Ui.Transfer.JobScanCompleteFormat, total.ToString("N0", CultureInfo.CurrentCulture));

        CanCancel = running + queued + paused > 0 || scanning;
        CanRetry = failed + paused > 0;
        if (_unavailable) Message = Ui.Transfer.JobAgentUnavailable;
        else if (Message == Ui.Transfer.JobAgentUnavailable) Message = string.Empty;

        Raise(string.Empty);
        (CancelCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (RetryCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    /// <summary>One end of the job: its connection, what kind it is and where, and how busy.</summary>
    private JobEndpoint Endpoint(Guid connectionId, string path, int running)
    {
        var card = _queue.ConnectionCard?.Invoke(connectionId);
        var name = card?.Name
            ?? _queue.ConnectionName?.Invoke(connectionId)
            ?? (Path.IsPathFullyQualified(path) ? Ui.Transfer.JobThisPc : connectionId.ToString("N", CultureInfo.InvariantCulture)[..8]);
        var kind = card is null
            ? Path.IsPathFullyQualified(path) ? Ui.Transfer.JobLocalDisk : string.Empty
            : string.IsNullOrWhiteSpace(card.Endpoint)
                ? card.Descriptor.DisplayName
                : Ui.Format(Ui.Transfer.JobProviderEndpointFormat, card.Descriptor.DisplayName, card.Endpoint);
        return new JobEndpoint(
            name,
            kind,
            path.Length == 0 ? "/" : path,
            Ui.Format(Ui.Transfer.JobConnectionsFormat, running.ToString("N0", CultureInfo.CurrentCulture)),
            card?.AccentHex);
    }

    private JobFileLine Line(TransferQueueSummary transfer)
    {
        var path = transfer.SourcePath;
        var name = path.Length == 0 ? "/" : path[(path.LastIndexOf('/') + 1)..];
        var fraction = TransferQueueModel.ProgressFractionOf(transfer);
        return new JobFileLine(
            transfer.TransferId,
            name.Length == 0 ? path : name,
            path,
            TransferQueueModel.DescribeProgress(transfer),
            (fraction ?? 0) * 100,
            fraction is not null,
            transfer.ErrorSummary is { Length: > 0 } error
                ? Ui.Format(Ui.Transfer.StateWithErrorFormat, UiEnumNames.Describe(transfer.State), error)
                : UiEnumNames.Describe(transfer.State),
            transfer.ExpectedBytes is { } size ? UiFormatting.FormatBytes(size) : string.Empty);
    }

    private static JobFolderLine FolderLine(TransferGroupFolderSummary folder)
    {
        var counts = folder.StateCounts;
        var total = counts.Values.Sum();
        var done = counts.TryGetValue(TransferQueueState.Completed, out var finished) ? finished : 0;
        var failed = FailedStates.Sum(state => counts.TryGetValue(state, out var value) ? value : 0);
        var running = TransferQueueModel.RunningStates.Sum(state => counts.TryGetValue(state, out var value) ? value : 0);
        var paused = counts.TryGetValue(TransferQueueState.Paused, out var held) ? held : 0;
        double fraction = total > 0 && done == total ? 1
            : folder.ExpectedBytes > 0 ? Math.Clamp((double)folder.CompletedBytes / folder.ExpectedBytes, 0, 1)
            : total > 0 ? (double)done / total
            : 0;
        return new JobFolderLine(
            folder.Name.Length == 0 ? Ui.Transfer.GroupLooseFiles : folder.Name,
            folder.Name.Length == 0,
            Ui.Format(
                Ui.Transfer.GroupProgressFormat,
                done.ToString("N0", CultureInfo.CurrentCulture),
                total.ToString("N0", CultureInfo.CurrentCulture)),
            Ui.Format(
                Ui.Transfer.JobBytesFormat,
                UiFormatting.FormatBytes(folder.CompletedBytes),
                UiFormatting.FormatBytes(folder.ExpectedBytes)),
            string.Create(CultureInfo.CurrentCulture, $"{fraction * 100:0}%"),
            new JobShares(done, running, failed, paused, total),
            failed > 0 ? Ui.Format(Ui.Transfer.GroupFailedFormat, failed.ToString("N0", CultureInfo.CurrentCulture)) : string.Empty);
    }

    /// <summary>
    /// Brings a list to what was read, keeping the lines that are still there in place, so a
    /// running file's line does not flicker each second as it is replaced by an identical one.
    /// </summary>
    private void Replace<T>(ObservableCollection<T> lines, IEnumerable<T> read)
    {
        var fresh = read.ToList();
        if (lines.SequenceEqual(fresh)) return;
        lines.Clear();
        foreach (var line in fresh) lines.Add(line);
        Raise(nameof(HasRunning));
        Raise(nameof(HasNoRunning));
        Raise(nameof(HasNoFailures));
        Raise(nameof(RunningTabHeader));
        Raise(nameof(FoldersTabHeader));
        Raise(nameof(FailedTabHeader));
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public async ValueTask DisposeAsync()
    {
        if (_lifetime.IsCancellationRequested) return;
        await _lifetime.CancelAsync().ConfigureAwait(false);
        _lifetime.Dispose();
        await _client.DisposeAsync().ConfigureAwait(false);
    }
}

/// <summary>One end of a job, as its card in the details shows it.</summary>
internal sealed record JobEndpoint(string Name, string Kind, string Path, string Busy, string? AccentHex)
{
    public bool HasKind => Kind.Length > 0;
}

/// <summary>One file of a job, running or failed, as a line in its details.</summary>
internal sealed record JobFileLine(
    Guid Id,
    string Name,
    string Path,
    string Progress,
    double Percent,
    bool HasBar,
    string Status,
    string Size);

/// <summary>One folder of a job, as a line in its details, with its own bar in parts.</summary>
internal sealed record JobFolderLine(
    string Name,
    bool IsLooseFiles,
    string Files,
    string Bytes,
    string Percent,
    JobShares Shares,
    string Failed)
{
    public bool HasFailures => Failed.Length > 0;
}
