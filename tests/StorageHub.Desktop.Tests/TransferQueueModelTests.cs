using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using StorageHub.Contracts.Ipc;
using StorageHub.Desktop.Localization;
using StorageHub.Desktop.Shell;
using StorageHub.Desktop.Views;
using Xunit;

namespace StorageHub.Desktop.Tests;

/// <summary>
/// The transfer queue against a stand-in agent.
/// </summary>
/// <remarks>
/// A fake client rather than a real one, because what is worth pinning here is the queue's own
/// behaviour: which states it asks for, what it does with the counts, and what happens when the
/// agent is not there. NamedPipeTransferQueueAgentClient has its own suite for the wire.
/// </remarks>
public class TransferQueueModelTests
{
    [AvaloniaFact]
    public async Task TheSelectedTabDecidesWhichStatesAreAskedFor()
    {
        var agent = new FakeQueueAgent();
        await using var queue = new TransferQueueModel(() => agent);

        await queue.RefreshAsync();
        Assert.Equal(TransferQueueTabs.StatesFor(TransferQueueTabs.ActiveKey), agent.LastStates);

        queue.SelectedTab = IndexOf(queue, TransferQueueTabs.FailedKey);
        await queue.RefreshAsync();

        Assert.Equal([TransferQueueState.Failed], agent.LastStates);
    }

    /// <summary>
    /// The row of a drag out the agent has taken goes as soon as the queue holds more transfers than
    /// it did, because those are the transfers it handed over to. It said "Queued" for as long as it
    /// took to expire, over a file that had already arrived. A drop that failed keeps its row, which
    /// holds the reason. Two drops first seen together need a transfer each, and one first seen
    /// before Clear history still goes when its transfer comes after it.
    /// </summary>
    [AvaloniaFact]
    public async Task ADropTheAgentHasTakenGoesOnceItsTransfersAreInTheQueue()
    {
        var drops = new PendingDropRegistry();
        drops.Begin("taken", "start.sh", 1);
        drops.MarkQueued("taken", @"C:\Desktop");
        drops.Begin("also", "notes.txt", 1);
        drops.MarkQueued("also", @"C:\Desktop");
        drops.Begin("failed", "photos", 1);
        drops.MarkFailed("failed", "Could not list the folder.");
        var agent = new FakeQueueAgent { Counts = new() { [TransferQueueState.Completed] = 3 } };
        await using var queue = new TransferQueueModel(() => agent) { PendingDrops = drops };

        // First seen: nothing new has appeared in the queue yet.
        await queue.RefreshAsync();
        Assert.Equal(3, drops.Snapshot().Count);

        // One of the agent's transfers arrives, and finishes, as one does for a small file. It
        // belongs to one drop, not to both.
        agent.Counts[TransferQueueState.Completed] = 4;
        await queue.RefreshAsync();
        Assert.Equal(2, drops.Snapshot().Count);

        // History is cleared, and then the other drop's transfer arrives.
        agent.Counts[TransferQueueState.Completed] = 0;
        await queue.RefreshAsync();
        Assert.Equal(2, drops.Snapshot().Count);
        agent.Counts[TransferQueueState.Completed] = 1;
        await queue.RefreshAsync();

        var left = Assert.Single(drops.Snapshot());
        Assert.Equal("failed", left.Token);
    }

    /// <summary>
    /// A paste of folders is one job: one row for all of its files, which takes over from the row
    /// for the reading once the first files are queued and goes on saying it is reading. Cancel on
    /// it cancels the whole job in the agent and stops the reading. Its details read the agent
    /// themselves: the files done of all of them, what is running, and the reading.
    /// </summary>
    [AvaloniaFact]
    public async Task AJobIsOneRowThatTakesOverItsReadingAndOpensToItsDetails()
    {
        var job = Guid.NewGuid();
        var drops = new PendingDropRegistry();
        drops.Begin(job.ToString("N"), "maps", 2);
        drops.MarkGathering(job.ToString("N"), "/backup", 394, 4);
        var stopped = new List<string>();
        drops.CancelRequested += (_, token) => stopped.Add(token);

        var agent = new FakeQueueAgent();
        var alone = Summary(TransferQueueState.Transferring);
        agent.Transfers.Add(alone);
        for (var index = 0; index < 3; index++)
        {
            agent.Transfers.Add(Summary(TransferQueueState.Transferring) with { GroupId = job });
        }

        agent.Groups =
        [
            new TransferGroupSummary(
                new TransferQueueGroup(job, "maps, sounds", "gameservers/fastdl", "/backup"),
                TransferQueueOperation.Copy,
                Guid.NewGuid(),
                Guid.NewGuid(),
                new() { [TransferQueueState.Completed] = 2, [TransferQueueState.Transferring] = 3, [TransferQueueState.Pending] = 5 },
                ExpectedBytes: 10_000,
                CompletedBytes: 2_500,
                DateTimeOffset.UtcNow,
                BytesPerSecond: 1_000),
        ];
        await using var queue = new TransferQueueModel(() => agent) { PendingDrops = drops };
        await queue.RefreshAsync();

        // The job, which is also the reading, and the transfer on its own; not the job's files.
        Assert.Equal(2, queue.Rows.Count);
        var row = queue.Rows[0];
        Assert.True(row.IsGroup);
        Assert.Equal(job, row.Id);
        Assert.Equal(Ui.Format(Ui.Transfer.JobCopyingFormat, "maps, sounds"), row.Operation);
        Assert.Equal(Ui.Format(Ui.Transfer.JobConnectionsFormat, "3"), row.Connections);
        Assert.StartsWith(Ui.Format(Ui.Transfer.JobScanningFormat, "394", "4"), row.Status, StringComparison.Ordinal);
        Assert.Equal(alone.TransferId, queue.Rows[1].Id);

        var details = new TransferJobModel(queue, row);
        await details.RefreshAsync();
        Assert.Equal(Ui.Transfer.JobStateScanning, details.StateText);
        Assert.Equal(Ui.Format(Ui.Transfer.JobOfFormat, "2", "10") + "+", details.Files);
        Assert.Equal(3, details.Running.Count);
        Assert.Equal(new JobShares(2, 3, 0, 0, 10), details.Shares);
        await details.DisposeAsync();

        queue.Selected = row;
        queue.CancelCommand.Execute(null);
        await queue.RefreshAsync();

        Assert.Equal([(job, TransferGroupAction.Cancel)], agent.GroupMutations);
        Assert.Equal([job.ToString("N")], stopped);
        Assert.Empty(agent.Cancelled);
    }

