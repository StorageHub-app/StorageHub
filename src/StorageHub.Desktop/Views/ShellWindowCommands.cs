using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Lucide.Avalonia;
using StorageHub.Desktop.Localization;

namespace StorageHub.Desktop.Views;

/// <summary>The ticks of the Window menu's entries that turn something on and off.</summary>
internal sealed class ShellWindowChecks
{
    /// <summary>Window > Maximize Pane's, on while the workspace showing has one pane maximized.</summary>
    internal CommandCheck Maximize { get; } = new();
}

/// <summary>
/// The Window menu: the panes of the workspace showing, its arrangement, the workspaces that are
/// open and the ways of closing them.
/// </summary>
/// <remarks>
/// <para>
/// Each command acts through what the workspace or the shell already does -- a pane's own Close,
/// a header dragged onto another, the tab's X -- so the menu is another way to reach them rather
/// than a second implementation. The ones with nothing to act on dim, as the View commands do.
/// </para>
/// <para>
/// Closing a workspace closes its panes and their connections, never a transfer: the queue is the
/// agent's, and goes on whatever the shell closes.
/// </para>
/// </remarks>
internal static class ShellWindowCommands
{
    internal static void Wire(ShellPreviewModel model, ShellWindowChecks checks)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(checks);
        var router = model.Router;

        // The panes of the workspace showing.
        Workspace(UiCommandIds.WindowNewPane,
            static workspace => workspace.Panes.Count < WorkspaceLayoutModel.MaximumPanes,
            static workspace => workspace.SplitActive(WorkspaceDockEdge.Right));
        Workspace(UiCommandIds.WindowClosePane, Several, static workspace => workspace.ClosePane(workspace.Active));
        Workspace(UiCommandIds.WindowCloseOtherPanes, Several,
            static workspace => workspace.CloseOtherPanes(workspace.Active));
        Workspace(UiCommandIds.WindowSwapPanes, Several, static workspace => workspace.SwapWithNext(workspace.Active));
        Workspace(UiCommandIds.WindowEqualPaneSizes, Several, static workspace => workspace.EqualizePaneSizes());
        Workspace(UiCommandIds.WindowMaximizePane, Several, static workspace =>
            workspace.MaximizedPane = workspace.MaximizedPane is null ? workspace.Active : null);
        Workspace(UiCommandIds.WindowPaneLayout, static _ => true, workspace =>
        {
            var presets = WorkspacePreset.All;
            var index = presets.ToList().FindIndex(preset => preset == workspace.Preset);
            workspace.Preset = presets[(index + 1) % presets.Count];
            model.Say(Ui.Format(Ui.Shell.PaneLayoutNowFormat, workspace.Preset.Label));
        });

        // The workspaces, from one tab to the next as Ctrl+Tab does in a browser.
        router.Handle(UiCommandIds.WindowNextWorkspace, () => Step(model, 1));
        router.Handle(UiCommandIds.WindowPreviousWorkspace, () => Step(model, -1));
        router.When(UiCommandIds.WindowNextWorkspace, () => model.Workspaces.Count > 1);
        router.When(UiCommandIds.WindowPreviousWorkspace, () => model.Workspaces.Count > 1);

        router.Handle(UiCommandIds.WindowSaveAllWorkspaces, () => _ = model.SaveAllWorkspacesAsync());
        router.When(UiCommandIds.WindowSaveAllWorkspaces,
            () => model.Workspaces.Any(static tab => tab.Workspace is { IsDirty: true }));
        router.Handle(UiCommandIds.WindowCloseOtherWorkspaces, () => _ = model.CloseWorkspacesAsync(
            [.. OpenWorkspaces(model).Where(tab => !ReferenceEquals(tab, Showing(model)))],
            discard: false,
            Ui.Commands.WindowCloseOtherWorkspaces));
        router.When(UiCommandIds.WindowCloseOtherWorkspaces,
            () => OpenWorkspaces(model).Any(tab => !ReferenceEquals(tab, Showing(model))));
        router.Handle(UiCommandIds.WindowCloseAllWorkspaces, () => _ = model.CloseWorkspacesAsync(
            [.. OpenWorkspaces(model)], discard: false, Ui.Commands.WindowCloseAllWorkspaces));
        router.When(UiCommandIds.WindowCloseAllWorkspaces, () => OpenWorkspaces(model).Any());
        router.Handle(UiCommandIds.WindowCloseAllWithoutSaving, () => _ = model.CloseWorkspacesAsync(
            [.. OpenWorkspaces(model)], discard: true, Ui.Commands.WindowCloseAllWithoutSaving));
        router.When(UiCommandIds.WindowCloseAllWithoutSaving, () => OpenWorkspaces(model).Any());

        FollowTheWorkspaces(model, checks);

        void Workspace(string id, Func<WorkspaceModel, bool> can, Action<WorkspaceModel> run)
        {
            router.Handle(id, () =>
            {
                if (model.ActiveWorkspace() is { } workspace && can(workspace)) run(workspace);
            });
            router.When(id, () => model.ActiveWorkspace() is { } workspace && can(workspace));
        }

