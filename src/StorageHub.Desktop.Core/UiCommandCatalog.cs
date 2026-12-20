using Avalonia.Input;
using StorageHub.Desktop.Localization;

namespace StorageHub.Desktop;

/// <summary>The top-level menus, in the order they appear.</summary>
internal enum UiMenuId
{
    Workspace,
    Edit,
    View,
    Go,
    Connections,
    Transfer,
    Sync,
    Tools,
    Window,
    Help,
}

/// <summary>
/// A command as declared: identity and presentation, with its text still to be resolved.
/// </summary>
/// <remarks>
/// Label and description are selectors rather than strings so that the text can follow the
/// current language while the identity cannot. Picking the wrong property is a compile error,
/// which is what the previous dictionary-keyed-by-English-label could not offer.
/// </remarks>
internal sealed record UiCommandSpec(
    string Id,
    UiMenuId Menu,
    Func<CommandStrings, string> Label,
    Func<CommandStrings, string> Description,
    KeyGesture? Shortcut = null,
    UiGlyph? Glyph = null,
    UiIconTone Tone = UiIconTone.Text);

/// <summary>A command with its text resolved for the current language.</summary>
internal sealed record UiCommandDefinition(
    string Id,
    UiMenuId Menu,
    string Label,
    string Description,
    KeyGesture? Shortcut = null,
    UiGlyph? Glyph = null,
    UiIconTone Tone = UiIconTone.Text);