    /// <summary>
    /// The polls stand aside while an action sends its requests. They share the action's client,
    /// which takes one request at a time, and a poll that timed out behind a long run of them
    /// disposed that client and stopped the action part-way.
    /// </summary>
    [AvaloniaFact]
    public async Task ThePollWaitsWhileAQueueWideActionIsSending()
    {
        var agent = new FakeQueueAgent();
        var running = Summary(TransferQueueState.Transferring);
        agent.Transfers.Add(running);
        agent.Counts = new() { [TransferQueueState.Transferring] = 1 };
        await using var queue = new TransferQueueModel(() => agent);
        await queue.RefreshAsync();

        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        agent.HoldPauses = hold.Task;
        var pausing = queue.PauseAllAsync();
        var listed = agent.ListCalls;
        await queue.RefreshAsync(background: true);
        await queue.RefreshAsync();
        Assert.Equal(listed, agent.ListCalls);

        hold.SetResult();
        await pausing;
        Assert.Equal([running.TransferId], agent.Paused);
        Assert.Equal(Ui.Format(Ui.Transfer.PausedTransfersFormat, 1), queue.Message);
        Assert.True(agent.ListCalls > listed);
    }

    /// <summary>
    /// More than a page is read a page at a time, within the contract's limit, up to four pages;
    /// Next shows the rows after those, as 1.x's did, and Refresh comes back to the newest.
    /// </summary>
    [AvaloniaFact]
    public async Task MoreThanOnePageIsReadAPageAtATime()
    {
        var agent = new FakeQueueAgent();
        for (var index = 0; index < 250; index++) agent.Transfers.Add(Summary(TransferQueueState.Transferring));
        await using var queue = new TransferQueueModel(() => agent);

        await queue.RefreshAsync();

        Assert.Equal(200, queue.Rows.Count);
        Assert.False(queue.HasMessage);
        Assert.True(queue.NextPageCommand.CanExecute(null));

        queue.NextPageCommand.Execute(null);
        await queue.RefreshAsync();

        Assert.Equal(50, queue.Rows.Count);
        Assert.Equal(agent.Transfers[200].TransferId, queue.Rows[0].Id);
        Assert.False(queue.NextPageCommand.CanExecute(null));

        queue.RefreshCommand.Execute(null);
        await queue.RefreshAsync();

        Assert.Equal(agent.Transfers[0].TransferId, queue.Rows[0].Id);
        Assert.Equal(200, queue.Rows.Count);
    }

