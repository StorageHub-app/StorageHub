using Avalonia.Headless.XUnit;
using StorageHub.Desktop.Localization;
using StorageHub.Desktop.Services;
using StorageHub.Desktop.Shell;
using StorageHub.Desktop.Themes;
using StorageHub.Desktop.Views;
using Xunit;

namespace StorageHub.Desktop.Tests;

/// <summary>
/// The View menu's switches and choices, and the Window menu's panes, arrangements and
/// workspaces, and the ways of closing several workspaces at once.
/// </summary>
public class WindowMenuTests
{
    /// <summary>
    /// View > Theme opens to the three appearances and the schemes, one of each ticked; the bars
    /// and the zoom switch and step; and the Window menu lists the panes, the arrangements and the
    /// tabs as it opens, each with the one showing ticked, and acts on the panes it names.
    /// </summary>
    [AvaloniaFact]
    public void TheViewAndWindowMenusOfferTheirChoicesWithTheOneShowingTicked()
    {
        var model = ShellPreview.CreateOnWorkspace();
        var view = Menu(model, UiMenuId.View);
        var theme = Assert.Single(view, static entry => entry.Id == UiCommandIds.ViewTheme);
        Assert.NotNull(theme.Children);
        var appearances = theme.Children.Where(static entry => entry.IsRadio).ToArray();
        Assert.Equal(
            [UiCommandIds.ViewLightTheme, UiCommandIds.ViewDarkTheme, UiCommandIds.ViewSystemTheme],
            appearances.Select(static entry => entry.Id));
        Assert.Single(appearances, static entry => entry.Check.IsChecked);
        var schemes = Assert.Single(theme.Children, static entry => entry.Id == UiCommandIds.ViewColorScheme).Children;
        Assert.NotNull(schemes);
        Assert.Equal(ColorSchemeCatalog.All.Count, schemes.Count);
        Assert.Single(schemes, static entry => entry.Check.IsChecked);

        // The bars switch and their ticks follow; the zoom steps and resets.
        model.Router.For(UiCommandIds.ViewToolbar).Execute(null);
        Assert.False(model.ViewToggles.ToolbarVisible);
        Assert.False(Assert.Single(view, static entry => entry.Id == UiCommandIds.ViewToolbar).Check.IsChecked);
        model.Router.For(UiCommandIds.ViewZoomIn).Execute(null);
        model.Router.For(UiCommandIds.ViewZoomIn).Execute(null);
        Assert.Equal(125, model.ViewToggles.ZoomPercent);
        model.Router.For(UiCommandIds.ViewResetZoom).Execute(null);
        Assert.Equal(100, model.ViewToggles.ZoomPercent);

        // The Window menu, as it opens: a numbered entry per pane, the active one ticked, the
        // arrangements under Pane Layout, and a tab per workspace, the one showing ticked.
        var workspace = Assert.IsType<WorkspaceModel>(model.Workspaces[model.SelectedWorkspace].Workspace);
        Assert.True(workspace.Panes.Count > 1);
        model.WindowMenuOpening();
        var window = Menu(model, UiMenuId.Window);
        var panes = window.Where(static entry => entry.Id.StartsWith("window.pane.", StringComparison.Ordinal)).ToArray();
        Assert.Equal(workspace.Panes.Count, panes.Length);
        Assert.Equal(workspace.Panes.IndexOf(workspace.Active), Array.FindIndex(panes, static entry => entry.Check.IsChecked));
        var layouts = Assert.Single(window, static entry => entry.Id == UiCommandIds.WindowPaneLayout).Children;
        Assert.NotNull(layouts);
        Assert.Equal(WorkspacePreset.All.Count, layouts.Count);
        Assert.Single(layouts, static entry => entry.Check.IsChecked);
        var tabs = window.Where(static entry => entry.Id.StartsWith("window.workspace.", StringComparison.Ordinal)).ToArray();
        Assert.Equal(model.Workspaces.Count, tabs.Length);
        Assert.Equal(model.SelectedWorkspace, Array.FindIndex(tabs, static entry => entry.Check.IsChecked));

        // Choosing a pane makes it the active one; maximizing ticks, and closing the others ends it.
        panes[^1].Command.Execute(null);
        Assert.Same(workspace.Panes[^1], workspace.Active);
        model.Router.For(UiCommandIds.WindowMaximizePane).Execute(null);
        Assert.Same(workspace.Active, workspace.MaximizedPane);
        Assert.True(model.Checks[UiCommandIds.WindowMaximizePane].IsChecked);
        var kept = workspace.Active;
        model.Router.For(UiCommandIds.WindowCloseOtherPanes).Execute(null);
        Assert.Equal([kept], workspace.Panes);
        Assert.Null(workspace.MaximizedPane);
        Assert.False(model.Checks[UiCommandIds.WindowMaximizePane].IsChecked);
        Assert.False(model.Router.CanRun(UiCommandIds.WindowClosePane));
    }