internal static class UiCommandCatalog
{
    /// <summary>
    /// Every command, declared once. Order is the order they appear in their menu.
    /// </summary>
    internal static IReadOnlyList<UiCommandSpec> Specs { get; } =
    [
        new(
            UiCommandIds.WorkspaceNewWorkspace,
            UiMenuId.Workspace,
            static strings => strings.WorkspaceNewWorkspace,
            static strings => strings.WorkspaceNewWorkspaceDescription,
            new KeyGesture(Key.T, KeyModifiers.Control),
            UiGlyph.Add,
            UiIconTone.Primary),
        new(
            UiCommandIds.WorkspaceOpenWorkspace,
            UiMenuId.Workspace,
            static strings => strings.WorkspaceOpenWorkspace,
            static strings => strings.WorkspaceOpenWorkspaceDescription,
            new KeyGesture(Key.O, KeyModifiers.Control),
            UiGlyph.Folder,
            UiIconTone.Text),
        new(
            UiCommandIds.WorkspaceSaveWorkspace,
            UiMenuId.Workspace,
            static strings => strings.WorkspaceSaveWorkspace,
            static strings => strings.WorkspaceSaveWorkspaceDescription,
            new KeyGesture(Key.S, KeyModifiers.Control),
            UiGlyph.Save,
            UiIconTone.Text),
        new(
            UiCommandIds.WorkspaceSaveWorkspaceAs,
            UiMenuId.Workspace,
            static strings => strings.WorkspaceSaveWorkspaceAs,
            static strings => strings.WorkspaceSaveWorkspaceAsDescription,
            new KeyGesture(Key.S, KeyModifiers.Control | KeyModifiers.Shift),
            UiGlyph.Save,
            UiIconTone.Text),
        new(
            UiCommandIds.WorkspaceRenameWorkspace,
            UiMenuId.Workspace,
            static strings => strings.WorkspaceRenameWorkspace,
            static strings => strings.WorkspaceRenameWorkspaceDescription,
            null,
            UiGlyph.Rename,
            UiIconTone.Text),
        new(
            UiCommandIds.WorkspaceCloseWorkspace,
            UiMenuId.Window,
            static strings => strings.WorkspaceCloseWorkspace,
            static strings => strings.WorkspaceCloseWorkspaceDescription,
            new KeyGesture(Key.W, KeyModifiers.Control),
            UiGlyph.Close,
            UiIconTone.Text),
        new(
            UiCommandIds.WorkspaceExit,
            UiMenuId.Workspace,
            static strings => strings.WorkspaceExit,
            static strings => strings.WorkspaceExitDescription,
            null,
            UiGlyph.Exit,
            UiIconTone.Text),
        new(
            UiCommandIds.EditNewFolder,
            UiMenuId.Edit,
            static strings => strings.EditNewFolder,
            static strings => strings.EditNewFolderDescription,
            new KeyGesture(Key.N, KeyModifiers.Control | KeyModifiers.Shift),
            UiGlyph.Folder,
            UiIconTone.Text),
        new(
            UiCommandIds.EditNewEmptyFile,
            UiMenuId.Edit,
            static strings => strings.EditNewEmptyFile,
            static strings => strings.EditNewEmptyFileDescription,
            new KeyGesture(Key.N, KeyModifiers.Control | KeyModifiers.Alt),
            UiGlyph.File,
            UiIconTone.Text),
        new(
            UiCommandIds.EditCut,
            UiMenuId.Edit,
            static strings => strings.EditCut,
            static strings => strings.EditCutDescription,
            new KeyGesture(Key.X, KeyModifiers.Control),
            UiGlyph.Cut,
            UiIconTone.Text),
        new(
            UiCommandIds.EditCopy,
            UiMenuId.Edit,
            static strings => strings.EditCopy,
            static strings => strings.EditCopyDescription,
            new KeyGesture(Key.C, KeyModifiers.Control),
            UiGlyph.Copy,
            UiIconTone.Text),
        new(
            UiCommandIds.EditPaste,
            UiMenuId.Edit,
            static strings => strings.EditPaste,
            static strings => strings.EditPasteDescription,
            new KeyGesture(Key.V, KeyModifiers.Control),
            UiGlyph.Paste,
            UiIconTone.Text),
        new(
            UiCommandIds.EditRename,
            UiMenuId.Edit,
            static strings => strings.EditRename,
            static strings => strings.EditRenameDescription,
            new KeyGesture(Key.F2),
            UiGlyph.Rename,
            UiIconTone.Text),
        new(
            UiCommandIds.EditBatchRename,
            UiMenuId.Edit,
            static strings => strings.EditBatchRename,
            static strings => strings.EditBatchRenameDescription,
            null,
            UiGlyph.Profiles,
            UiIconTone.Text),
        new(
            UiCommandIds.EditDelete,
            UiMenuId.Edit,
            static strings => strings.EditDelete,
            static strings => strings.EditDeleteDescription,
            new KeyGesture(Key.Delete),
            UiGlyph.Delete,
            UiIconTone.Danger),
        new(
            UiCommandIds.EditSelectAll,
            UiMenuId.Edit,
            static strings => strings.EditSelectAll,
            static strings => strings.EditSelectAllDescription,
            new KeyGesture(Key.A, KeyModifiers.Control),
            UiGlyph.SelectAll,
            UiIconTone.Text),
        new(
            UiCommandIds.EditInvertSelection,
            UiMenuId.Edit,
            static strings => strings.EditInvertSelection,
            static strings => strings.EditInvertSelectionDescription,
            new KeyGesture(Key.I, KeyModifiers.Control),
            UiGlyph.Invert,
            UiIconTone.Text),
        new(
            UiCommandIds.EditProperties,
            UiMenuId.Edit,
            static strings => strings.EditProperties,
            static strings => strings.EditPropertiesDescription,
            new KeyGesture(Key.Enter, KeyModifiers.Alt),
            UiGlyph.Properties,
            UiIconTone.Text),
        new(
            UiCommandIds.ViewRefresh,
            UiMenuId.View,
            static strings => strings.ViewRefresh,
            static strings => strings.ViewRefreshDescription,
            new KeyGesture(Key.F5),
            UiGlyph.Refresh,
            UiIconTone.Text),
        new(
            UiCommandIds.ViewConnectionsPanel,
            UiMenuId.View,
            static strings => strings.ViewConnectionsPanel,
            static strings => strings.ViewConnectionsPanelDescription,
            new KeyGesture(Key.B, KeyModifiers.Control),
            UiGlyph.Connections,
            UiIconTone.Text),
        new(
            UiCommandIds.ViewMoveConnectionsPanel,
            UiMenuId.View,
            static strings => strings.ViewMoveConnectionsPanel,
            static strings => strings.ViewMoveConnectionsPanelDescription,
            null,
            UiGlyph.Layers,
            UiIconTone.Text),
        new(
            UiCommandIds.ViewDirectoryTree,
            UiMenuId.View,
            static strings => strings.ViewDirectoryTree,
            static strings => strings.ViewDirectoryTreeDescription,
            null,
            UiGlyph.Tree,
            UiIconTone.Text),
        new(
            UiCommandIds.ViewTransferQueue,
            UiMenuId.View,
            static strings => strings.ViewTransferQueue,
            static strings => strings.ViewTransferQueueDescription,
            null,
            UiGlyph.Queue,
            UiIconTone.Text),
        new(
            UiCommandIds.ViewSessionLog,
            UiMenuId.View,
            static strings => strings.ViewSessionLog,
            static strings => strings.ViewSessionLogDescription,
            null,
            UiGlyph.Log,
            UiIconTone.Text),
        new(
            UiCommandIds.ViewHiddenFiles,
            UiMenuId.View,
            static strings => strings.ViewHiddenFiles,
            static strings => strings.ViewHiddenFilesDescription,
            null,
            UiGlyph.Hidden,
            UiIconTone.Text),
        new(
            UiCommandIds.ViewTheme,
            UiMenuId.View,
            static strings => strings.ViewTheme,
            static strings => strings.ViewThemeDescription,
            null,
            UiGlyph.Theme,
            UiIconTone.Text),
        new(
            UiCommandIds.GoBack,
            UiMenuId.Go,
            static strings => strings.GoBack,
            static strings => strings.GoBackDescription,
            new KeyGesture(Key.Left, KeyModifiers.Alt),
            UiGlyph.Back,
            UiIconTone.Text),
        new(
            UiCommandIds.GoForward,
            UiMenuId.Go,
            static strings => strings.GoForward,
            static strings => strings.GoForwardDescription,
            new KeyGesture(Key.Right, KeyModifiers.Alt),
            UiGlyph.Forward,
            UiIconTone.Text),
        new(
            UiCommandIds.GoUp,
            UiMenuId.Go,
            static strings => strings.GoUp,
            static strings => strings.GoUpDescription,
            new KeyGesture(Key.Up, KeyModifiers.Alt),
            UiGlyph.Up,
            UiIconTone.Text),
        new(
            UiCommandIds.GoFocusAddress,
            UiMenuId.Go,
            static strings => strings.GoFocusAddress,
            static strings => strings.GoFocusAddressDescription,
            new KeyGesture(Key.L, KeyModifiers.Control),
            UiGlyph.Link,
            UiIconTone.Text),
        new(
            UiCommandIds.GoNextPane,
            UiMenuId.Go,
            static strings => strings.GoNextPane,
            static strings => strings.GoNextPaneDescription,
            new KeyGesture(Key.F6),
            UiGlyph.Layers,
            UiIconTone.Text),
        new(
            UiCommandIds.GoHome,
            UiMenuId.Go,
            static strings => strings.GoHome,
            static strings => strings.GoHomeDescription,
            null,
            UiGlyph.Home,
            UiIconTone.Text),
        new(
            UiCommandIds.GoHistory,
            UiMenuId.Go,
            static strings => strings.GoHistory,
            static strings => strings.GoHistoryDescription,
            null,
            UiGlyph.History,
            UiIconTone.Text),
        new(
            UiCommandIds.GoFavorites,
            UiMenuId.Go,
            static strings => strings.GoFavorites,
            static strings => strings.GoFavoritesDescription,
            null,
            UiGlyph.Favorite,
            UiIconTone.Warning),
        new(
            UiCommandIds.ConnectionsNewConnection,
            UiMenuId.Connections,
            static strings => strings.ConnectionsNewConnection,
            static strings => strings.ConnectionsNewConnectionDescription,
            new KeyGesture(Key.M, KeyModifiers.Control | KeyModifiers.Shift),
            UiGlyph.Add,
            UiIconTone.Text),
        new(
            UiCommandIds.ConnectionsKeyStore,
            UiMenuId.Connections,
            static strings => strings.ConnectionsKeyStore,
            static strings => strings.ConnectionsKeyStoreDescription,
            new KeyGesture(Key.K, KeyModifiers.Control | KeyModifiers.Shift),
            UiGlyph.Key,
            UiIconTone.Text),
        new(
            UiCommandIds.ConnectionsQuickConnect,
            UiMenuId.Connections,
            static strings => strings.ConnectionsQuickConnect,
            static strings => strings.ConnectionsQuickConnectDescription,
            new KeyGesture(Key.K, KeyModifiers.Control),
            UiGlyph.Connect,
            UiIconTone.Text),
        new(
            UiCommandIds.ConnectionsReconnect,
            UiMenuId.Connections,
            static strings => strings.ConnectionsReconnect,
            static strings => strings.ConnectionsReconnectDescription,
            null,
            UiGlyph.Refresh,
            UiIconTone.Text),
        new(
            UiCommandIds.ConnectionsDisconnect,
            UiMenuId.Connections,
            static strings => strings.ConnectionsDisconnect,
            static strings => strings.ConnectionsDisconnectDescription,
            null,
            UiGlyph.Disconnect,
            UiIconTone.Text),
        new(
            UiCommandIds.ConnectionsTestConnection,
            UiMenuId.Connections,
            static strings => strings.ConnectionsTestConnection,
            static strings => strings.ConnectionsTestConnectionDescription,
            null,
            UiGlyph.Test,
            UiIconTone.Success),
        new(
            UiCommandIds.ConnectionsFtpConsole,
            UiMenuId.Connections,
            static strings => strings.ConnectionsFtpConsole,
            static strings => strings.ConnectionsFtpConsoleDescription,
            null,
            UiGlyph.Terminal,
            UiIconTone.Text),
        new(
            UiCommandIds.TransferStartQueue,
            UiMenuId.Transfer,
            static strings => strings.TransferStartQueue,
            static strings => strings.TransferStartQueueDescription,
            new KeyGesture(Key.F7),
            UiGlyph.Run,
            UiIconTone.Success),
        new(
            UiCommandIds.TransferPauseAll,
            UiMenuId.Transfer,
            static strings => strings.TransferPauseAll,
            static strings => strings.TransferPauseAllDescription,
            new KeyGesture(Key.F8),
            UiGlyph.Pause,
            UiIconTone.Text),
        new(
            UiCommandIds.TransferResumeAll,
            UiMenuId.Transfer,
            static strings => strings.TransferResumeAll,
            static strings => strings.TransferResumeAllDescription,
            new KeyGesture(Key.F9),
            UiGlyph.Run,
            UiIconTone.Text),
        new(
            UiCommandIds.TransferCancelSelected,
            UiMenuId.Transfer,
            static strings => strings.TransferCancelSelected,
            static strings => strings.TransferCancelSelectedDescription,
            null,
            UiGlyph.Stop,
            UiIconTone.Danger),
        new(
            UiCommandIds.TransferSpeedLimits,
            UiMenuId.Transfer,
            static strings => strings.TransferSpeedLimits,
            static strings => strings.TransferSpeedLimitsDescription,
            null,
            UiGlyph.Speed,
            UiIconTone.Text),
        new(
            UiCommandIds.SyncComparePanes,
            UiMenuId.Sync,
            static strings => strings.SyncComparePanes,
            static strings => strings.SyncComparePanesDescription,
            new KeyGesture(Key.D, KeyModifiers.Control),
            UiGlyph.Compare,
            UiIconTone.Text),
        new(
            UiCommandIds.SyncReviewRun,
            UiMenuId.Sync,
            static strings => strings.SyncReviewRun,
            static strings => strings.SyncReviewRunDescription,
            new KeyGesture(Key.P, KeyModifiers.Control | KeyModifiers.Shift),
            UiGlyph.Test,
            UiIconTone.Text),
        new(
            UiCommandIds.SyncSyncProfiles,
            UiMenuId.Sync,
            static strings => strings.SyncSyncProfiles,
            static strings => strings.SyncSyncProfilesDescription,
            null,
            UiGlyph.Profiles,
            UiIconTone.Text),
        new(
            UiCommandIds.SyncSchedules,
            UiMenuId.Sync,
            static strings => strings.SyncSchedules,
            static strings => strings.SyncSchedulesDescription,
            new KeyGesture(Key.S, KeyModifiers.Control | KeyModifiers.Alt),
            UiGlyph.Schedule,
            UiIconTone.Text),
        new(
            UiCommandIds.ToolsSearch,
            UiMenuId.Tools,
            static strings => strings.ToolsSearch,
            static strings => strings.ToolsSearchDescription,
            new KeyGesture(Key.F, KeyModifiers.Control),
            UiGlyph.Search,
            UiIconTone.Text),
        new(
            UiCommandIds.ToolsBackgroundAgent,
            UiMenuId.Tools,
            static strings => strings.ToolsBackgroundAgent,
            static strings => strings.ToolsBackgroundAgentDescription,
            null,
            UiGlyph.Server,
            UiIconTone.Text),
        new(
            UiCommandIds.ToolsCleanUpLeftovers,
            UiMenuId.Tools,
            static strings => strings.ToolsCleanUpLeftovers,
            static strings => strings.ToolsCleanUpLeftoversDescription,
            null,
            UiGlyph.Delete,
            UiIconTone.Text),
        new(
            UiCommandIds.ToolsChecksums,
            UiMenuId.Tools,
            static strings => strings.ToolsChecksums,
            static strings => strings.ToolsChecksumsDescription,
            null,
            UiGlyph.Checksum,
            UiIconTone.Text),
        new(
            UiCommandIds.ToolsSettings,
            UiMenuId.Tools,
            static strings => strings.ToolsSettings,
            static strings => strings.ToolsSettingsDescription,
            new KeyGesture(Key.OemComma, KeyModifiers.Control),
            UiGlyph.Settings,
            UiIconTone.Text),
        new(
            UiCommandIds.ToolsExportSettings,
            UiMenuId.Tools,
            static strings => strings.ToolsExportSettings,
            static strings => strings.ToolsExportSettingsDescription,
            null,
            UiGlyph.Upload,
            UiIconTone.Text),
        new(
            UiCommandIds.ToolsImportSettings,
            UiMenuId.Tools,
            static strings => strings.ToolsImportSettings,
            static strings => strings.ToolsImportSettingsDescription,
            null,
            UiGlyph.Download,
            UiIconTone.Text),
        new(
            UiCommandIds.ToolsLogs,
            UiMenuId.Tools,
            static strings => strings.ToolsLogs,
            static strings => strings.ToolsLogsDescription,
            null,
            UiGlyph.Log,
            UiIconTone.Text),
        new(
            UiCommandIds.ToolsDiagnostics,
            UiMenuId.Tools,
            static strings => strings.ToolsDiagnostics,
            static strings => strings.ToolsDiagnosticsDescription,
            null,
            UiGlyph.Diagnostics,
            UiIconTone.Text),
        new(
            UiCommandIds.HelpCheckForUpdates,
            UiMenuId.Help,
            static strings => strings.HelpCheckForUpdates,
            static strings => strings.HelpCheckForUpdatesDescription,
            null,
            UiGlyph.Refresh,
            UiIconTone.Text),
        new(
            UiCommandIds.HelpKeyboardShortcuts,
            UiMenuId.Help,
            static strings => strings.HelpKeyboardShortcuts,
            static strings => strings.HelpKeyboardShortcutsDescription,
            null,
            UiGlyph.Keyboard,
            UiIconTone.Text),
        new(
            UiCommandIds.HelpDocumentation,
            UiMenuId.Help,
            static strings => strings.HelpDocumentation,
            static strings => strings.HelpDocumentationDescription,
            new KeyGesture(Key.F1),
            UiGlyph.Documentation,
            UiIconTone.Text),
        new(
            UiCommandIds.HelpReportIssue,
            UiMenuId.Help,
            static strings => strings.HelpReportIssue,
            static strings => strings.HelpReportIssueDescription,
            null,
            UiGlyph.Bug,
            UiIconTone.Text),
        new(
            UiCommandIds.HelpAboutStorageHub,
            UiMenuId.Help,
            static strings => strings.HelpAboutStorageHub,
            static strings => strings.HelpAboutStorageHubDescription,
            null,
            UiGlyph.Info,
            UiIconTone.Text),

        // The View and Window menus of 2.6: what was in Settings or on a pane's own header, and
        // what had no switch anywhere, where a menu bar is expected to have it.
        new(
            UiCommandIds.ViewToolbar,
            UiMenuId.View,
            static strings => strings.ViewToolbar,
            static strings => strings.ViewToolbarDescription,
            null,
            UiGlyph.Toolbar,
            UiIconTone.Text),
        new(
            UiCommandIds.ViewStatusBar,
            UiMenuId.View,
            static strings => strings.ViewStatusBar,
            static strings => strings.ViewStatusBarDescription,
            null,
            UiGlyph.StatusBar,
            UiIconTone.Text),
        new(
            UiCommandIds.ViewTreeInAllPanes,
            UiMenuId.View,
            static strings => strings.ViewTreeInAllPanes,
            static strings => strings.ViewTreeInAllPanesDescription,
            null,
            UiGlyph.Tree,
            UiIconTone.Text),
        new(
            UiCommandIds.ViewToolbarLabels,
            UiMenuId.View,
            static strings => strings.ViewToolbarLabels,
            static strings => strings.ViewToolbarLabelsDescription,
            null,
            UiGlyph.Toolbar,
            UiIconTone.Text),
        new(
            UiCommandIds.ViewLabelsUnderIcons,
            UiMenuId.View,
            static strings => strings.ViewLabelsUnderIcons,
            static strings => strings.ViewLabelsUnderIconsDescription,
            null,
            UiGlyph.Toolbar,
            UiIconTone.Text),
        new(
            UiCommandIds.ViewLightTheme,
            UiMenuId.View,
            static strings => strings.ViewLightTheme,
            static strings => strings.ViewLightThemeDescription,
            null,
            UiGlyph.LightTheme,
            UiIconTone.Text),
        new(
            UiCommandIds.ViewDarkTheme,
            UiMenuId.View,
            static strings => strings.ViewDarkTheme,
            static strings => strings.ViewDarkThemeDescription,
            null,
            UiGlyph.DarkTheme,
            UiIconTone.Text),
        new(
            UiCommandIds.ViewSystemTheme,
            UiMenuId.View,
            static strings => strings.ViewSystemTheme,
            static strings => strings.ViewSystemThemeDescription,
            null,
            UiGlyph.SystemTheme,
            UiIconTone.Text),
        new(
            UiCommandIds.ViewColorScheme,
            UiMenuId.View,
            static strings => strings.ViewColorScheme,
            static strings => strings.ViewColorSchemeDescription,
            null,
            UiGlyph.Palette,
            UiIconTone.Text),
        new(
            UiCommandIds.ViewZoomIn,
            UiMenuId.View,
            static strings => strings.ViewZoomIn,
            static strings => strings.ViewZoomInDescription,
            new KeyGesture(Key.OemPlus, KeyModifiers.Control),
            UiGlyph.ZoomIn,
            UiIconTone.Text),
        new(
            UiCommandIds.ViewZoomOut,
            UiMenuId.View,
            static strings => strings.ViewZoomOut,
            static strings => strings.ViewZoomOutDescription,
            new KeyGesture(Key.OemMinus, KeyModifiers.Control),
            UiGlyph.ZoomOut,
            UiIconTone.Text),
        new(
            UiCommandIds.ViewResetZoom,
            UiMenuId.View,
            static strings => strings.ViewResetZoom,
            static strings => strings.ViewResetZoomDescription,
            new KeyGesture(Key.D0, KeyModifiers.Control),
            UiGlyph.ZoomReset,
            UiIconTone.Text),
        new(
            UiCommandIds.ViewFullScreen,
            UiMenuId.View,
            static strings => strings.ViewFullScreen,
            static strings => strings.ViewFullScreenDescription,
            new KeyGesture(Key.F11),
            UiGlyph.FullScreen,
            UiIconTone.Text),
        new(
            UiCommandIds.ViewResetPanelSizes,
            UiMenuId.View,
            static strings => strings.ViewResetPanelSizes,
            static strings => strings.ViewResetPanelSizesDescription,
            null,
            UiGlyph.ResetLayout,
            UiIconTone.Text),
        new(
            UiCommandIds.GoPreviousPane,
            UiMenuId.Go,
            static strings => strings.GoPreviousPane,
            static strings => strings.GoPreviousPaneDescription,
            new KeyGesture(Key.F6, KeyModifiers.Shift),
            UiGlyph.Layers,
            UiIconTone.Text),
        new(
            UiCommandIds.WindowNewPane,
            UiMenuId.Window,
            static strings => strings.WindowNewPane,
            static strings => strings.WindowNewPaneDescription,
            null,
            UiGlyph.Pane,
            UiIconTone.Text),
        new(
            UiCommandIds.WindowClosePane,
            UiMenuId.Window,
            static strings => strings.WindowClosePane,
            static strings => strings.WindowClosePaneDescription,
            new KeyGesture(Key.W, KeyModifiers.Control | KeyModifiers.Shift),
            UiGlyph.ClosePane,
            UiIconTone.Text),
        new(
            UiCommandIds.WindowCloseOtherPanes,
            UiMenuId.Window,
            static strings => strings.WindowCloseOtherPanes,
            static strings => strings.WindowCloseOtherPanesDescription,
            null,
            UiGlyph.ClosePane,
            UiIconTone.Text),
        new(
            UiCommandIds.WindowSwapPanes,
            UiMenuId.Window,
            static strings => strings.WindowSwapPanes,
            static strings => strings.WindowSwapPanesDescription,
            null,
            UiGlyph.Swap,
            UiIconTone.Text),
        new(
            UiCommandIds.WindowEqualPaneSizes,
            UiMenuId.Window,
            static strings => strings.WindowEqualPaneSizes,
            static strings => strings.WindowEqualPaneSizesDescription,
            null,
            UiGlyph.EqualSizes,
            UiIconTone.Text),
        new(
            UiCommandIds.WindowMaximizePane,
            UiMenuId.Window,
            static strings => strings.WindowMaximizePane,
            static strings => strings.WindowMaximizePaneDescription,
            null,
            UiGlyph.Maximize,
            UiIconTone.Text),
        new(
            UiCommandIds.WindowPaneLayout,
            UiMenuId.Window,
            static strings => strings.WindowPaneLayout,
            static strings => strings.WindowPaneLayoutDescription,
            null,
            UiGlyph.Layout,
            UiIconTone.Text),
        new(
            UiCommandIds.WindowNextWorkspace,
            UiMenuId.Window,
            static strings => strings.WindowNextWorkspace,
            static strings => strings.WindowNextWorkspaceDescription,
            new KeyGesture(Key.Tab, KeyModifiers.Control),
            UiGlyph.Forward,
            UiIconTone.Text),
        new(
            UiCommandIds.WindowPreviousWorkspace,
            UiMenuId.Window,
            static strings => strings.WindowPreviousWorkspace,
            static strings => strings.WindowPreviousWorkspaceDescription,
            new KeyGesture(Key.Tab, KeyModifiers.Control | KeyModifiers.Shift),
            UiGlyph.Back,
            UiIconTone.Text),
        new(
            UiCommandIds.WindowSaveAllWorkspaces,
            UiMenuId.Window,
            static strings => strings.WindowSaveAllWorkspaces,
            static strings => strings.WindowSaveAllWorkspacesDescription,
            null,
            UiGlyph.SaveAll,
            UiIconTone.Text),
        new(
            UiCommandIds.WindowCloseOtherWorkspaces,
            UiMenuId.Window,
            static strings => strings.WindowCloseOtherWorkspaces,
            static strings => strings.WindowCloseOtherWorkspacesDescription,
            null,
            UiGlyph.Close,
            UiIconTone.Text),
        new(
            UiCommandIds.WindowCloseAllWorkspaces,
            UiMenuId.Window,
            static strings => strings.WindowCloseAllWorkspaces,
            static strings => strings.WindowCloseAllWorkspacesDescription,
            null,
            UiGlyph.CloseAll,
            UiIconTone.Text),
        new(
            UiCommandIds.WindowCloseAllWithoutSaving,
            UiMenuId.Window,
            static strings => strings.WindowCloseAllWithoutSaving,
            static strings => strings.WindowCloseAllWithoutSavingDescription,
            null,
            UiGlyph.CloseAll,
            UiIconTone.Danger),
    ];

