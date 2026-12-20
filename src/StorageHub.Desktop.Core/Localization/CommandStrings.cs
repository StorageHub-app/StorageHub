using CodeLogic.Core.Localization;

namespace StorageHub.Desktop.Localization;

/// <summary>
/// The menu commands, as the user reads them.
/// </summary>
/// <remarks>
/// Flat string properties only, and no property may be named <c>Culture</c>: the localization
/// merge is top-level, so a nested value would replace a whole subtree instead of falling back
/// key by key, and <c>Culture</c> is already taken by the base class.
///
/// The English text here is the source; the en-US file on disk is generated from it.
/// </remarks>
[LocalizationSection("commands")]
internal sealed class CommandStrings : LocalizationModelBase
{
    public string WorkspaceNewWorkspace { get; set; } = "New Workspace...";

    public string WorkspaceNewWorkspaceDescription { get; set; } = "Choose a one- to four-pane workspace.";

    public string WorkspaceOpenWorkspace { get; set; } = "Open Workspace...";

    public string WorkspaceOpenWorkspaceDescription { get; set; } = "Open a saved StorageHub workspace file.";

    public string WorkspaceSaveWorkspace { get; set; } = "Save Workspace";

    public string WorkspaceSaveWorkspaceDescription { get; set; } = "Save the active workspace.";

    public string WorkspaceSaveWorkspaceAs { get; set; } = "Save Workspace As...";

    public string WorkspaceSaveWorkspaceAsDescription { get; set; } = "Save the active workspace to a new file.";

    public string WorkspaceRenameWorkspace { get; set; } = "Rename Workspace...";

    public string WorkspaceRenameWorkspaceDescription { get; set; } = "Rename the active workspace tab.";

    public string WorkspaceCloseWorkspace { get; set; } = "Close Workspace";

    public string WorkspaceCloseWorkspaceDescription { get; set; } = "Close the active workspace tab.";

    public string WorkspaceExit { get; set; } = "Exit";

    public string WorkspaceExitDescription { get; set; } = "Close StorageHub.";

    public string EditNewFolder { get; set; } = "New Folder...";

    public string EditNewFolderDescription { get; set; } = "Create a folder in the active pane.";

    public string EditNewEmptyFile { get; set; } = "New Empty File...";

    public string EditNewEmptyFileDescription { get; set; } = "Create an empty file in the active pane.";

    public string EditCut { get; set; } = "Cut";

    public string EditCutDescription { get; set; } = "Stage selected files for moving to another pane.";

    public string EditCopy { get; set; } = "Copy";

    public string EditCopyDescription { get; set; } = "Stage selected files for copying to another pane.";

    public string EditPaste { get; set; } = "Paste";

    public string EditPasteDescription { get; set; } = "Enqueue the staged operation in this pane.";

    public string EditRename { get; set; } = "Rename";

    public string EditRenameDescription { get; set; } = "Rename the focused item.";

    public string EditBatchRename { get; set; } = "Batch Rename...";

    public string EditBatchRenameDescription { get; set; } = "Preview and rename several selected items.";

    public string EditDelete { get; set; } = "Delete";

    public string EditDeleteDescription { get; set; } = "Review and delete the selected items.";

    public string EditSelectAll { get; set; } = "Select All";

    public string EditSelectAllDescription { get; set; } = "Select every visible item.";

    public string EditInvertSelection { get; set; } = "Invert Selection";

    public string EditInvertSelectionDescription { get; set; } = "Invert the visible selection in the active pane.";

    public string EditProperties { get; set; } = "Properties...";

    public string EditPropertiesDescription { get; set; } =
        "Show the permissions, owner and times of one item on a saved connection, change its permissions or modified time where the connection allows, and see a file's versions, metadata and tags.";

    public string ViewRefresh { get; set; } = "Refresh";

    public string ViewRefreshDescription { get; set; } = "Refresh the focused pane.";

    public string ViewConnectionsPanel { get; set; } = "Connections Panel";

    public string ViewConnectionsPanelDescription { get; set; } = "Show or hide the saved-connections panel.";

    public string ViewMoveConnectionsPanel { get; set; } = "Move Connections Panel";