    /// <summary>
    /// Several rows chosen in the table stay chosen through the polls, where the table was
    /// scrolled to, and on their tab while another is looked at; they are acted on together, a
    /// right-click opens the menu on the row it lands on, and clearing all history asks first.
    /// </summary>
    /// <remarks>
    /// The rows were rebuilt on every poll, which took the selection with them every 0.5 to 2
    /// seconds. The agent lists the most recently changed first, so a running transfer moves up as
    /// it goes, and a table lets go of a row that moves, then scrolled back to the row when it was
    /// chosen again: the second poll here moves one. The first right-click opened no menu.
    /// </remarks>
    [AvaloniaFact]
    public async Task SeveralRowsStayChosenThroughThePollsAndAreActedOnTogether()
    {
        var agent = new FakeQueueAgent();
        var third = Summary(TransferQueueState.Transferring, progress: 300);
        agent.Transfers.AddRange([
            Summary(TransferQueueState.Transferring, progress: 100),
            Summary(TransferQueueState.Transferring, progress: 200),
            third]);
        for (var index = 0; index < 40; index++) agent.Transfers.Add(Summary(TransferQueueState.Transferring));
        var dialogs = new KeyStoreTests.RecordingDialogs { Choice = DialogChoice.Ok };
        var stopped = false;
        await using var queue = new TransferQueueModel(() => agent, dialogs: dialogs)
        {
            StopClearAllConfirmation = () => stopped = true
        };
        var window = new Window
        {
            Width = 1000,
            Height = 320,
            Content = new TransferQueueView { DataContext = queue }
        };
        window.Show();
        await queue.RefreshAsync();
        var table = window.GetVisualDescendants().OfType<TableView>().First(each => each.IsVisible);
        var scroller = table.GetVisualDescendants().OfType<ScrollViewer>().First();
        var moving = queue.Rows[2];

        // How many are shown, as 1.x said after every read.
        Assert.Equal(Ui.Format(Ui.Transfer.TransferCountFormat, 43), queue.Message);

        table.Selection.Select(1);
        table.Selection.Select(2);

        // Straight away, not on the next poll.
        Assert.Equal(2, queue.SelectedRows.Count);
        Assert.True(queue.CancelCommand.CanExecute(null));
        Assert.True(queue.CancelAndClearCommand.CanExecute(null));
        Assert.False(queue.ClearSelectedCommand.CanExecute(null));

        scroller.Offset = new Vector(0, 400);
        Settle(window);
        agent.Transfers.Remove(third);
        agent.Transfers.Insert(0, third with { ProgressBytes = 900, Revision = 2 });
        await queue.RefreshAsync();
        Settle(window);

        Assert.Same(moving, queue.Rows[0]);
        Assert.Equal("90%", moving.Progress);
        Assert.Equal(2, table.Selection.SelectedItems.Count);
        Assert.Contains(moving, table.Selection.SelectedItems.Cast<TransferRow>());
        Assert.Equal(400, scroller.Offset.Y);

        queue.SelectedTab = IndexOf(queue, TransferQueueTabs.FailedKey);
        await queue.RefreshAsync();
        queue.SelectedTab = IndexOf(queue, TransferQueueTabs.ActiveKey);
        await queue.RefreshAsync();

        // New rows by then, since the tab between had none; the same transfers.
        Assert.Equal(2, table.Selection.SelectedItems.Count);
        Assert.Contains(moving.Id, queue.SelectedRows.Select(static row => row.Id));

        queue.CancelCommand.Execute(null);
        await queue.RefreshAsync();

        Assert.Equal(
            queue.SelectedRows.Select(static row => (row.Id, row.Revision)).Order(),
            agent.Cancelled.Order());

        // A real right-click, on a row outside the selection: it becomes the selection, and the
        // menu opens the first time.
        scroller.Offset = default;
        Settle(window);
        var clicked = queue.Rows[1];
        var cell = window.GetVisualDescendants().OfType<TextBlock>()
            .First(each => ReferenceEquals(each.DataContext, clicked) && each.IsEffectivelyVisible);
        var point = cell.TranslatePoint(new Point(4, 4), window)!.Value;
        window.MouseDown(point, MouseButton.Right);
        window.MouseUp(point, MouseButton.Right);
        Settle(window);

        Assert.Same(clicked, Assert.Single(queue.SelectedRows));
        Assert.True(table.ContextMenu!.IsOpen);
        table.ContextMenu.Close();

        queue.ClearAllHistoryCommand.Execute(null);
        dialogs.LastRequest!.CheckBoxAnswered!(true);

        Assert.Equal(Ui.Transfer.ClearAllTitle, dialogs.LastRequest.Title);
        Assert.Equal(Ui.Transfer.ClearHistory, dialogs.LastRequest.Accept);
        Assert.True(Assert.Single(agent.Cleared).ClearAll);
        Assert.True(stopped);
    }

    [AvaloniaFact]
    public async Task EveryTabShowsTheCountTheAgentReportedForIt()
    {
        var agent = new FakeQueueAgent
        {
            Counts = new Dictionary<TransferQueueState, int>
            {
                [TransferQueueState.Transferring] = 2,
                [TransferQueueState.Verifying] = 1,
                [TransferQueueState.Pending] = 4,
                [TransferQueueState.Failed] = 3
            }
        };
        await using var queue = new TransferQueueModel(() => agent);

        await queue.RefreshAsync();

        // Active is the sum of six states, not one of them.
        Assert.Equal(3, Tab(queue, TransferQueueTabs.ActiveKey).Count);
        Assert.Equal(4, Tab(queue, TransferQueueTabs.QueuedKey).Count);
        Assert.Equal(3, Tab(queue, TransferQueueTabs.FailedKey).Count);
        Assert.Equal(0, Tab(queue, TransferQueueTabs.PausedKey).Count);
        Assert.Contains("(3)", Tab(queue, TransferQueueTabs.ActiveKey).Title, StringComparison.Ordinal);
        Assert.Equal(3, queue.ActiveCount);
    }

    /// <summary>
    /// The status bar's speed is the agent's total for everything running, whichever tab is open,
    /// and drops to nothing when the agent stops reporting one.
    /// </summary>
    [AvaloniaFact]
    public async Task TheTotalSpeedIsTheAgentsWhicheverTabIsOpen()
    {
        var agent = new FakeQueueAgent { TotalBytesPerSecond = 5_000 };
        await using var queue = new TransferQueueModel(() => agent);
        var raised = new List<string?>();
        queue.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        queue.SelectedTab = IndexOf(queue, TransferQueueTabs.FailedKey);
        await queue.RefreshAsync();
        Assert.Equal(5_000, queue.BytesPerSecond);
        Assert.Contains(nameof(TransferQueueModel.BytesPerSecond), raised);

        agent.TotalBytesPerSecond = null;
        await queue.RefreshAsync();
        Assert.Equal(0, queue.BytesPerSecond);
    }