    /// <summary>
    /// What each menu lists, in order, with <see cref="ToolbarLayout.Separator"/> between groups.
    /// </summary>
    /// <remarks>
    /// Apart from <see cref="Specs"/>, whose order is the Shortcuts page's, so a menu can be grouped
    /// without moving a command around that page. Actions first, then what changes them, with
    /// anything that deletes or leaves on its own at the foot. A command can be left out of every
    /// menu, as Go > Favorites is: the Go menu lists the favourites themselves, so an entry that
    /// opens a list of them beside it would be the same thing twice.
    /// </remarks>
    internal static IReadOnlyDictionary<UiMenuId, IReadOnlyList<string>> MenuLayout { get; } =
        new Dictionary<UiMenuId, IReadOnlyList<string>>
        {
            [UiMenuId.Workspace] =
            [
                UiCommandIds.WorkspaceNewWorkspace, UiCommandIds.WorkspaceOpenWorkspace, ToolbarLayout.Separator,
                UiCommandIds.WorkspaceSaveWorkspace, UiCommandIds.WorkspaceSaveWorkspaceAs,
                UiCommandIds.WorkspaceRenameWorkspace, ToolbarLayout.Separator,
                UiCommandIds.WorkspaceExit,
            ],
            [UiMenuId.Edit] =
            [
                UiCommandIds.EditCut, UiCommandIds.EditCopy, UiCommandIds.EditPaste, ToolbarLayout.Separator,
                UiCommandIds.EditNewFolder, UiCommandIds.EditNewEmptyFile, ToolbarLayout.Separator,
                UiCommandIds.EditRename, UiCommandIds.EditBatchRename, ToolbarLayout.Separator,
                UiCommandIds.EditSelectAll, UiCommandIds.EditInvertSelection, ToolbarLayout.Separator,
                UiCommandIds.EditDelete, ToolbarLayout.Separator,
                UiCommandIds.EditProperties,
            ],
            [UiMenuId.View] =
            [
                UiCommandIds.ViewConnectionsPanel, UiCommandIds.ViewTransferQueue, UiCommandIds.ViewSessionLog,
                UiCommandIds.ViewToolbar, UiCommandIds.ViewStatusBar, ToolbarLayout.Separator,
                UiCommandIds.ViewDirectoryTree, UiCommandIds.ViewTreeInAllPanes, UiCommandIds.ViewHiddenFiles,
                ToolbarLayout.Separator,
                UiCommandIds.ViewTheme, UiCommandIds.ViewToolbarLabels, UiCommandIds.ViewLabelsUnderIcons,
                ToolbarLayout.Separator,
                UiCommandIds.ViewZoomIn, UiCommandIds.ViewZoomOut, UiCommandIds.ViewResetZoom, ToolbarLayout.Separator,
                UiCommandIds.ViewFullScreen, UiCommandIds.ViewMoveConnectionsPanel, UiCommandIds.ViewResetPanelSizes,
                ToolbarLayout.Separator,
                UiCommandIds.ViewRefresh,
            ],
            [UiMenuId.Go] =
            [
                UiCommandIds.GoBack, UiCommandIds.GoForward, UiCommandIds.GoUp, UiCommandIds.GoHome,
                ToolbarLayout.Separator,
                UiCommandIds.GoFocusAddress, UiCommandIds.GoNextPane, UiCommandIds.GoPreviousPane,
                ToolbarLayout.Separator,
                UiCommandIds.GoHistory,
            ],
            [UiMenuId.Connections] =
            [
                UiCommandIds.ConnectionsNewConnection, UiCommandIds.ConnectionsQuickConnect, ToolbarLayout.Separator,
                UiCommandIds.ConnectionsReconnect, UiCommandIds.ConnectionsDisconnect,
                UiCommandIds.ConnectionsTestConnection, ToolbarLayout.Separator,
                UiCommandIds.ConnectionsKeyStore, UiCommandIds.ConnectionsFtpConsole,
            ],
            [UiMenuId.Transfer] =
            [
                UiCommandIds.TransferStartQueue, UiCommandIds.TransferPauseAll, UiCommandIds.TransferResumeAll,
                ToolbarLayout.Separator,
                UiCommandIds.TransferCancelSelected, ToolbarLayout.Separator,
                UiCommandIds.TransferSpeedLimits,
            ],
            [UiMenuId.Sync] =
            [
                UiCommandIds.SyncComparePanes, ToolbarLayout.Separator,
                UiCommandIds.SyncSyncProfiles, UiCommandIds.SyncReviewRun, UiCommandIds.SyncSchedules,
            ],
            [UiMenuId.Tools] =
            [
                UiCommandIds.ToolsSearch, UiCommandIds.ToolsChecksums, ToolbarLayout.Separator,
                UiCommandIds.ToolsBackgroundAgent, UiCommandIds.ToolsCleanUpLeftovers,
                UiCommandIds.ToolsDiagnostics, UiCommandIds.ToolsLogs, ToolbarLayout.Separator,
                UiCommandIds.ToolsExportSettings, UiCommandIds.ToolsImportSettings, ToolbarLayout.Separator,
                UiCommandIds.ToolsSettings,
            ],
            // The panes and workspaces that are open, listed as the menu opens between the groups
            // the shell marks (ShellWindowMenu): the panes after the arrangement, the workspaces
            // after Next and Previous.
            [UiMenuId.Window] =
            [
                UiCommandIds.WindowNewPane, UiCommandIds.WindowClosePane, UiCommandIds.WindowCloseOtherPanes,
                ToolbarLayout.Separator,
                UiCommandIds.WindowSwapPanes, UiCommandIds.WindowEqualPaneSizes, UiCommandIds.WindowMaximizePane,
                UiCommandIds.WindowPaneLayout, ToolbarLayout.Separator,
                UiCommandIds.WindowNextWorkspace, UiCommandIds.WindowPreviousWorkspace, ToolbarLayout.Separator,
                UiCommandIds.WindowSaveAllWorkspaces, ToolbarLayout.Separator,
                UiCommandIds.WorkspaceCloseWorkspace, UiCommandIds.WindowCloseOtherWorkspaces,
                UiCommandIds.WindowCloseAllWorkspaces, UiCommandIds.WindowCloseAllWithoutSaving,
            ],
            [UiMenuId.Help] =
            [
                UiCommandIds.HelpDocumentation, UiCommandIds.HelpKeyboardShortcuts, UiCommandIds.HelpReportIssue,
                ToolbarLayout.Separator,
                UiCommandIds.HelpCheckForUpdates, ToolbarLayout.Separator,
                UiCommandIds.HelpAboutStorageHub,
            ],
        };