    public string ViewMoveConnectionsPanelDescription { get; set; } = "Dock the connections panel to the other side of the window.";

    public string ViewDirectoryTree { get; set; } = "Directory Tree";

    public string ViewDirectoryTreeDescription { get; set; } = "Show or hide the directory tree beside the file list.";

    public string ViewTransferQueue { get; set; } = "Transfer Queue";

    public string ViewTransferQueueDescription { get; set; } = "Show or hide the transfer queue.";

    public string ViewSessionLog { get; set; } = "Session Log";

    public string ViewSessionLogDescription { get; set; } = "Show or hide the session activity log.";

    public string ViewHiddenFiles { get; set; } = "Hidden Files";

    public string ViewHiddenFilesDescription { get; set; } = "Show or hide items the provider marks as hidden.";

    public string ViewTheme { get; set; } = "Theme";

    public string ViewThemeDescription { get; set; } = "Switch between the light, dark, and system appearances.";

    public string GoBack { get; set; } = "Back";

    public string GoBackDescription { get; set; } = "Return to the previous location.";

    public string GoForward { get; set; } = "Forward";

    public string GoForwardDescription { get; set; } = "Move to the next location in history.";

    public string GoUp { get; set; } = "Up";

    public string GoUpDescription { get; set; } = "Open the parent location.";

    public string GoFocusAddress { get; set; } = "Focus Address";

    public string GoFocusAddressDescription { get; set; } = "Select the active pane's address.";

    public string GoNextPane { get; set; } = "Next Pane";

    public string GoNextPaneDescription { get; set; } = "Focus the next pane in the workspace.";

    public string GoHome { get; set; } = "Home";

    public string GoHomeDescription { get; set; } = "Open the pane's home location.";

    public string GoHistory { get; set; } = "History";

    public string GoHistoryDescription { get; set; } = "Reopen a location visited in this session.";

    public string GoFavorites { get; set; } = "Favorites";

    public string GoFavoritesDescription { get; set; } = "Open a connection you marked as a favorite.";

    public string ConnectionsNewConnection { get; set; } = "New Connection...";

    public string ConnectionsNewConnectionDescription { get; set; } = "Create a saved connection.";

    public string ConnectionsKeyStore { get; set; } = "Key Store...";

    public string ConnectionsKeyStoreDescription { get; set; } = "Import and manage the certificates and private keys shared by saved connections.";

    public string ConnectionsQuickConnect { get; set; } = "Quick Connect...";

    public string ConnectionsQuickConnectDescription { get; set; } = "Find a saved connection by name and open it in the active pane.";

    public string ConnectionsReconnect { get; set; } = "Reconnect";

    public string ConnectionsReconnectDescription { get; set; } = "Reopen the active pane's connection.";

    public string ConnectionsDisconnect { get; set; } = "Disconnect";

    public string ConnectionsDisconnectDescription { get; set; } = "Close the active pane's connection.";

    public string ConnectionsTestConnection { get; set; } = "Test Connection";

    public string ConnectionsTestConnectionDescription { get; set; } = "Check that the selected profile can reach its endpoint.";

    public string ConnectionsFtpConsole { get; set; } = "FTP Command Console...";

    public string ConnectionsFtpConsoleDescription { get; set; } =
        "Send raw commands to the active pane's FTP or FTPS server and read its replies.";

    public string TransferStartQueue { get; set; } = "Start Queue";

    public string TransferStartQueueDescription { get; set; } = "Start queued transfers.";

    public string TransferPauseAll { get; set; } = "Pause All";

    public string TransferPauseAllDescription { get; set; } = "Pause active transfers at safe checkpoints.";

    public string TransferResumeAll { get; set; } = "Resume All";

    public string TransferResumeAllDescription { get; set; } = "Resume every paused transfer.";

    public string TransferCancelSelected { get; set; } = "Cancel Selected";

    public string TransferCancelSelectedDescription { get; set; } = "Cancel the selected transfers at their next safe checkpoint.";

    public string TransferSpeedLimits { get; set; } = "Speed Limits...";

    public string TransferSpeedLimitsDescription { get; set; } = "Cap the bandwidth StorageHub transfers use.";