        static bool Several(WorkspaceModel workspace) => workspace.Panes.Count > 1;
    }

    /// <summary>The tabs that are workspaces, rather than Welcome or Sync tasks.</summary>
    internal static IEnumerable<WorkspaceTab> OpenWorkspaces(ShellPreviewModel model) =>
        model.Workspaces.Where(static tab => tab.Workspace is not null);

    private static WorkspaceTab? Showing(ShellPreviewModel model) =>
        model.Workspaces.ElementAtOrDefault(model.SelectedWorkspace);

    private static void Step(ShellPreviewModel model, int step)
    {
        var count = model.Workspaces.Count;
        if (count < 2) return;
        model.SelectedWorkspace = (((model.SelectedWorkspace + step) % count) + count) % count;
    }

    /// <summary>
    /// Lists what is open in the Window menu as it opens: the arrangements under Pane Layout, the
    /// panes after it and the tabs after Next and Previous Workspace, each ticked if it is the one
    /// showing.
    /// </summary>
    /// <remarks>
    /// Drawn as the menu opens, as the Workspace menu's lists are, since what is open changes
    /// without the menu being told. The catalog's entries are kept and the lists put between them.
    /// </remarks>
    internal static void ListWhatIsOpen(ShellPreviewModel model, ObservableCollection<CommandEntry> items, ref CommandEntry[]? catalog)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(items);
        catalog ??= [.. items];

        var next = new List<CommandEntry>();
        var workspace = model.ActiveWorkspace();
        foreach (var entry in catalog)
        {
            if (entry.Id == UiCommandIds.WindowPaneLayout && entry.Children is { } layouts)
            {
                ListLayouts(workspace, layouts);
            }

            next.Add(entry);
            if (entry.Id == UiCommandIds.WindowPaneLayout && workspace is { Panes.Count: > 1 })
            {
                next.Add(CommandEntry.Separator("window.panes"));
                next.AddRange(workspace.Panes.Select((pane, index) => Choice(
                    $"window.pane.{index + 1}",
                    Ui.Format(Ui.Shell.PaneEntryFormat, index + 1, Describe(pane)),
                    LucideIconKind.Columns2,
                    pane.IsActive,
                    () => pane.IsActive = true)));
            }

            if (entry.Id == UiCommandIds.WindowPreviousWorkspace)
            {
                next.Add(CommandEntry.Separator("window.workspaces"));
                next.AddRange(model.Workspaces.Select((tab, index) => Choice(
                    $"window.workspace.{index}",
                    tab.Title,
                    tab.Icon,
                    index == model.SelectedWorkspace,
                    () => model.SelectedWorkspace = model.Workspaces.IndexOf(tab))));
            }
        }

        if (!items.SequenceEqual(next))
        {
            items.Clear();
            foreach (var entry in next) items.Add(entry);
        }
    }

    /// <summary>The six arrangements under Pane Layout, the workspace's own ticked.</summary>
    private static void ListLayouts(WorkspaceModel? workspace, ObservableCollection<CommandEntry> layouts)
    {
        layouts.Clear();
        foreach (var preset in WorkspacePreset.All)
        {
            layouts.Add(Choice(
                $"window.layout.{preset.PaneCount}-{preset.Layout}",
                preset.Label,
                preset.PaneCount switch
                {
                    1 => LucideIconKind.Square,
                    2 when preset.Layout == WorkspaceLayout.TopAndBottom => LucideIconKind.Rows2,
                    2 => LucideIconKind.Columns2,
                    3 when preset.Layout == WorkspaceLayout.TopAndBottom => LucideIconKind.LayoutTemplate,
                    3 => LucideIconKind.LayoutPanelLeft,
                    _ => LucideIconKind.LayoutGrid
                },
                workspace?.Preset == preset,
                workspace is null ? null : () => workspace.Preset = preset));
        }
    }

    /// <summary>What a pane has open, as the Window menu names it.</summary>
    private static string Describe(BrowserPaneModel pane) => pane.Connection?.Name is { Length: > 0 } name
        ? string.IsNullOrEmpty(pane.Path) ? name : $"{name} \u00b7 {pane.Path}"
        : Ui.Shell.PaneEmpty;

    /// <summary>An entry that is one of a list: no command of the catalog's, no key, a radio tick.</summary>
    internal static CommandEntry Choice(string id, string label, LucideIconKind icon, bool chosen, Action? choose) =>
        new(id, label, string.Empty, icon, UiIconTone.Text,
            choose is null ? ShellPreviewModel.Inert : new RelayCommand(_ => choose()))
        {
            Check = new CommandCheck { IsChecked = chosen },
            IsRadio = true,
            // "window.pane.2" is of "window.pane", "view.scheme.nord" of "view.scheme".
            GroupName = id[..id.LastIndexOf('.')],
        };

    /// <summary>Keeps Maximize Pane's tick on the workspace showing, whichever that is.</summary>
    private static void FollowTheWorkspaces(ShellPreviewModel model, ShellWindowChecks checks)
    {
        var watched = new HashSet<WorkspaceModel>();

        void Refresh()
        {
            checks.Maximize.IsChecked = model.ActiveWorkspace()?.MaximizedPane is not null;
            model.Router.Reconsider();
        }

        void Watch(WorkspaceTab tab)
        {
            if (tab.Workspace is not { } workspace || !watched.Add(workspace)) return;
            workspace.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(WorkspaceModel.MaximizedPane) or nameof(WorkspaceModel.IsDirty)
                    or nameof(WorkspaceModel.Preset))
                {
                    Refresh();
                }
            };
        }

        foreach (var tab in model.Workspaces) Watch(tab);
        model.Workspaces.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Add)
            {
                foreach (var added in e.NewItems?.OfType<WorkspaceTab>() ?? []) Watch(added);
            }

            Refresh();
        };
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellPreviewModel.SelectedWorkspace)) Refresh();
        };
        Refresh();
    }
}