    /// <summary>
    /// The entries an entry opens to the side, for the few that are a choice of several rather
    /// than one action: View > Theme's appearances and schemes.
    /// </summary>
    /// <remarks>
    /// The entry itself is still a command, which a toolbar button or a key runs: Theme steps to
    /// the next appearance, Color Scheme to the next scheme, Pane Layout to the next arrangement.
    /// Color Scheme and Pane Layout list their choices as well, which the shell adds since they
    /// are not commands.
    /// </remarks>
    internal static IReadOnlyDictionary<string, IReadOnlyList<string>> Submenus { get; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            [UiCommandIds.ViewTheme] =
            [
                UiCommandIds.ViewLightTheme, UiCommandIds.ViewDarkTheme, UiCommandIds.ViewSystemTheme,
                ToolbarLayout.Separator,
                UiCommandIds.ViewColorScheme,
            ],
            [UiCommandIds.ViewColorScheme] = [],
            [UiCommandIds.WindowPaneLayout] = [],
        };

    /// <summary>The menus, in display order.</summary>
    internal static IReadOnlyList<UiMenuId> Menus { get; } = Enum.GetValues<UiMenuId>();

    /// <summary>
    /// Every command with its text resolved for the current language. Rebuilt on each call
    /// rather than cached, so a language change is picked up by the next menu that is built.
    /// </summary>
    internal static IReadOnlyList<UiCommandDefinition> Definitions => Resolve(Ui.Commands);