    /// <summary>
    /// A row names the connection on either side of the path, says the state with what went
    /// wrong, and draws a full bar for a transfer that finished without its size being known, as
    /// 1.x's rows did.
    /// </summary>
    /// <remarks>
    /// A connection the list does not have, such as one deleted since, keeps 1.x's short id.
    /// </remarks>
    [AvaloniaFact]
    public async Task ARowCarriesWhatTheColumnsShow()
    {
        var studio = Guid.NewGuid();
        var gone = Guid.Parse("3fa2b1c4-0000-4000-8000-000000000000");
        var agent = new FakeQueueAgent();
        agent.Transfers.Add(Summary(state: TransferQueueState.Transferring, expected: 1000, progress: 250) with
        {
            SourceConnectionId = studio,
            DestinationConnectionId = gone,
        });
        agent.Transfers.Add(Summary(TransferQueueState.Failed) with { ErrorSummary = "The server refused the login." });
        agent.Transfers.Add(Summary(TransferQueueState.Completed, expected: null, progress: 2048));
        agent.Transfers.Add(Summary(TransferQueueState.Completed, expected: null, progress: 0));
        await using var queue = new TransferQueueModel(() => agent)
        {
            ConnectionName = id => id == studio ? "Studio SFTP" : null,
        };

        await queue.RefreshAsync();

        var row = Assert.Single(queue.Rows);
        Assert.Equal("25%", row.Progress);
        Assert.Equal("Studio SFTP · /from/file.bin", row.Source);
        Assert.Equal("3fa2b1c4 · /to/file.bin", row.Destination);
        Assert.Equal("Transferring", row.Status);
        Assert.True(row.CanCancel);

        queue.SelectedTab = IndexOf(queue, TransferQueueTabs.FailedKey);
        await queue.RefreshAsync();
        Assert.Equal("Failed: The server refused the login.", Assert.Single(queue.Rows).Status);

        // Moving nothing still says so, rather than leaving a full bar with no text on it.
        queue.SelectedTab = IndexOf(queue, TransferQueueTabs.CompletedKey);
        await queue.RefreshAsync();
        Assert.Equal(2, queue.Rows.Count);
        Assert.All(queue.Rows, finished =>
        {
            Assert.Equal(1, finished.ProgressFraction);
            Assert.True(finished.IsComplete);
        });
        Assert.Equal(["0 B", "2 KiB"], queue.Rows.Select(static finished => finished.Progress).Order());
    }

    /// <summary>
    /// A provider that cannot say how big a file is gets bytes moved, not "0%".
    /// </summary>
    /// <remarks>
    /// ExpectedBytes is null for those, and the old shell showed 0% for the whole transfer -- its
    /// one persistent complaint about this column.
    /// </remarks>
    [AvaloniaFact]
    public async Task AnUnknownSizeShowsBytesMovedRatherThanZeroPercent()
    {
        var agent = new FakeQueueAgent();
        agent.Transfers.Add(Summary(TransferQueueState.Transferring, expected: null, progress: 2048));
        await using var queue = new TransferQueueModel(() => agent);

        await queue.RefreshAsync();

        var row = Assert.Single(queue.Rows);
        Assert.DoesNotContain("%", row.Progress, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(row.Progress));
    }

    /// <summary>
    /// Cancel sends the revision the row was read at.
    /// </summary>
    /// <remarks>
    /// The queue is revision-checked, so a cancel built from a row the agent has since moved on
    /// from is refused rather than applied to whatever the transfer is doing now.
    /// </remarks>
    [AvaloniaFact]
    public async Task CancellingSendsTheRevisionTheRowWasReadAt()
    {
        var agent = new FakeQueueAgent();
        agent.Transfers.Add(Summary(TransferQueueState.Transferring, revision: 77));
        await using var queue = new TransferQueueModel(() => agent);
        await queue.RefreshAsync();

        queue.Selected = queue.Rows[0];
        queue.CancelCommand.Execute(null);
        await queue.RefreshAsync();

        Assert.Equal(77, agent.CancelledRevision);
    }

