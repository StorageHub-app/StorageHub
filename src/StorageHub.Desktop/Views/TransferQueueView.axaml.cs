using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;

namespace StorageHub.Desktop.Views;

/// <summary>The transfer queue and its activity log, below the workspaces.</summary>
public partial class TransferQueueView : UserControl
{
    public TransferQueueView()
    {
        AvaloniaXamlLoader.Load(this);
        _ = new TransferRowDragSelection(this);
        AddHandler(PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(ContextRequestedEvent, OnContextRequested, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(DoubleTappedEvent, OnDoubleTapped, RoutingStrategies.Bubble);
        DataContextChanged += (_, _) =>
        {
            if (_model is not null) _model.JobDetailsRequested -= OnJobDetailsRequested;
            _model = DataContext as TransferQueueModel;
            if (_model is not null) _model.JobDetailsRequested += OnJobDetailsRequested;
        };
    }

    private TransferQueueModel? _model;

    /// <summary>Opens a job's details over the window the queue is in.</summary>
    private void OnJobDetailsRequested(object? sender, TransferRow row)
    {
        if (sender is not TransferQueueModel model) return;
        var window = TransferJobWindow.For(model, row);
        if (TopLevel.GetTopLevel(this) is Window owner) _ = window.ShowDialog(owner);
        else window.Show();
    }

    /// <summary>Enter on a chosen job opens its details, as a double-click does.</summary>
    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not TransferQueueModel model ||
            e.KeyModifiers != KeyModifiers.None ||
            e.Key != Key.Enter ||
            model.SelectedRows.Count != 1 ||
            model.Selected is not { IsGroup: true } row ||
            e.Source is not Visual source ||
            source.FindAncestorOfType<TableView>(includeSelf: true) is null)
        {
            return;
        }

        model.ShowJobDetails(row);
        e.Handled = true;
    }

    /// <summary>A double-click on a job's row opens its details.</summary>
    private void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is TransferQueueModel model &&
            e.Source is Visual source &&
            source.FindAncestorOfType<TableView>() is not null &&
            (source as StyledElement ?? source.FindAncestorOfType<StyledElement>())?.DataContext is TransferRow { IsGroup: true } row)
        {
            model.ShowJobDetails(row);
            e.Handled = true;
        }
    }

    /// <summary>
    /// A right-click on a row that is not part of the selection makes it the selection, as the
    /// pane's list does, so the menu acts on what was clicked rather than on rows chosen before.
    /// </summary>
    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is TransferQueueModel model &&
            e.GetCurrentPoint(this).Properties.IsRightButtonPressed &&
            e.Source is Visual source &&
            source.FindAncestorOfType<TableView>() is not null &&
            (source as StyledElement ?? source.FindAncestorOfType<StyledElement>())?.DataContext is TransferRow row &&
            !model.SelectedRows.Contains(row))
        {
            model.Selected = row;
        }
    }

    /// <summary>
    /// The table's right-click menu, as 1.x's: clear the selected history, cancel and clear the
    /// selected, and clear all history.
    /// </summary>
    /// <remarks>
    /// Filled when it opens, so each entry is enabled for the rows chosen at that moment, the one
    /// just right-clicked among them. The entries are the model's commands, so the menu can do
    /// nothing the model would not. The menu itself is the table's from the start: one handed to
    /// the table here, while this request is on its way, is not opened by it, so the first
    /// right-click opened nothing. Only on the state tabs: the Logs tab has a table of its own,
    /// and none of this means anything there.
    /// </remarks>
    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (DataContext is not TransferQueueModel model || e.Source is not Visual source) return;
        if (source.FindAncestorOfType<TableView>(includeSelf: true) is not
            { DataContext: TransferQueueTab { IsStateFilter: true }, ContextMenu: { } menu })
        {
            return;
        }

        AutomationProperties.SetName(menu, TransferQueueModel.HistoryCommandsLabel);
        var items = new List<Control>();

        // A job's own entries first: its details, then the whole job's Cancel and Retry.
        if (model.SelectedRows.Any(static row => row.IsGroup))
        {
            items.Add(new MenuItem
            {
                Header = TransferQueueModel.JobShowDetailsLabel,
                Command = model.ShowJobDetailsCommand,
                Icon = new Lucide.Avalonia.LucideIcon { Kind = Lucide.Avalonia.LucideIconKind.Gauge },
                FontWeight = Avalonia.Media.FontWeight.SemiBold,
            });
            items.Add(new MenuItem { Header = TransferQueueModel.JobCancelLabel, Command = model.CancelCommand });
            items.Add(new MenuItem { Header = TransferQueueModel.JobRetryFailedLabel, Command = model.RetryCommand });
            items.Add(new Separator());
        }

        items.AddRange(new List<Control>
        {
            new MenuItem
            {
                Header = TransferQueueModel.ClearSelectedLabel,
                Command = model.ClearSelectedCommand,
            },
            new MenuItem
            {
                Header = TransferQueueModel.CancelAndClearLabel,
                Command = model.CancelAndClearCommand,
            },
            new Separator(),
            new MenuItem
            {
                Header = TransferQueueModel.ClearAllHistoryLabel,
                Command = model.ClearAllHistoryCommand,
            },
        });
        menu.ItemsSource = items;
    }

    /// <summary>
    /// The least the queue can be dragged down to: its toolbar, its tabs, the table's heading and
    /// QueueMinimumRows rows under it.
    /// </summary>
    /// <remarks>
    /// The toolbar's height is a token's, but its labels and the tab strip are text, so both are
    /// measured. The strip is the tab control's own items presenter, which is the row of tabs,
    /// measured at the queue's width: a narrow window wraps it onto a second row.
    /// </remarks>
    internal double MinimumHeight()
    {
        var height = LayoutLimits.ListBand("QueueMinimumRows");
        if (this.FindControl<Border>("PART_Toolbar") is { } toolbar) height += LayoutLimits.Natural(toolbar).Height;
        if (this.FindControl<TabControl>("PART_Tabs")?.GetVisualDescendants()
                .OfType<ItemsPresenter>().FirstOrDefault() is { } strip)
        {
            height += LayoutLimits.Natural(strip, Bounds.Width).Height;
        }

        return height;
    }
}