    /// <summary>The menu's title in the current language.</summary>
    internal static string MenuTitle(UiMenuId menu)
    {
        var shell = Ui.Shell;
        return menu switch
        {
            UiMenuId.Workspace => shell.MenuWorkspace,
            UiMenuId.Edit => shell.MenuEdit,
            UiMenuId.View => shell.MenuView,
            UiMenuId.Go => shell.MenuGo,
            UiMenuId.Connections => shell.MenuConnections,
            UiMenuId.Transfer => shell.MenuTransfer,
            UiMenuId.Sync => shell.MenuSync,
            UiMenuId.Tools => shell.MenuTools,
            UiMenuId.Window => shell.MenuWindow,
            UiMenuId.Help => shell.MenuHelp,
            _ => menu.ToString()
        };
    }

    /// <summary>The commands in one menu, in order.</summary>
    internal static IEnumerable<UiCommandDefinition> ForMenu(UiMenuId menu) =>
        Definitions.Where(definition => definition.Menu == menu);

    /// <summary>Looks a command up by its stable id.</summary>
    internal static UiCommandDefinition GetDefinition(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return Definitions.FirstOrDefault(definition =>
                   string.Equals(definition.Id, id, StringComparison.Ordinal))
               ?? throw new KeyNotFoundException($"No command is registered with the id '{id}'.");
    }