    /// <summary>
    /// Reconciling offers the contract's five actions, moves to Restart when a conflict is chosen
    /// but leaves a Review chosen on purpose through the polls, sends the action the drop-down is
    /// on, and says what came of it: a transfer the agent would not change is counted in 1.x's
    /// words, and a request it refused outright is said too.
    /// </summary>
    /// <remarks>
    /// Mark failed and Cancel were left out, the drop-down stayed on Review, whose only effect on
    /// an interrupted transfer is to leave it a conflict, and a refused request went unheard. The
    /// poll here moves the chosen row to the top, which the table lets go of and has chosen again;
    /// that looked like a conflict newly chosen, and put the drop-down back on Restart.
    /// </remarks>
    [AvaloniaFact]
    public async Task ReconcilingSendsTheChosenActionAndSaysWhatCameOfIt()
    {
        var agent = new FakeQueueAgent();
        var chosen = Summary(TransferQueueState.NeedsReconciliation, needsReconciliation: true);
        agent.Transfers.AddRange([Summary(TransferQueueState.NeedsReconciliation, needsReconciliation: true), chosen]);
        await using var queue = new TransferQueueModel(() => agent);
        var window = new Window
        {
            Width = 1000,
            Height = 320,
            Content = new TransferQueueView { DataContext = queue }
        };
        window.Show();
        queue.SelectedTab = IndexOf(queue, TransferQueueTabs.ConflictsKey);
        await queue.RefreshAsync();
        Settle(window);
        var table = window.GetVisualDescendants().OfType<TableView>().First(each => each.IsVisible);

        Assert.Equal(
            [
                Ui.Transfer.ReconcileReview,
                Ui.Transfer.ReconcileRestart,
                Ui.Transfer.ReconcileMarkCompleted,
                Ui.Transfer.ReconcileMarkFailed,
                Ui.Transfer.ReconcileCancel
            ],
            queue.ReconcileActions);
        Assert.False(queue.CanReconcile);

        table.Selection.Select(1);

        Assert.True(queue.CanReconcile);
        Assert.Equal(Ui.Transfer.ReconcileRestart, queue.ReconcileActions[queue.SelectedReconcileAction]);

        queue.SelectedReconcileAction = queue.ReconcileActions.ToList().IndexOf(Ui.Transfer.ReconcileReview);
        agent.Transfers.Remove(chosen);
        agent.Transfers.Insert(0, chosen with { Revision = 2 });
        await queue.RefreshAsync();
        Settle(window);

        Assert.Equal(chosen.TransferId, Assert.Single(queue.SelectedRows).Id);
        Assert.Equal(Ui.Transfer.ReconcileReview, queue.ReconcileActions[queue.SelectedReconcileAction]);

        agent.ReconcileOutcome = TransferQueueMutationOutcome.RevisionConflict;
        queue.SelectedReconcileAction = queue.ReconcileActions.ToList().IndexOf(Ui.Transfer.ReconcileMarkFailed);
        queue.ApplyReconcileCommand.Execute(null);
        await queue.RefreshAsync();

        Assert.Equal(TransferReconciliationAction.MarkFailed, agent.ReconciledAs);
        Assert.Equal(Ui.Format(Ui.Transfer.UpdatedWithConflictsFormat, 0, 1), queue.Message);

        agent.ReconcileRefusal = new InvalidDataException(Ui.Validation.TheLocalAgentRejectedTheTransferRequest);
        queue.ApplyReconcileCommand.Execute(null);
        await queue.RefreshAsync();

        Assert.Equal(Ui.Shell.AgentRequestFailed, queue.Message);
    }

    [AvaloniaFact]
    public async Task AnAgentThatIsNotThereLeavesAMessageRatherThanThrowing()
    {
        var agent = new FakeQueueAgent { Throw = true };
        await using var queue = new TransferQueueModel(() => agent);

        await queue.RefreshAsync();

        Assert.Empty(queue.Rows);
        Assert.True(queue.HasMessage);
        Assert.False(string.IsNullOrWhiteSpace(queue.Message));
    }

    /// <summary>The next poll reconnects rather than reusing a client that broke.</summary>
    [AvaloniaFact]
    public async Task ABrokenClientIsReplacedOnTheNextPoll()
    {
        var connects = 0;
        var agent = new FakeQueueAgent { Throw = true };
        await using var queue = new TransferQueueModel(() => { connects++; return agent; });

        await queue.RefreshAsync();
        await queue.RefreshAsync();

        Assert.Equal(2, connects);
    }

    [AvaloniaFact]
    public async Task AnEmptyTabSaysSoRatherThanShowingNothing()
    {
        await using var queue = new TransferQueueModel(() => new FakeQueueAgent());

        await queue.RefreshAsync();

        Assert.Empty(queue.Rows);
        Assert.True(queue.HasMessage);
    }

    private static TransferQueueTab Tab(TransferQueueModel queue, string key) =>
        queue.Tabs.Single(tab => tab.Key == key);

    private static int IndexOf(TransferQueueModel queue, string key)
    {
        for (var index = 0; index < queue.Tabs.Count; index++)
        {
            if (queue.Tabs[index].Key == key) return index;
        }

        throw new ArgumentOutOfRangeException(nameof(key), key, "No such tab.");
    }