    /// <summary>
    /// Close All asks about each changed workspace before any closes, and Cancel on one keeps
    /// them all; Close All Without Saving asks once; Close Other Workspaces keeps the one showing.
    /// None of them closes a page of the shell.
    /// </summary>
    [AvaloniaFact]
    public async Task ClosingSeveralWorkspacesAsksFirstAndCancelKeepsThemAll()
    {
        var model = ShellPreview.CreateOnWorkspace();
        model.AddWorkspace(WorkspacePreset.All[0]);
        var preferences = new DesktopUpdatePreferences();
        var dialogs = new KeyStoreTests.RecordingDialogs { Choice = DialogChoice.Cancel };
        model.Files = new WorkspaceFiles(
            model,
            dialogs,
            new StubFilePicker(),
            new WorkspaceBookmarks(() => preferences, saved => preferences = saved));
        var pages = model.Workspaces.Where(static tab => tab.Workspace is null).ToArray();
        var open = ShellWindowCommands.OpenWorkspaces(model).ToArray();
        var unsaved = open.Count(static tab => tab.Workspace!.IsDirty);
        Assert.True(unsaved > 1);

        // Cancel on the first changed one: nothing more is asked, and nothing closes.
        await model.CloseWorkspacesAsync(open, discard: false, Ui.Commands.WindowCloseAllWorkspaces);
        Assert.Equal((1, Ui.Commands.WindowCloseAllWorkspaces), (dialogs.Asked, dialogs.LastRequest?.Title));
        Assert.Equal(open, ShellWindowCommands.OpenWorkspaces(model));

        // Without saving asks once, how many would lose their changes; No keeps them.
        dialogs.Choice = DialogChoice.No;
        await model.CloseWorkspacesAsync(open, discard: true, Ui.Commands.WindowCloseAllWithoutSaving);
        Assert.Equal(2, dialogs.Asked);
        Assert.Equal(Ui.Format(Ui.Dialogs.DiscardWorkspacesPromptFormat, unsaved), dialogs.LastRequest?.Message);
        Assert.Equal(open, ShellWindowCommands.OpenWorkspaces(model));

        // Close Other Workspaces, Don't Save for each: the one showing stays, and stays showing.
        var showing = open[^1];
        model.SelectedWorkspace = model.Workspaces.IndexOf(showing);
        await model.CloseWorkspacesAsync(
            [.. open.Where(tab => tab != showing)], discard: false, Ui.Commands.WindowCloseOtherWorkspaces);
        Assert.Equal([showing], ShellWindowCommands.OpenWorkspaces(model));
        Assert.Same(showing, model.Workspaces[model.SelectedWorkspace]);

        // And without saving, Yes: every workspace goes, the pages stay.
        dialogs.Choice = DialogChoice.Yes;
        await model.CloseWorkspacesAsync([showing], discard: true, Ui.Commands.WindowCloseAllWithoutSaving);
        Assert.Empty(ShellWindowCommands.OpenWorkspaces(model));
        Assert.Equal(pages, model.Workspaces);
        Assert.InRange(model.SelectedWorkspace, 0, model.Workspaces.Count - 1);
    }

    private static IReadOnlyList<CommandEntry> Menu(ShellPreviewModel model, UiMenuId menu) =>
        model.Menus.Single(section => section.Menu == menu).Items;
}
