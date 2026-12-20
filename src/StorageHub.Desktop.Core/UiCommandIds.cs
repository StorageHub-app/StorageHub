namespace StorageHub.Desktop;

/// <summary>
/// The stable identity of every menu command.
/// </summary>
/// <remarks>
/// These strings are persisted: a user's rebound shortcuts are stored against them in the desktop
/// settings file. They were previously derived at runtime from the English menu and label, which
/// is what made the labels untranslatable — renaming a command silently orphaned its shortcut.
///
/// So the values are frozen exactly as that derivation produced them, quirks and all: only a
/// literal three-dot ellipsis is stripped, it is stripped before spaces become hyphens, and an
/// ampersand survives. They were generated from the old derivation rather than retyped, and
/// <c>UiCommandCatalogTests</c> re-derives them from a frozen table of the original English labels
/// to keep it that way. Do not tidy a value here to match a label; add a new id instead.
/// </remarks>
internal static class UiCommandIds
{
    internal const string WorkspaceNewWorkspace = "workspace.new-workspace";
    internal const string WorkspaceOpenWorkspace = "workspace.open-workspace";
    internal const string WorkspaceSaveWorkspace = "workspace.save-workspace";
    internal const string WorkspaceSaveWorkspaceAs = "workspace.save-workspace-as";
    internal const string WorkspaceRenameWorkspace = "workspace.rename-workspace";
    internal const string WorkspaceCloseWorkspace = "workspace.close-workspace";
    internal const string WorkspaceExit = "workspace.exit";
    internal const string EditNewFolder = "edit.new-folder";
    internal const string EditNewEmptyFile = "edit.new-empty-file";
    internal const string EditCut = "edit.cut";
    internal const string EditCopy = "edit.copy";
    internal const string EditPaste = "edit.paste";
    internal const string EditRename = "edit.rename";
    internal const string EditBatchRename = "edit.batch-rename";
    internal const string EditDelete = "edit.delete";
    internal const string EditSelectAll = "edit.select-all";
    internal const string EditInvertSelection = "edit.invert-selection";
    internal const string EditProperties = "edit.properties";
    internal const string ViewRefresh = "view.refresh";
    internal const string ViewConnectionsPanel = "view.connections-panel";
    internal const string ViewMoveConnectionsPanel = "view.move-connections-panel";
    internal const string ViewDirectoryTree = "view.directory-tree";
    internal const string ViewTransferQueue = "view.transfer-queue";
    internal const string ViewSessionLog = "view.session-log";
    internal const string ViewHiddenFiles = "view.hidden-files";
    internal const string ViewTheme = "view.theme";
    internal const string GoBack = "go.back";
    internal const string GoForward = "go.forward";
    internal const string GoUp = "go.up";
    internal const string GoFocusAddress = "go.focus-address";
    internal const string GoNextPane = "go.next-pane";
    internal const string GoHome = "go.home";
    internal const string GoHistory = "go.history";
    internal const string GoFavorites = "go.favorites";
    internal const string ConnectionsNewConnection = "connections.new-connection";
    internal const string ConnectionsKeyStore = "connections.key-store";
    internal const string ConnectionsQuickConnect = "connections.quick-connect";
    internal const string ConnectionsReconnect = "connections.reconnect";
    internal const string ConnectionsDisconnect = "connections.disconnect";
    internal const string ConnectionsTestConnection = "connections.test-connection";
    internal const string ConnectionsFtpConsole = "connections.ftp-console";
    internal const string TransferStartQueue = "transfer.start-queue";
    internal const string TransferPauseAll = "transfer.pause-all";
    internal const string TransferResumeAll = "transfer.resume-all";
    internal const string TransferCancelSelected = "transfer.cancel-selected";
    internal const string TransferSpeedLimits = "transfer.speed-limits";
    internal const string SyncComparePanes = "sync.compare-panes";
    internal const string SyncReviewRun = "sync.review-&-run";
    internal const string SyncSyncProfiles = "sync.sync-profiles";
    internal const string SyncSchedules = "sync.schedules";
    internal const string ToolsSearch = "tools.search";
    internal const string ToolsBackgroundAgent = "tools.background-agent";
    internal const string ToolsCleanUpLeftovers = "tools.clean-up-leftover-files";
    internal const string ToolsChecksums = "tools.checksums";
    internal const string ToolsSettings = "tools.settings";
    internal const string ToolsExportSettings = "tools.export-settings";
    internal const string ToolsImportSettings = "tools.import-settings";
    internal const string ToolsLogs = "tools.logs";
    internal const string ToolsDiagnostics = "tools.diagnostics";
    internal const string HelpCheckForUpdates = "help.check-for-updates";
    internal const string HelpKeyboardShortcuts = "help.keyboard-shortcuts";
    internal const string HelpDocumentation = "help.documentation";
    internal const string HelpReportIssue = "help.report-issue";
    internal const string HelpAboutStorageHub = "help.about-storagehub";

    // The View and Window menus of 2.6.
    internal const string ViewToolbar = "view.toolbar";
    internal const string ViewStatusBar = "view.status-bar";
    internal const string ViewTreeInAllPanes = "view.directory-tree-in-all-panes";
    internal const string ViewToolbarLabels = "view.toolbar-labels";
    internal const string ViewLabelsUnderIcons = "view.labels-under-icons";
    internal const string ViewLightTheme = "view.light-theme";
    internal const string ViewDarkTheme = "view.dark-theme";
    internal const string ViewSystemTheme = "view.system-theme";
    internal const string ViewColorScheme = "view.color-scheme";
    internal const string ViewZoomIn = "view.zoom-in";
    internal const string ViewZoomOut = "view.zoom-out";
    internal const string ViewResetZoom = "view.reset-zoom";
    internal const string ViewFullScreen = "view.full-screen";
    internal const string ViewResetPanelSizes = "view.reset-panel-sizes";
    internal const string GoPreviousPane = "go.previous-pane";
    internal const string WindowNewPane = "window.new-pane";
    internal const string WindowClosePane = "window.close-pane";
    internal const string WindowCloseOtherPanes = "window.close-other-panes";
    internal const string WindowSwapPanes = "window.swap-panes";
    internal const string WindowEqualPaneSizes = "window.equal-pane-sizes";
    internal const string WindowMaximizePane = "window.maximize-pane";
    internal const string WindowPaneLayout = "window.pane-layout";
    internal const string WindowNextWorkspace = "window.next-workspace";
    internal const string WindowPreviousWorkspace = "window.previous-workspace";
    internal const string WindowSaveAllWorkspaces = "window.save-all-workspaces";
    internal const string WindowCloseOtherWorkspaces = "window.close-other-workspaces";
    internal const string WindowCloseAllWorkspaces = "window.close-all-workspaces";
    internal const string WindowCloseAllWithoutSaving = "window.close-all-without-saving";
}