    /// <summary>
    /// The Transfer menu acts on the whole queue, whichever tab shows: Pause all pauses what runs
    /// and waits, Resume all retries what is paused, and Start queue retries everything stopped
    /// that can be. Each is lit only while there is something for it, by the agent's counts.
    /// </summary>
    [AvaloniaFact]
    public async Task TheTransferMenuPausesResumesAndStartsTheWholeQueue()
    {
        var agent = new FakeQueueAgent();
        var running = Summary(TransferQueueState.Transferring);
        var waiting = Summary(TransferQueueState.Pending);
        var paused = Summary(TransferQueueState.Paused, canRetry: true);
        var failed = Summary(TransferQueueState.Failed, canRetry: true);
        var done = Summary(TransferQueueState.Completed);
        agent.Transfers.AddRange([running, waiting, paused, failed, done]);
        await using var queue = new TransferQueueModel(() => agent);
        var shell = new ShellPreviewModel(new ShellCommandRouter()) { Queue = queue };
        shell.RouteTransferCommands();

        // Nothing read yet, so nothing to act on.
        Assert.False(shell.Router.CanRun(UiCommandIds.TransferPauseAll));
        Assert.False(shell.Router.CanRun(UiCommandIds.TransferCancelSelected));

        agent.Counts = new Dictionary<TransferQueueState, int>
        {
            [TransferQueueState.Transferring] = 1,
            [TransferQueueState.Pending] = 1,
            [TransferQueueState.Paused] = 1,
            [TransferQueueState.Failed] = 1,
            [TransferQueueState.Completed] = 1,
        };
        await queue.RefreshAsync();
        Assert.True(shell.Router.CanRun(UiCommandIds.TransferPauseAll));
        Assert.True(shell.Router.CanRun(UiCommandIds.TransferResumeAll));
        Assert.True(shell.Router.CanRun(UiCommandIds.TransferStartQueue));

        shell.Router.For(UiCommandIds.TransferPauseAll).Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new[] { running.TransferId, waiting.TransferId }.Order(), agent.Paused.Order());
        Assert.Equal(Ui.Format(Ui.Transfer.PausedTransfersFormat, 2), queue.Message);

        await queue.ResumeAllAsync();
        Assert.Equal([paused.TransferId], agent.Retried);

        agent.Retried.Clear();
        await queue.StartQueueAsync();
        Assert.Equal(new[] { paused.TransferId, failed.TransferId }.Order(), agent.Retried.Order());

