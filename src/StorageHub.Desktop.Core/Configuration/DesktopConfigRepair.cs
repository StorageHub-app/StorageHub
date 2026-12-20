using StorageHub.Desktop.Localization;
using StorageHub.Contracts.Ipc;
using StorageHub.Desktop.Themes;

namespace StorageHub.Desktop.Configuration;

/// <summary>
/// The bounds every desktop setting has to satisfy, and the repair that brings an out-of-range one
/// back inside them.
/// </summary>
/// <remarks>
/// <para>
/// This is where validation lives now that the config models cannot carry DataAnnotations -- see
/// <see cref="DesktopConfig"/> for why. <see cref="Repair"/> clamps and never throws, because it
/// runs on a file a user may have hand-edited and a bad number there must not stop the
/// application starting. <see cref="Validate"/> rejects and is what the Settings window and the
/// settings importer call, because at those two points there is someone to tell.
/// </para>
/// <para>
/// Both read the same constants, so a value the dialog refuses to save is never one the loader
/// would have quietly accepted.
/// </para>
/// </remarks>
internal static class DesktopConfigRepair
{
    /// <summary>
    /// Whether <see cref="Repair"/> actually changed anything.
    /// </summary>
    /// <remarks>
    /// Not <c>repaired != loaded</c>. <see cref="DesktopUpdatePreferences"/> is a record holding
    /// four collections, and record equality compares members with
    /// <c>EqualityComparer&lt;T&gt;.Default</c> — reference equality for a dictionary or a list.
    /// Repair rebuilds all four unconditionally, so any settings file with shortcuts, connection
    /// defaults or a recent workspace reported itself repaired on every launch with no value
    /// having changed, and the startup warning became something to ignore.
    ///
    /// The scalars are still compared by record equality, with the collections held aside so they
    /// cannot drag the result to "different" on identity alone.
    /// </remarks>
    internal static bool ChangedAnything(
        DesktopUpdatePreferences loaded,
        DesktopUpdatePreferences repaired)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        ArgumentNullException.ThrowIfNull(repaired);

        if (WithoutCollections(loaded) != WithoutCollections(repaired))
        {
            return true;
        }