    /// <summary>
    /// Whether a declared command is actually wired up yet.
    /// </summary>
    /// <remarks>
    /// Keyed on the id rather than the label, so the set does not change with the language,
    /// and so a command that is renamed keeps its place here.
    /// </remarks>
    internal static bool IsAvailable(string commandId) => commandId is
        UiCommandIds.WorkspaceNewWorkspace or
        UiCommandIds.WorkspaceOpenWorkspace or
        UiCommandIds.WorkspaceSaveWorkspace or
        UiCommandIds.WorkspaceSaveWorkspaceAs or
        UiCommandIds.WorkspaceRenameWorkspace or
        UiCommandIds.WorkspaceCloseWorkspace or
        UiCommandIds.WorkspaceExit or
        UiCommandIds.EditCut or
        UiCommandIds.EditCopy or
        UiCommandIds.EditPaste or
        UiCommandIds.EditNewFolder or
        UiCommandIds.EditNewEmptyFile or
        UiCommandIds.EditRename or
        UiCommandIds.EditBatchRename or
        UiCommandIds.EditDelete or
        UiCommandIds.EditSelectAll or
        UiCommandIds.EditInvertSelection or
        UiCommandIds.EditProperties or
        UiCommandIds.ViewRefresh or
        UiCommandIds.ViewConnectionsPanel or
        UiCommandIds.ViewMoveConnectionsPanel or
        UiCommandIds.GoBack or
        UiCommandIds.GoForward or
        UiCommandIds.GoUp or
        UiCommandIds.GoFocusAddress or
        UiCommandIds.GoNextPane or
        UiCommandIds.ConnectionsNewConnection or
        UiCommandIds.ConnectionsKeyStore or
        // The View, Go and Connections entries 1.4 declared and never wired (ShellViewCommands).
        UiCommandIds.ViewDirectoryTree or
        UiCommandIds.ViewTransferQueue or
        UiCommandIds.ViewSessionLog or
        UiCommandIds.ViewHiddenFiles or
        UiCommandIds.ViewTheme or
        UiCommandIds.GoHome or
        UiCommandIds.GoHistory or
        UiCommandIds.GoFavorites or
        UiCommandIds.ConnectionsQuickConnect or
        UiCommandIds.ConnectionsReconnect or
        UiCommandIds.ConnectionsDisconnect or
        UiCommandIds.ConnectionsTestConnection or
        UiCommandIds.ConnectionsFtpConsole or
        UiCommandIds.ToolsBackgroundAgent or
        UiCommandIds.ToolsCleanUpLeftovers or
        UiCommandIds.SyncReviewRun or
        UiCommandIds.SyncSyncProfiles or
        UiCommandIds.SyncSchedules or
        UiCommandIds.SyncComparePanes or
        UiCommandIds.ToolsSettings or
        UiCommandIds.TransferSpeedLimits or
        UiCommandIds.ToolsExportSettings or
        UiCommandIds.ToolsImportSettings or
        UiCommandIds.HelpCheckForUpdates or
        UiCommandIds.HelpAboutStorageHub or
        // Transfer, Tools and Help, wired after 1.4 had declared them and left them dead.
        UiCommandIds.TransferStartQueue or
        UiCommandIds.TransferPauseAll or
        UiCommandIds.TransferResumeAll or
        UiCommandIds.TransferCancelSelected or
        UiCommandIds.ToolsSearch or
        UiCommandIds.ToolsChecksums or
        UiCommandIds.ToolsLogs or
        UiCommandIds.ToolsDiagnostics or
        UiCommandIds.HelpKeyboardShortcuts or
        UiCommandIds.HelpDocumentation or
        UiCommandIds.HelpReportIssue or
        // The View and Window menus of 2.6.
        UiCommandIds.ViewToolbar or
        UiCommandIds.ViewStatusBar or
        UiCommandIds.ViewTreeInAllPanes or
        UiCommandIds.ViewToolbarLabels or
        UiCommandIds.ViewLabelsUnderIcons or
        UiCommandIds.ViewLightTheme or
        UiCommandIds.ViewDarkTheme or
        UiCommandIds.ViewSystemTheme or
        UiCommandIds.ViewColorScheme or
        UiCommandIds.ViewZoomIn or
        UiCommandIds.ViewZoomOut or
        UiCommandIds.ViewResetZoom or
        UiCommandIds.ViewFullScreen or
        UiCommandIds.ViewResetPanelSizes or
        UiCommandIds.GoPreviousPane or
        UiCommandIds.WindowNewPane or
        UiCommandIds.WindowClosePane or
        UiCommandIds.WindowCloseOtherPanes or
        UiCommandIds.WindowSwapPanes or
        UiCommandIds.WindowEqualPaneSizes or
        UiCommandIds.WindowMaximizePane or
        UiCommandIds.WindowPaneLayout or
        UiCommandIds.WindowNextWorkspace or
        UiCommandIds.WindowPreviousWorkspace or
        UiCommandIds.WindowSaveAllWorkspaces or
        UiCommandIds.WindowCloseOtherWorkspaces or
        UiCommandIds.WindowCloseAllWorkspaces or
        UiCommandIds.WindowCloseAllWithoutSaving;

    internal static bool IsPaneCommand(UiCommandDefinition command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command.Menu is UiMenuId.Edit or UiMenuId.Go || command.Id == UiCommandIds.ViewRefresh;
    }

    internal static bool CanDispatch(UiCommandDefinition command, bool sshFocused, bool textFocused, bool hasPane) =>
        !sshFocused && !textFocused && (!IsPaneCommand(command) || hasPane);

    private static IReadOnlyList<UiCommandDefinition> Resolve(CommandStrings strings) =>
        [.. Specs.Select(spec => new UiCommandDefinition(
            spec.Id,
            spec.Menu,
            spec.Label(strings),
            spec.Description(strings),
            spec.Shortcut,
            spec.Glyph,
            spec.Tone))];
}
