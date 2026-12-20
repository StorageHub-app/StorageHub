using Avalonia.Input;
using System.Text.Json;
using StorageHub.Contracts.Ipc;
using StorageHub.Desktop.Localization;

namespace StorageHub.Desktop;

public enum DesktopAppearance
{
    Light = 1,
    Dark = 2,
    System = 3
}

public enum SshHostKeyDiscoveryMode
{
    Manual = 1,
    AskBeforeFetching = 2,
    Automatic = 3
}

public enum WorkspaceLayout
{
    SideBySide = 1,
    TopAndBottom = 2
}

/// <summary>Which side of the shell the saved-connections panel is docked to.</summary>
public enum ConnectionsPanelSide
{
    Left = 1,
    Right = 2
}

/// <summary>How the connections panel's groups are drawn when StorageHub starts.</summary>
public enum ConnectionGroupsAtStartup
{
    /// <summary>Every group open, as the panel always opened before there was a choice.</summary>
    Expanded = 1,
    /// <summary>Each group open or closed as it was left.</summary>
    Remember = 2,
    /// <summary>Every group closed.</summary>
    Collapsed = 3
}

internal sealed record SshTerminalPreferences(
    string TerminalName = "xterm-256color",
    string? StartupCommand = null,
    int KeepAliveSeconds = 30,
    string FontFamily = "Cascadia Mono",
    float FontSize = 10F,
    int ScrollbackLines = 2_000,
    int RefreshIntervalMilliseconds = 60,
    bool RenderBoldText = true)
{
    internal const int MaximumStartupCommandLength = 512;
    internal const int MaximumFontFamilyLength = 128;
    internal static SshTerminalPreferences Defaults { get; } = new();

    internal static SshTerminalPreferences Resolve(SshTerminalPreferences? value)
    {
        value ??= Defaults;
        var terminalName = IsTerminalName(value.TerminalName)
            ? value.TerminalName.Trim()
            : Defaults.TerminalName;
        var startupCommand = string.IsNullOrWhiteSpace(value.StartupCommand)
            ? null
            : IsStartupCommand(value.StartupCommand)
                ? value.StartupCommand.Trim()
                : null;
        var fontFamily = IsFontFamily(value.FontFamily)
            ? value.FontFamily.Trim()
            : Defaults.FontFamily;
        return new SshTerminalPreferences(
            terminalName,
            startupCommand,
            value.KeepAliveSeconds is >= 0 and <= 3_600
                ? value.KeepAliveSeconds : Defaults.KeepAliveSeconds,
            fontFamily,
            float.IsFinite(value.FontSize) && value.FontSize is >= 6F and <= 32F
                ? value.FontSize : Defaults.FontSize,
            value.ScrollbackLines is >= 100 and <= 20_000
                ? value.ScrollbackLines : Defaults.ScrollbackLines,
            value.RefreshIntervalMilliseconds is >= 16 and <= 500
                ? value.RefreshIntervalMilliseconds : Defaults.RefreshIntervalMilliseconds,
            value.RenderBoldText);
    }

    private static bool IsTerminalName(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= SshTerminalIpcContract.MaximumTerminalNameLength &&
        !value.Any(static character => char.IsControl(character) || char.IsWhiteSpace(character));

    private static bool IsStartupCommand(string value) =>
        value.Length <= MaximumStartupCommandLength &&
        !value.Any(char.IsControl);

    private static bool IsFontFamily(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= MaximumFontFamilyLength &&
        !value.Any(char.IsControl);
}

internal sealed record DesktopUpdatePreferences(
    bool CheckAutomatically = true,
    bool DownloadAutomatically = true,
    bool RestartAutomatically = false,
    bool IncludePrereleases = true,
    SshHostKeyDiscoveryMode SshHostKeyDiscovery = SshHostKeyDiscoveryMode.AskBeforeFetching,
    string? ExternalEditorPath = null,
    int MaximumEditableFileBytes = EditableFileIpcContract.MaximumContentBytes,
    bool AdaptiveConcurrency = true,
    int MinimumConcurrency = 1,
    int MaximumTransferConcurrency = 4,
    int PerConnectionConcurrency = 2,
    int MaximumSyncConcurrency = 2,
    DesktopAppearance Appearance = DesktopAppearance.System,
    bool WarnBeforeUnsafeExternalEdit = true,
    IReadOnlyDictionary<string, string>? ConnectionDefaults = null,
    WorkspaceLayout DefaultWorkspaceLayout = WorkspaceLayout.SideBySide,
    SshTerminalPreferences? SshTerminal = null,
    bool ReconnectRemotePanesAutomatically = true,
    bool ConfirmBeforeClearingTransferHistory = true,
    bool ConfirmBeforeDeletingItems = true,
    IReadOnlyDictionary<string, KeyGesture?>? Shortcuts = null,
    IReadOnlyList<WorkspaceShortcutEntry>? PinnedWorkspaces = null,
    IReadOnlyList<WorkspaceShortcutEntry>? RecentWorkspaces = null,
    /// <summary>
    /// Panes to give a new workspace without asking. Null means ask each time, which is how new
    /// workspaces have always behaved and what Settings calls "Ask every time".
    /// </summary>
    int? DefaultWorkspacePaneCount = null,
    /// <summary>
    /// Width in pixels of the connections panel, measured on whichever side it is docked to rather
    /// than as a splitter position, so moving it across keeps its size.
    /// </summary>
    int ConnectionsPanelWidth = 300,
    bool ConnectionsPanelVisible = true,
    ConnectionsPanelSide ConnectionsPanelSide = ConnectionsPanelSide.Left,
    /// <summary>
    /// Which language the shell speaks: <c>auto</c> to follow Windows, or a shipped culture name.
    /// Never persisted by the legacy store, so an upgraded installation starts on auto.
    /// </summary>
    string Language = DesktopCulture.AutomaticLanguage,
    /// <summary>
    /// Whether a favourite is also listed under its own folder rather than only under Favourites.
    /// On by default: a favourite that vanishes from its folder is confusing when the folder is
    /// how you think about it, but with many folders the repetition adds up, so it can be turned
    /// off. Last in the list so adding it left every existing positional construction alone.
    /// </summary>
    bool ShowFavoritesInTheirFolders = true,
    /// <summary>
    /// Icons chosen for connection folders, keyed by the sidebar's group key ("storage/Team").
    /// Folders are derived from each connection's FolderPath rather than stored anywhere, so
    /// unlike a connection's own icon there is no profile to hang this on.
    /// </summary>
    IReadOnlyDictionary<string, string>? FolderIcons = null,
    /// <summary>
    /// How the connections panel is organised: groups somebody made, in the order they put them,
    /// each holding connection ids. Null means nothing has been arranged, and the panel groups by
    /// each connection's folder path -- which is what organised the sidebar before groups existed,
    /// so an upgraded installation reappears the way it was left.
    /// </summary>
    IReadOnlyList<ConnectionGroupEntry>? ConnectionGroups = null,
    /// <summary>
    /// The main toolbar's buttons, as command ids with "|" for a divider. Null means nothing was
    /// customised and the default preset is shown; an empty list means the same, because somebody
    /// who removes every button should get the toolbar back rather than lose the route to Settings
    /// that would let them undo it.
    /// </summary>
    IReadOnlyList<string>? ToolbarItems = null,
    /// <summary>
    /// Whether toolbar buttons show their label. Icons only is how the toolbar has always looked,
    /// so it stays the default.
    /// </summary>
    ToolbarLabelStyle ToolbarLabels = ToolbarLabelStyle.IconsOnly,
    /// <summary>
    /// The colour scheme's id, or null to follow <see cref="Appearance"/> with the house schemes.
    /// </summary>
    /// <remarks>
    /// Null rather than "storagehub-dark" so an installation that has never opened Settings keeps
    /// following the system, which is what it did before schemes existed.
    /// </remarks>
    string? ColorScheme = null,
    /// <summary>
    /// The speed limit shared by everything StorageHub uploads, in bytes per second; null is no
    /// limit. The agent reads it when it starts. Last in the list, as every addition to this
    /// record has to be.
    /// </summary>
    long? TotalUploadBytesPerSecond = null,
    /// <summary>The same for downloads.</summary>
    long? TotalDownloadBytesPerSecond = null,
    /// <summary>
    /// The zone a new schedule starts on, as this machine names it; null follows the operating
    /// system, read again each time. Existing schedules keep their own zone, and the times shown
    /// everywhere else follow the system whatever this says.
    /// </summary>
    string? NewScheduleTimeZone = null,
    /// <summary>
    /// What a transfer does with a file already at its destination; null asks, at the first such
    /// file of each transfer. Resume is the one that continues what an interrupted attempt staged.
    /// </summary>
    TransferConflictChoice? TransferConflictDefault = null,
    /// <summary>
    /// Whether a pane reads its folder again by itself when it changes: watched on this computer,
    /// read again every <see cref="RemoteRefreshSeconds"/> on a connection. Off by default, as
    /// every pane before it was.
    /// </summary>
    bool AutoRefreshFolders = false,
    /// <summary>How often a connection's folder is read again when it refreshes by itself.</summary>
    int RemoteRefreshSeconds = FolderAutoRefreshSettings.DefaultRemoteSeconds,
    /// <summary>
    /// Whether the transfer queue is shown under the workspaces, as View > Transfer Queue left it.
    /// Window layout, like the connections panel's, so it stays on the machine it was set on.
    /// </summary>
    bool TransferQueueVisible = true,
    /// <summary>
    /// Whether panes list what is hidden -- a name starting with a dot, a file this computer marks
    /// hidden -- as View > Hidden Files left it. On by default, because every pane listed them
    /// before there was a way not to.
    /// </summary>
    bool ShowHiddenFiles = true,
    /// <summary>
    /// Whether the connections panel leaves out a group with nothing in it: Favorites, a group
    /// somebody made, Ungrouped. Off by default, so the panel always shows every group.
    /// </summary>
    bool HideEmptyGroups = false,
    /// <summary>
    /// Whether a pane's folder tree reads the folders below the one it is showing, a few levels
    /// down, so they can be opened without visiting each first. On by default; off keeps the tree
    /// to what the pane has listed, which costs no request of its own.
    /// </summary>
    bool ScanSubfolders = true,
    /// <summary>
    /// How the connections panel's groups open when StorageHub starts: all open, as they were
    /// left, or all closed. All open by default, as they always opened before.
    /// </summary>
    ConnectionGroupsAtStartup ConnectionGroupsAtStartup = ConnectionGroupsAtStartup.Expanded,
    /// <summary>
    /// The groups closed when the panel was last used, by id, Ungrouped as <see cref="Guid.Empty"/>,
    /// for <see cref="ConnectionGroupsAtStartup.Remember"/>. Window layout, like the panel's width,
    /// so it stays on the machine it was left on.
    /// </summary>
    IReadOnlyList<Guid>? CollapsedConnectionGroups = null,
    /// <summary>Whether Favorites was closed, kept apart because it is nobody's group and has no id.</summary>
    bool FavoritesCollapsed = false,
    /// <summary>
    /// Whether replacing and moving are held to a version or entity tag captured for both files,
    /// which refuses them on SFTP, FTP and This PC sources. Off by default: a transfer replaces or
    /// moves whatever the person agreed to, as FileZilla does.
    /// </summary>
    bool StrictTransferSafety = false,
    /// <summary>
    /// Whether every transfer first lists what it will create, replace, skip and rename. Off by
    /// default; the review dialog's Preview changes button shows the list for one transfer.
    /// </summary>
    bool PreviewTransferChanges = false,
    IReadOnlyDictionary<string, string>? FileTypeEditors = null,
    /// <summary>
    /// A fixed number of transfers chosen in the queue toolbar, 1 to 64, or null for Auto, which
    /// follows the concurrency above. Set, it is the total and the limit on each connection alike.
    /// Machine-local, like the queue's own visibility, so it is not exported.
    /// </summary>
    int? TransferConcurrencyOverride = null,
    /// <summary>Whether the toolbar is shown, as View > Toolbar left it. Window layout, kept on the machine.</summary>
    bool ToolbarVisible = true,
    /// <summary>Whether the status bar is shown, as View > Status Bar left it.</summary>
    bool StatusBarVisible = true,
    /// <summary>
    /// How large the main window draws everything, in percent, as View > Zoom In and Zoom Out left
    /// it: 100 is as designed, between <see cref="MinimumZoomPercent"/> and
    /// <see cref="MaximumZoomPercent"/>, on top of the display's own scaling.
    /// </summary>
    int InterfaceZoomPercent = 100)
{
    /// <summary>The auto-refresh settings as a pane follows them, the interval within its bounds.</summary>
    internal FolderAutoRefreshSettings FolderAutoRefresh =>
        FolderAutoRefreshSettings.From(AutoRefreshFolders, RemoteRefreshSeconds);

    /// <summary>16 GiB/s: far past any link, and small enough that KiB * 1024 cannot overflow.</summary>
    internal const long MaximumSpeedLimitBytesPerSecond = 16L * 1024 * 1024 * 1024;

    /// <summary>A stored limit the agent can use, or null for none.</summary>
    internal static long? ValidSpeedLimit(long? bytesPerSecond) =>
        bytesPerSecond is > 0 and <= MaximumSpeedLimitBytesPerSecond ? bytesPerSecond : null;

    /// <summary>An override the agent can use, or null for none.</summary>
    internal static int? ValidConcurrencyOverride(int? count) =>
        count is >= 1 and <= AgentLiveSettingsLimits.MaximumConcurrencyOverride ? count : null;

    /// <summary>
    /// What of these preferences the agent runs by, as it takes them while running. It reads the
    /// same values from the settings file as it starts.
    /// </summary>
    internal AgentLiveSettings ToAgentLiveSettings() => new(
        AdaptiveConcurrency,
        MinimumConcurrency,
        MaximumTransferConcurrency,
        PerConnectionConcurrency,
        MaximumSyncConcurrency,
        TransferConcurrencyOverride,
        TotalUploadBytesPerSecond,
        TotalDownloadBytesPerSecond);

    /// <summary>
    /// Whether going from these preferences to <paramref name="next"/> changes anything the agent
    /// runs by, which the desktop then sends it; anything else the desktop applies by itself.
    /// </summary>
    internal bool ChangesWhatTheAgentReads(DesktopUpdatePreferences next)
    {
        ArgumentNullException.ThrowIfNull(next);
        return ToAgentLiveSettings() != next.ToAgentLiveSettings();
    }

    /// <summary>Kept in step with the <c>ConnectionsPanelWidth</c> parameter default above.</summary>
    internal const int DefaultConnectionsPanelWidth = 300;
    internal const int MinimumConnectionsPanelWidth = 220;
    internal const int MaximumConnectionsPanelWidth = 640;

    /// <summary>The zoom steps View > Zoom In and Zoom Out move through, in percent.</summary>
    internal static IReadOnlyList<int> ZoomSteps { get; } = [70, 80, 90, 100, 110, 125, 150, 175, 200];

    internal const int MinimumZoomPercent = 70;
    internal const int MaximumZoomPercent = 200;

    /// <summary>A zoom the window can use: inside the steps' range, or 100.</summary>
    internal static int ValidZoom(int percent) =>
        percent is >= MinimumZoomPercent and <= MaximumZoomPercent ? percent : 100;

    public static DesktopUpdatePreferences Defaults { get; } = new();
}