        return !SameDictionary(loaded.ConnectionDefaults, repaired.ConnectionDefaults) ||
            !SameDictionary(loaded.FileTypeEditors is { Count: > 0 } ? loaded.FileTypeEditors : null, repaired.FileTypeEditors) ||
            !SameDictionary(loaded.Shortcuts, repaired.Shortcuts) ||
            !SameList(loaded.PinnedWorkspaces, repaired.PinnedWorkspaces) ||
            !SameList(loaded.RecentWorkspaces, repaired.RecentWorkspaces);
    }

    private static DesktopUpdatePreferences WithoutCollections(DesktopUpdatePreferences preferences) =>
        preferences with
        {
            ConnectionDefaults = null,
            FileTypeEditors = null,
            Shortcuts = null,
            PinnedWorkspaces = null,
            RecentWorkspaces = null
        };

    private static bool SameDictionary<TValue>(
        IReadOnlyDictionary<string, TValue>? left,
        IReadOnlyDictionary<string, TValue>? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null || left.Count != right.Count)
        {
            return false;
        }

        foreach (var pair in left)
        {
            if (!right.TryGetValue(pair.Key, out var value) ||
                !EqualityComparer<TValue>.Default.Equals(pair.Value, value))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameList<T>(IReadOnlyList<T>? left, IReadOnlyList<T>? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        return left is not null && right is not null && left.SequenceEqual(right);
    }

    /// <summary>
    /// Brings every value inside its bounds, replacing anything unusable with its default.
    /// </summary>
    internal static DesktopUpdatePreferences Repair(DesktopUpdatePreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        var defaults = DesktopUpdatePreferences.Defaults;
        var concurrencyIsValid = ConcurrencyIsValid(preferences);

        return preferences with
        {
            SshHostKeyDiscovery = Enum.IsDefined(preferences.SshHostKeyDiscovery)
                ? preferences.SshHostKeyDiscovery
                : defaults.SshHostKeyDiscovery,
            ExternalEditorPath = IsValidEditorPath(preferences.ExternalEditorPath)
                ? preferences.ExternalEditorPath
                : null,
            FileTypeEditors = EditorAssociations.Normalize(preferences.FileTypeEditors) is { Count: > 0 } editors ? editors : null,
            MaximumEditableFileBytes =
                preferences.MaximumEditableFileBytes is >= 1 and <= EditableFileIpcContract.MaximumContentBytes
                    ? preferences.MaximumEditableFileBytes
                    : EditableFileIpcContract.MaximumContentBytes,
            AdaptiveConcurrency = concurrencyIsValid ? preferences.AdaptiveConcurrency : defaults.AdaptiveConcurrency,
            MinimumConcurrency = concurrencyIsValid ? preferences.MinimumConcurrency : defaults.MinimumConcurrency,
            MaximumTransferConcurrency = concurrencyIsValid
                ? preferences.MaximumTransferConcurrency
                : defaults.MaximumTransferConcurrency,
            PerConnectionConcurrency = concurrencyIsValid
                ? preferences.PerConnectionConcurrency
                : defaults.PerConnectionConcurrency,
            MaximumSyncConcurrency = concurrencyIsValid
                ? preferences.MaximumSyncConcurrency
                : defaults.MaximumSyncConcurrency,
            TotalUploadBytesPerSecond = DesktopUpdatePreferences.ValidSpeedLimit(preferences.TotalUploadBytesPerSecond),
            TotalDownloadBytesPerSecond = DesktopUpdatePreferences.ValidSpeedLimit(preferences.TotalDownloadBytesPerSecond),
            TransferConcurrencyOverride = DesktopUpdatePreferences.ValidConcurrencyOverride(preferences.TransferConcurrencyOverride),
            InterfaceZoomPercent = DesktopUpdatePreferences.ValidZoom(preferences.InterfaceZoomPercent),
            Appearance = Enum.IsDefined(preferences.Appearance) ? preferences.Appearance : DesktopAppearance.System,
            ConnectionDefaults = preferences.ConnectionDefaults is null
                ? null
                : ConnectionDefaultSettings.Normalize(preferences.ConnectionDefaults),
            DefaultWorkspaceLayout = Enum.IsDefined(preferences.DefaultWorkspaceLayout)
                ? preferences.DefaultWorkspaceLayout
                : WorkspaceLayout.SideBySide,
            SshTerminal = preferences.SshTerminal is null
                ? null
                : SshTerminalPreferences.Resolve(preferences.SshTerminal),
            Shortcuts = preferences.Shortcuts is null ? null : ShortcutBindings.Resolve(preferences.Shortcuts),
            PinnedWorkspaces = preferences.PinnedWorkspaces is null
                ? null
                : WorkspaceShortcutSettings.Resolve(preferences.PinnedWorkspaces, WorkspaceShortcutSettings.MaximumPinned),
            RecentWorkspaces = preferences.RecentWorkspaces is null
                ? null
                : WorkspaceShortcutSettings.Resolve(preferences.RecentWorkspaces, WorkspaceShortcutSettings.MaximumRecent),
            DefaultWorkspacePaneCount =
                preferences.DefaultWorkspacePaneCount is >= 1 and <= WorkspaceLayoutModel.MaximumPanes
                    ? preferences.DefaultWorkspacePaneCount
                    : null,
            ConnectionsPanelWidth = preferences.ConnectionsPanelWidth is
                >= DesktopUpdatePreferences.MinimumConnectionsPanelWidth and
                <= DesktopUpdatePreferences.MaximumConnectionsPanelWidth
                    ? preferences.ConnectionsPanelWidth
                    : DesktopUpdatePreferences.DefaultConnectionsPanelWidth,
            ConnectionsPanelSide = Enum.IsDefined(preferences.ConnectionsPanelSide)
                ? preferences.ConnectionsPanelSide
                : ConnectionsPanelSide.Left,
            ConnectionGroupsAtStartup = Enum.IsDefined(preferences.ConnectionGroupsAtStartup)
                ? preferences.ConnectionGroupsAtStartup
                : ConnectionGroupsAtStartup.Expanded,
            ColorScheme = ColorSchemeCatalog.Knows(preferences.ColorScheme) ? preferences.ColorScheme : null,
            Language = DesktopCulture.IsSupportedSetting(preferences.Language)
                ? preferences.Language
                : DesktopCulture.AutomaticLanguage,
            // A zone this machine does not know follows the system, which is what a new schedule
            // would have started on anyway; another system's name for a known zone becomes ours.
            NewScheduleTimeZone = ScheduleTimeZones.Normalize(preferences.NewScheduleTimeZone),
            // A choice this build does not have asks, which cannot replace anything by surprise.
            TransferConflictDefault = preferences.TransferConflictDefault is { } conflicts && Enum.IsDefined(conflicts)
                ? conflicts
                : null,
            // An interval outside the bounds is brought to the nearer one, which is what a pane
            // would have used anyway.
            RemoteRefreshSeconds = Math.Clamp(
                preferences.RemoteRefreshSeconds,
                FolderAutoRefreshSettings.MinimumRemoteSeconds,
                FolderAutoRefreshSettings.MaximumRemoteSeconds)
        };
    }

    /// <summary>
    /// Reports why these preferences cannot be persisted, or null when they are acceptable.
    ///
    /// Separate from <see cref="Save"/> so that settings arriving from outside the app — an
    /// imported export file — are judged by exactly the same rules as settings the dialog writes.
    /// Two copies of these bounds would eventually disagree, and the import is the one that would
    /// be wrong.
    /// </summary>
    internal static string? Validate(DesktopUpdatePreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        if (preferences.Shortcuts is not null && ShortcutBindings.Validate(preferences.Shortcuts) is { } shortcutError)
            return shortcutError;
        if (WorkspaceShortcutSettings.Validate(
                preferences.PinnedWorkspaces, WorkspaceShortcutSettings.MaximumPinned) is { } pinnedError)
            return pinnedError;
        if (WorkspaceShortcutSettings.Validate(
                preferences.RecentWorkspaces, WorkspaceShortcutSettings.MaximumRecent) is { } recentError)
            return recentError;
        if (preferences.DefaultWorkspacePaneCount is { } paneCount &&
            paneCount is < 1 or > WorkspaceLayoutModel.MaximumPanes)
        {
            return $"A workspace can have between 1 and {WorkspaceLayoutModel.MaximumPanes} panes.";
        }

        if (preferences.ConnectionsPanelWidth is
            < DesktopUpdatePreferences.MinimumConnectionsPanelWidth or
            > DesktopUpdatePreferences.MaximumConnectionsPanelWidth)
        {
            return "The connections panel must be between " +
                $"{DesktopUpdatePreferences.MinimumConnectionsPanelWidth} and " +
                $"{DesktopUpdatePreferences.MaximumConnectionsPanelWidth} pixels wide.";
        }

        if (!Enum.IsDefined(preferences.ConnectionsPanelSide))
        {
            return "The connections panel must be docked to the left or the right.";
        }

        if (!Enum.IsDefined(preferences.ConnectionGroupsAtStartup))
        {
            return "The connection groups must open expanded, as they were left, or collapsed.";
        }

        if (preferences.NewScheduleTimeZone is { } zone &&
            !string.Equals(ScheduleTimeZones.Normalize(zone), zone, StringComparison.Ordinal))
        {
            return "The time zone for new schedules is not one this computer knows.";
        }

        if (preferences.TransferConflictDefault is { } conflicts && !Enum.IsDefined(conflicts))
        {
            return "The choice for files already at a transfer's destination is not one StorageHub has.";
        }

        if (!FolderAutoRefreshSettings.IsValidRemoteSeconds(preferences.RemoteRefreshSeconds))
        {
            return "How often a connection's folder is read again is outside what StorageHub allows.";
        }

        if (preferences.ColorScheme is not null && !ColorSchemeCatalog.Knows(preferences.ColorScheme))
        {
            return "The colour scheme is not one StorageHub has.";
        }

        if (!Enum.IsDefined(preferences.Appearance))
        {
            return "The theme must be light, dark or the system's.";
        }

        if (!IsValidEditorPath(preferences.ExternalEditorPath) ||
            preferences.FileTypeEditors?.Count > EditorAssociations.MaximumRules ||
            EditorAssociations.Normalize(preferences.FileTypeEditors).Count != (preferences.FileTypeEditors?.Count ?? 0) ||
            preferences.MaximumEditableFileBytes is < 1 or > EditableFileIpcContract.MaximumContentBytes)
        {
            return "External editor preferences exceed the permitted bounds.";
        }

        if (!ConcurrencyIsValid(preferences) ||
            DesktopUpdatePreferences.ValidConcurrencyOverride(preferences.TransferConcurrencyOverride) !=
                preferences.TransferConcurrencyOverride)
        {
            return "The number of transfers or synchronizations at once is outside what StorageHub allows.";
        }

        return DesktopUpdatePreferences.ValidSpeedLimit(preferences.TotalUploadBytesPerSecond) != preferences.TotalUploadBytesPerSecond ||
            DesktopUpdatePreferences.ValidSpeedLimit(preferences.TotalDownloadBytesPerSecond) != preferences.TotalDownloadBytesPerSecond
                ? "A speed limit is outside what StorageHub allows."
                : null;
    }

    /// <summary>
    /// Whether the concurrency settings are inside the bounds the agent holds them to, which are
    /// the contract's, so the desktop never saves what the agent would refuse.
    /// </summary>
    private static bool ConcurrencyIsValid(DesktopUpdatePreferences preferences) =>
        (preferences.ToAgentLiveSettings() with
        {
            TransferConcurrencyOverride = null,
            TotalUploadBytesPerSecond = null,
            TotalDownloadBytesPerSecond = null
        }).HasValidBounds;

    /// <summary>
    /// Whether an external editor path is storable. Internal so the settings importer applies the
    /// same rule rather than a lookalike of its own.
    /// </summary>
    internal static bool IsValidEditorPath(string? value) => value is null ||
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= 2_048 &&
        !value.Any(char.IsControl) &&
        Path.IsPathFullyQualified(value);
}