    public string SyncComparePanes { get; set; } = "Compare Panes...";

    public string SyncComparePanesDescription { get; set; } = "Compare the visible source and destination.";

    public string SyncReviewRun { get; set; } = "Run History & Review";

    public string SyncReviewRunDescription { get; set; } = "Synchronization run history and review.";

    public string SyncSyncProfiles { get; set; } = "Sync Profiles...";

    public string SyncSyncProfilesDescription { get; set; } = "Create and edit saved synchronization tasks.";

    public string SyncSchedules { get; set; } = "Schedules...";

    public string SyncSchedulesDescription { get; set; } = "Manage durable review-only or safety-gated automatic synchronization schedules.";

    public string ToolsSearch { get; set; } = "Search...";

    public string ToolsSearchDescription { get; set; } = "Search within the focused endpoint.";

    public string ToolsBackgroundAgent { get; set; } = "Background Agent...";

    public string ToolsBackgroundAgentDescription { get; set; } = "Check whether the background agent is running and start, stop, or restart it.";

    public string ToolsCleanUpLeftovers { get; set; } = "Clean Up Leftover Files...";

    public string ToolsCleanUpLeftoversDescription { get; set; } =
        "Find the working files interrupted transfers and the external editor left behind, and remove the ones you choose.";

    public string ToolsChecksums { get; set; } = "Checksums...";

    public string ToolsChecksumsDescription { get; set; } = "Compute and compare content hashes for the selected items.";

    public string ToolsSettings { get; set; } = "Settings...";

    public string ToolsSettingsDescription { get; set; } = "Configure StorageHub behavior, connection trust, and updates.";

    public string ToolsExportSettings { get; set; } = "Export Settings...";

    public string ToolsExportSettingsDescription { get; set; } = "Write your settings, connections, and sync tasks to a file, optionally password protected.";

    public string ToolsImportSettings { get; set; } = "Import Settings...";

    public string ToolsImportSettingsDescription { get; set; } = "Review a settings file and choose what to bring in.";

    public string ToolsLogs { get; set; } = "Logs";

    public string ToolsLogsDescription { get; set; } = "Open the StorageHub log directory.";

    public string ToolsDiagnostics { get; set; } = "Diagnostics...";

    public string ToolsDiagnosticsDescription { get; set; } = "Collect a support bundle describing this installation.";

    public string HelpCheckForUpdates { get; set; } = "Check for Updates...";

    public string HelpCheckForUpdatesDescription { get; set; } = "Check the official StorageHub GitHub releases for an update.";

    public string HelpKeyboardShortcuts { get; set; } = "Keyboard Shortcuts...";

    public string HelpKeyboardShortcutsDescription { get; set; } = "Show and rebind the StorageHub keyboard shortcuts.";

    public string HelpDocumentation { get; set; } = "Documentation";

    public string HelpDocumentationDescription { get; set; } = "Open the StorageHub documentation.";

    public string HelpReportIssue { get; set; } = "Report Issue";

    public string HelpReportIssueDescription { get; set; } = "Report a StorageHub defect.";

    public string HelpAboutStorageHub { get; set; } = "About StorageHub";

    public string HelpAboutStorageHubDescription { get; set; } = "Show StorageHub version and application information.";

    public string ViewToolbar { get; set; } = "Toolbar";

    public string ViewToolbarDescription { get; set; } = "Show or hide the toolbar.";

    public string ViewStatusBar { get; set; } = "Status Bar";

    public string ViewStatusBarDescription { get; set; } = "Show or hide the status bar at the foot of the window.";

    public string ViewTreeInAllPanes { get; set; } = "Directory Tree in All Panes";

    public string ViewTreeInAllPanesDescription { get; set; } = "Show or hide the folder tree in every pane of the workspace at once.";

    public string ViewToolbarLabels { get; set; } = "Toolbar Labels";

    public string ViewToolbarLabelsDescription { get; set; } = "Show each toolbar button's name beside its icon.";

    public string ViewLabelsUnderIcons { get; set; } = "Labels Under Icons";

    public string ViewLabelsUnderIconsDescription { get; set; } = "Show each toolbar button's name under its icon.";