        // And when there is nothing, it says so rather than nothing.
        agent.Transfers.Clear();
        agent.Counts = new Dictionary<TransferQueueState, int>();
        await queue.RefreshAsync();
        Assert.False(shell.Router.CanRun(UiCommandIds.TransferResumeAll));
        await queue.ResumeAllAsync();
        Assert.Equal(Ui.Transfer.NothingToResume, queue.Message);
    }

    /// <summary>Cancel selected is the queue's own Cancel, on the rows chosen in it.</summary>
    [AvaloniaFact]
    public async Task CancelSelectedCancelsTheChosenRows()
    {
        var agent = new FakeQueueAgent();
        var chosen = Summary(TransferQueueState.Transferring, revision: 7);
        agent.Transfers.AddRange([chosen, Summary(TransferQueueState.Transferring)]);
        await using var queue = new TransferQueueModel(() => agent);
        var shell = new ShellPreviewModel(new ShellCommandRouter()) { Queue = queue };
        shell.RouteTransferCommands();
        await queue.RefreshAsync();
        Assert.False(shell.Router.CanRun(UiCommandIds.TransferCancelSelected));

        queue.SelectedRows.Add(queue.Rows.Single(row => row.Id == chosen.TransferId));
        Assert.True(shell.Router.CanRun(UiCommandIds.TransferCancelSelected));
        shell.Router.For(UiCommandIds.TransferCancelSelected).Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal([(chosen.TransferId, 7L)], agent.Cancelled);
    }

    [AvaloniaTheory]
    [InlineData(TransferQueueTabs.ActiveKey, TransferQueueState.Transferring)]
    [InlineData(TransferQueueTabs.QueuedKey, TransferQueueState.Pending)]
    [InlineData(TransferQueueTabs.PausedKey, TransferQueueState.Paused)]
    [InlineData(TransferQueueTabs.FailedKey, TransferQueueState.Failed)]
    [InlineData(TransferQueueTabs.CompletedKey, TransferQueueState.Completed)]
    [InlineData(TransferQueueTabs.ConflictsKey, TransferQueueState.NeedsReconciliation)]
    public async Task DraggingAcrossRowsSelectsARangeAndCanShrinkIt(string tab, TransferQueueState state)
    {
        var agent = new FakeQueueAgent();
        for (var index = 0; index < 6; index++) agent.Transfers.Add(Summary(state));
        await using var queue = new TransferQueueModel(() => agent);
        var window = new Window { Width = 1000, Height = 400, Content = new TransferQueueView { DataContext = queue } };
        window.Show();
        try
        {
            queue.SelectedTab = IndexOf(queue, tab);
            await queue.RefreshAsync();
            Settle(window);
            var table = window.GetVisualDescendants().OfType<TableView>().First(each => each.IsEffectivelyVisible);
            Point At(int index) => table.GetVisualDescendants().OfType<TableViewRow>()
                .Single(row => ReferenceEquals(row.DataContext, queue.Rows[index]))
                .TranslatePoint(new Point(30, 10), window)!.Value;

            window.MouseDown(At(1), MouseButton.Left);
            window.MouseMove(At(4), RawInputModifiers.LeftMouseButton);
            Assert.Equal(queue.Rows.Skip(1).Take(4).ToHashSet(), queue.SelectedRows.ToHashSet());
            window.MouseMove(At(2), RawInputModifiers.LeftMouseButton);
            Assert.Equal(queue.Rows.Skip(1).Take(2).ToHashSet(), queue.SelectedRows.ToHashSet());
            window.MouseUp(At(2), MouseButton.Left);

            // A new drag replaces the old range; dragging upward works too.
            window.MouseDown(At(5), MouseButton.Left);
            window.MouseMove(At(3), RawInputModifiers.LeftMouseButton);
            window.MouseUp(At(3), MouseButton.Left);
            Assert.Equal(queue.Rows.Skip(3).Take(3).ToHashSet(), queue.SelectedRows.ToHashSet());

            // Ctrl preserves rows outside the new range.
            window.MouseDown(At(0), MouseButton.Left, RawInputModifiers.Control);
            window.MouseMove(At(1), RawInputModifiers.LeftMouseButton | RawInputModifiers.Control);
            window.MouseUp(At(1), MouseButton.Left, RawInputModifiers.Control);
            Assert.Equal(new[] { queue.Rows[0], queue.Rows[1], queue.Rows[3], queue.Rows[4], queue.Rows[5] }.ToHashSet(),
                queue.SelectedRows.ToHashSet());

            // Starting below the rows can sweep upward into them as well.
            var blank = At(5) + new Vector(0, 40);
            window.MouseDown(blank, MouseButton.Left);
            window.MouseMove(At(4), RawInputModifiers.LeftMouseButton);
            window.MouseUp(At(4), MouseButton.Left);
            Assert.Equal(queue.Rows.Skip(4).ToHashSet(), queue.SelectedRows.ToHashSet());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task DraggingPastTheQueueEdgeScrollsUntilTheMouseIsReleased()
    {
        var agent = new FakeQueueAgent();
        for (var index = 0; index < 80; index++) agent.Transfers.Add(Summary(TransferQueueState.Transferring));
        await using var queue = new TransferQueueModel(() => agent);
        var window = new Window { Width = 1000, Height = 320, Content = new TransferQueueView { DataContext = queue } };
        window.Show();
        try
        {
            await queue.RefreshAsync();
            Settle(window);
            var table = window.GetVisualDescendants().OfType<TableView>().First(each => each.IsEffectivelyVisible);
            var scroller = table.GetVisualDescendants().OfType<ScrollViewer>().First();
            var first = table.GetVisualDescendants().OfType<TableViewRow>()
                .Single(row => ReferenceEquals(row.DataContext, queue.Rows[0]));
            var start = first.TranslatePoint(new Point(30, 10), window)!.Value;
            var below = scroller.TranslatePoint(new Point(30, scroller.Bounds.Height + 8), window)!.Value;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(below, RawInputModifiers.LeftMouseButton);
            await Task.Delay(200);
            Settle(window);
            Assert.True(scroller.Offset.Y > 0);
            Assert.True(queue.SelectedRows.Count > 2);
            window.MouseUp(below, MouseButton.Left);
            var offset = scroller.Offset;
            await Task.Delay(120);
            Settle(window);
            Assert.Equal(offset, scroller.Offset);

            // Header dragging after scrolling must still leave the row selection alone.
            var chosen = queue.SelectedRows.ToHashSet();
            var header = table.GetVisualDescendants().OfType<TextBlock>()
                .First(text => text.Text == TransferQueueModel.ColumnSource);
            var heading = header.TranslatePoint(new Point(4, 4), window)!.Value;
            window.MouseDown(heading, MouseButton.Left);
            window.MouseMove(heading + new Vector(40, 0), RawInputModifiers.LeftMouseButton);
            window.MouseUp(heading + new Vector(40, 0), MouseButton.Left);
            Assert.Equal(chosen, queue.SelectedRows.ToHashSet());
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Runs what input and a poll queued, and lays the window out again.</summary>
    private static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static TransferQueueSummary Summary(
        TransferQueueState state,
        long? expected = 1000,
        long progress = 0,
        long revision = 1,
        bool needsReconciliation = false,
        bool canRetry = false) =>
        new(
            Guid.NewGuid(),
            TransferQueueOperation.Copy,
            Guid.NewGuid(),
            "/from/file.bin",
            Guid.NewGuid(),
            "/to/file.bin",
            state,
            revision,
            Attempt: 1,
            Priority: 0,
            expected,
            progress,
            DateTimeOffset.UtcNow,
            RetryAvailableUtc: null,
            ErrorCode: null,
            ErrorSummary: null,
            CanCancel: true,
            CanRetry: canRetry,
            needsReconciliation);

    /// <summary>A queue client that answers from memory and records what it was asked.</summary>
    private sealed class FakeQueueAgent : ITransferQueueAgentClient
    {
        internal List<TransferQueueSummary> Transfers { get; } = [];

        internal Dictionary<TransferQueueState, int>? Counts { get; set; }

        internal long? TotalBytesPerSecond { get; set; }

        internal IReadOnlyList<TransferQueueState> LastStates { get; private set; } = [];

        internal bool Throw { get; set; }

        internal long? CancelledRevision { get; private set; }

        internal List<(Guid Id, long Revision)> Cancelled { get; } = [];

        internal List<TransferHistoryClearRequest> Cleared { get; } = [];

        internal List<Guid> Paused { get; } = [];

        internal List<Guid> Retried { get; } = [];

        /// <summary>Every list request, the queue's polls and its actions' reads alike.</summary>
        internal int ListCalls { get; private set; }

        /// <summary>When set, a pause is answered only once this completes, as a slow agent answers.</summary>
        internal Task? HoldPauses { get; set; }

        public async Task<TransferMutationResponse> PauseAsync(
            TransferPauseRequest request,
            CancellationToken cancellationToken = default)
        {
            if (HoldPauses is { } hold) await hold;
            Paused.Add(request.TransferId);
            return new TransferMutationResponse(
                TransferQueueIpcContract.CurrentVersion,
                request.TransferId,
                TransferQueueMutationOutcome.Accepted);
        }

        public Task<TransferListResponse> ListAsync(
            TransferListRequest request,
            CancellationToken cancellationToken = default)
        {
            ListCalls++;
            if (Throw) throw new IOException("The agent is not listening.");

            // As the real client does: a request outside the contract is refused before it is sent.
            // The fake used to accept anything, which is how a page size of 100 against a limit of
            // 50 passed every test here while the real queue never listed a thing.
            if (!request.HasValidBounds)
            {
                throw new ArgumentException("The transfer request is outside the negotiated IPC contract bounds.", nameof(request));
            }

            LastStates = request.States;
            var matching = Transfers
                .Where(t => request.States.Contains(t.State))
                .Where(t => Groups is null || request.Scope switch
                {
                    TransferListScope.Ungrouped => t.GroupId is null,
                    TransferListScope.Group => t.GroupId == request.GroupId,
                    _ => true,
                })
                .ToArray();
            var start = request.ContinuationToken is { } token ? int.Parse(token, System.Globalization.CultureInfo.InvariantCulture) : 0;
            var page = matching.Skip(start).Take(request.PageSize).ToArray();
            var next = start + page.Length < matching.Length
                ? (start + page.Length).ToString(System.Globalization.CultureInfo.InvariantCulture)
                : null;
            return Task.FromResult(new TransferListResponse(
                TransferQueueIpcContract.CurrentVersion,
                page,
                ContinuationToken: next,
                Failure: null,
                Counts,
                TotalBytesPerSecond));
        }

        public Task<TransferMutationResponse> CancelAsync(
            TransferCancelRequest request,
            CancellationToken cancellationToken = default)
        {
            CancelledRevision = request.ExpectedRevision;
            Cancelled.Add((request.TransferId, request.ExpectedRevision));
            return Task.FromResult(new TransferMutationResponse(
                TransferQueueIpcContract.CurrentVersion,
                request.TransferId,
                TransferQueueMutationOutcome.Applied));
        }

        public Task<TransferMutationResponse> RetryAsync(
            TransferRetryRequest request,
            CancellationToken cancellationToken = default)
        {
            Retried.Add(request.TransferId);
            return Task.FromResult(new TransferMutationResponse(
                TransferQueueIpcContract.CurrentVersion,
                request.TransferId,
                TransferQueueMutationOutcome.Applied));
        }

        public Task<TransferEnqueueResponse> EnqueueAsync(
            TransferEnqueueRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<TransferStatusResponse> GetStatusAsync(
            TransferStatusRequest request,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        internal TransferReconciliationAction? ReconciledAs { get; private set; }

        /// <summary>What reconciling comes to; anything but applied carries a failure, as the client insists.</summary>
        internal TransferQueueMutationOutcome ReconcileOutcome { get; set; } = TransferQueueMutationOutcome.Applied;

        /// <summary>Thrown by the next reconcile, as the client throws for a request the agent refused.</summary>
        internal Exception? ReconcileRefusal { get; set; }

        public Task<TransferMutationResponse> ReconcileAsync(
            TransferReconcileRequest request,
            CancellationToken cancellationToken = default)
        {
            if (ReconcileRefusal is { } refusal) throw refusal;
            ReconciledAs = request.Action;
            return Task.FromResult(new TransferMutationResponse(
                TransferQueueIpcContract.CurrentVersion,
                request.TransferId,
                ReconcileOutcome,
                Failure: ReconcileOutcome is TransferQueueMutationOutcome.Applied
                    ? null
                    : new StorageIpcFailure(
                        "transfer.revision.conflict",
                        StorageIpcFailureCategory.Conflict,
                        "The transfer changed before the requested action was applied.",
                        IsTransient: true)));
        }

        public Task<TransferHistoryClearResponse> ClearHistoryAsync(
            TransferHistoryClearRequest request,
            CancellationToken cancellationToken = default)
        {
            Cleared.Add(request);
            return Task.FromResult(new TransferHistoryClearResponse(
                TransferQueueIpcContract.CurrentVersion, ClearedCount: 0));
        }

        /// <summary>The jobs the agent knows; null for an agent from before them, which refuses.</summary>
        internal List<TransferGroupSummary>? Groups { get; set; }

        internal List<(Guid Id, TransferGroupAction Action)> GroupMutations { get; } = [];

        public Task<TransferGroupListResponse> ListGroupsAsync(
            TransferGroupListRequest request,
            CancellationToken cancellationToken = default) =>
            Groups is null
                ? throw new NotSupportedException()
                : Task.FromResult(new TransferGroupListResponse(
                    TransferQueueIpcContract.CurrentVersion,
                    [.. Groups.Where(group => group.StateCounts.Keys.Any(request.States.Contains))]));

        public Task<TransferGroupMutationResponse> MutateGroupAsync(
            TransferGroupMutationRequest request,
            CancellationToken cancellationToken = default)
        {
            GroupMutations.Add((request.GroupId, request.Action));
            return Task.FromResult(new TransferGroupMutationResponse(
                TransferQueueIpcContract.CurrentVersion, request.GroupId, Affected: 8));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