    public string ViewLightTheme { get; set; } = "Light Theme";

    public string ViewLightThemeDescription { get; set; } = "Show StorageHub in light colors.";

    public string ViewDarkTheme { get; set; } = "Dark Theme";

    public string ViewDarkThemeDescription { get; set; } = "Show StorageHub in dark colors.";

    public string ViewSystemTheme { get; set; } = "System Theme";

    public string ViewSystemThemeDescription { get; set; } = "Follow the light or dark setting of the operating system.";

    public string ViewColorScheme { get; set; } = "Color Scheme";

    public string ViewColorSchemeDescription { get; set; } = "Choose a color scheme, or step to the next one.";

    public string ViewZoomIn { get; set; } = "Zoom In";

    public string ViewZoomInDescription { get; set; } = "Make everything in the window larger.";

    public string ViewZoomOut { get; set; } = "Zoom Out";

    public string ViewZoomOutDescription { get; set; } = "Make everything in the window smaller.";

    public string ViewResetZoom { get; set; } = "Reset Zoom";

    public string ViewResetZoomDescription { get; set; } = "Show the window at its normal size again.";

    public string ViewFullScreen { get; set; } = "Full Screen";

    public string ViewFullScreenDescription { get; set; } = "Fill the screen with the window, without its frame.";

    public string ViewResetPanelSizes { get; set; } = "Reset Panel Sizes";

    public string ViewResetPanelSizesDescription { get; set; } = "Put the connections panel and the transfer queue back to their usual sizes.";

    public string GoPreviousPane { get; set; } = "Previous Pane";

    public string GoPreviousPaneDescription { get; set; } = "Focus the previous pane in the workspace.";

    public string WindowNewPane { get; set; } = "New Pane";

    public string WindowNewPaneDescription { get; set; } = "Split the active pane, adding a new one beside it.";

    public string WindowClosePane { get; set; } = "Close Pane";

    public string WindowClosePaneDescription { get; set; } = "Close the active pane; the others take its room.";

    public string WindowCloseOtherPanes { get; set; } = "Close Other Panes";

    public string WindowCloseOtherPanesDescription { get; set; } = "Keep the active pane and close the rest.";

    public string WindowSwapPanes { get; set; } = "Swap Panes";

    public string WindowSwapPanesDescription { get; set; } = "Swap the active pane with the next one.";

    public string WindowEqualPaneSizes { get; set; } = "Equal Pane Sizes";

    public string WindowEqualPaneSizesDescription { get; set; } = "Give the panes on either side of every divider the same room.";

    public string WindowMaximizePane { get; set; } = "Maximize Pane";

    public string WindowMaximizePaneDescription { get; set; } = "Show only the active pane, until this is turned off again.";

    public string WindowPaneLayout { get; set; } = "Pane Layout";

    public string WindowPaneLayoutDescription { get; set; } = "Choose how the panes are arranged, or step to the next arrangement.";

    public string WindowNextWorkspace { get; set; } = "Next Workspace";

    public string WindowNextWorkspaceDescription { get; set; } = "Show the tab to the right.";

    public string WindowPreviousWorkspace { get; set; } = "Previous Workspace";

    public string WindowPreviousWorkspaceDescription { get; set; } = "Show the tab to the left.";

    public string WindowSaveAllWorkspaces { get; set; } = "Save All Workspaces";

    public string WindowSaveAllWorkspacesDescription { get; set; } = "Save every workspace that has unsaved changes.";

    public string WindowCloseOtherWorkspaces { get; set; } = "Close Other Workspaces";

    public string WindowCloseOtherWorkspacesDescription { get; set; } = "Close every workspace but the one showing, asking about unsaved changes.";

    public string WindowCloseAllWorkspaces { get; set; } = "Close All Workspaces";

    public string WindowCloseAllWorkspacesDescription { get; set; } = "Close every workspace, asking about unsaved changes.";

    public string WindowCloseAllWithoutSaving { get; set; } = "Close All Without Saving";

    public string WindowCloseAllWithoutSavingDescription { get; set; } = "Close every workspace and discard its unsaved changes.";
}
