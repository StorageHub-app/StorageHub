using static StorageHub.Desktop.Tests.TestPaths;

namespace StorageHub.Desktop.Tests;

/// <summary>
/// Capture and apply are two halves of one mapping. These cover the half that is easy to get
/// wrong: leaving settings alone that the user did not ask to import.
/// </summary>
public sealed class DesktopPreferenceSectionMapperTests
{
    /// <summary>
    /// Properties that are deliberately not part of any exportable section, with the reason.
    /// Everything else must be claimed by exactly one section, or it silently fails to export.
    /// </summary>
    private static readonly Dictionary<string, string> Unexported = new(StringComparer.Ordinal)
    {
        // Carried by their own sections rather than by the desktop record's shape.
        [nameof(DesktopUpdatePreferences.Shortcuts)] = "its own section",
        [nameof(DesktopUpdatePreferences.ConnectionDefaults)] = "its own section",
        [nameof(DesktopUpdatePreferences.ExternalEditorPath)] = "machine-specific section",
        [nameof(DesktopUpdatePreferences.FileTypeEditors)] = "machine-specific section",
        [nameof(DesktopUpdatePreferences.PinnedWorkspaces)] = "machine-specific section",
        [nameof(DesktopUpdatePreferences.RecentWorkspaces)] = "machine-specific section",

        // Window layout belongs to the machine it was sized on, exactly as the workspace lists do.
        [nameof(DesktopUpdatePreferences.ConnectionsPanelWidth)] = "machine-specific window layout",
        [nameof(DesktopUpdatePreferences.ConnectionsPanelVisible)] = "machine-specific window layout",
        [nameof(DesktopUpdatePreferences.ConnectionsPanelSide)] = "machine-specific window layout",
        [nameof(DesktopUpdatePreferences.TransferQueueVisible)] = "machine-specific window layout",
        [nameof(DesktopUpdatePreferences.TransferConcurrencyOverride)] = "machine-specific queue toolbar choice",

        // A View menu toggle, kept where it was flipped like the panels beside it, rather than a
        // setting somebody would expect a colleague's file to change.
        [nameof(DesktopUpdatePreferences.ShowHiddenFiles)] = "View menu toggle",

        // Deliberately not exported. Importing a colleague's settings should not change which
        // language your copy of StorageHub speaks, and the export format is frozen anyway.
        [nameof(DesktopUpdatePreferences.Language)] = "reader's own choice",

        // Keyed by this machine's own connection ids, so the arrangement means nothing on another:
        // importing it would produce a panel of empty groups named after somebody else's projects.
        [nameof(DesktopUpdatePreferences.ConnectionGroups)] = "keyed by this machine's connections",

        // Keyed by this machine's own connection folders, so the map means nothing on another
        // machine with different folders.
        [nameof(DesktopUpdatePreferences.FolderIcons)] = "keyed by local folders",

        // Which connection groups were closed, by this machine's group ids: window layout, like the
        // panel's width. How the groups open at startup is the choice, and that one travels.
        [nameof(DesktopUpdatePreferences.CollapsedConnectionGroups)] = "keyed by this machine's groups",
        [nameof(DesktopUpdatePreferences.FavoritesCollapsed)] = "window layout",

        // View > Toolbar, Status Bar and Zoom: how this window was left, like the panel's width.
        [nameof(DesktopUpdatePreferences.ToolbarVisible)] = "window layout",
        [nameof(DesktopUpdatePreferences.StatusBarVisible)] = "window layout",
        [nameof(DesktopUpdatePreferences.InterfaceZoomPercent)] = "window layout"
    };

    [Fact]
    public void EveryPreferencePropertyIsCarriedBySomeSection()
    {
        // The guard against a twenty-fifth preference being added and silently not exported.
        var general = typeof(DesktopGeneralSection).GetProperties().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);

        var unclaimed = typeof(DesktopUpdatePreferences)
            .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Select(property => property.Name)
            .Where(name => !string.Equals(name, "EqualityContract", StringComparison.Ordinal))
            .Where(name => !general.Contains(name) && !Unexported.ContainsKey(name))
            .ToArray();

        Assert.Empty(unclaimed);
    }

    [Fact]
    public void CapturingAndApplyingAGeneralSectionIsALosslessRoundTrip()
    {
        var source = Customised();
        var document = Document() with { DesktopGeneral = DesktopPreferenceSectionMapper.CaptureGeneral(source) };

        var result = DesktopPreferenceSectionMapper.Apply(
            DesktopUpdatePreferences.Defaults, document, [SettingsSectionId.DesktopGeneral]);

        Assert.Empty(result.Blocked);
        Assert.Equal(
            DesktopPreferenceSectionMapper.CaptureGeneral(source),
            DesktopPreferenceSectionMapper.CaptureGeneral(result.Preferences));
    }

    /// <summary>
    /// An imported file is read in this machine's terms: a limit this build cannot use is no limit,
    /// not an error, and a zone named the other operating system's way is this one's zone.
    /// </summary>
    [Fact]
    public void AnImportedValueIsTakenInThisMachinesTerms()
    {
        var foreignTokyo = OperatingSystem.IsWindows() ? "Asia/Tokyo" : "Tokyo Standard Time";
        var document = Document() with
        {
            DesktopGeneral = DesktopPreferenceSectionMapper.CaptureGeneral(DesktopUpdatePreferences.Defaults) with
            {
                TotalUploadBytesPerSecond = -1,
                TotalDownloadBytesPerSecond = long.MaxValue,
                NewScheduleTimeZone = foreignTokyo
            }
        };

        var result = DesktopPreferenceSectionMapper.Apply(
            Customised() with { NewScheduleTimeZone = null }, document, [SettingsSectionId.DesktopGeneral]);

        Assert.Empty(result.Blocked);
        Assert.Null(result.Preferences.TotalUploadBytesPerSecond);
        Assert.Null(result.Preferences.TotalDownloadBytesPerSecond);
        Assert.Equal(OperatingSystem.IsWindows() ? "Tokyo Standard Time" : "Asia/Tokyo", result.Preferences.NewScheduleTimeZone);

        // A zone this machine does not know at all leaves the choice already made.
        var unknown = document with
        {
            DesktopGeneral = document.DesktopGeneral! with { NewScheduleTimeZone = "Nowhere/Invalid" }
        };
        Assert.Equal(
            Customised().NewScheduleTimeZone,
            DesktopPreferenceSectionMapper.Apply(Customised(), unknown, [SettingsSectionId.DesktopGeneral])
                .Preferences.NewScheduleTimeZone);
    }

    /// <summary>
    /// Refreshing folders by themselves travels with its interval; a file from before it existed,
    /// or with an interval this build would not use, leaves the setting as it was.
    /// </summary>
    [Fact]
    public void AutoRefreshTravelsAndAnIntervalOutsideTheBoundsDoesNot()
    {
        var exported = Document() with { DesktopGeneral = DesktopPreferenceSectionMapper.CaptureGeneral(Customised()) };
        Assert.True(exported.DesktopGeneral!.AutoRefreshFolders);
        Assert.Equal(60, exported.DesktopGeneral.RemoteRefreshSeconds);
        var imported = DesktopPreferenceSectionMapper.Apply(
            DesktopUpdatePreferences.Defaults, exported, [SettingsSectionId.DesktopGeneral]).Preferences;
        Assert.True(imported.AutoRefreshFolders);
        Assert.Equal(60, imported.RemoteRefreshSeconds);

        var older = exported with
        {
            DesktopGeneral = exported.DesktopGeneral with { AutoRefreshFolders = null, RemoteRefreshSeconds = 5 }
        };
        var kept = DesktopPreferenceSectionMapper.Apply(Customised(), older, [SettingsSectionId.DesktopGeneral]).Preferences;
        Assert.True(kept.AutoRefreshFolders);
        Assert.Equal(60, kept.RemoteRefreshSeconds);
    }

    /// <summary>
    /// Hiding empty groups travels in an export; a file from before it existed leaves the
    /// importing machine's choice alone, and the default is to show every group.
    /// </summary>
    [Fact]
    public void HideEmptyGroupsTravelsAndAnOlderFileLeavesItAlone()
    {
        Assert.False(DesktopUpdatePreferences.Defaults.HideEmptyGroups);
        var hiding = DesktopUpdatePreferences.Defaults with { HideEmptyGroups = true };
        var exported = Document() with { DesktopGeneral = DesktopPreferenceSectionMapper.CaptureGeneral(hiding) };
        Assert.True(exported.DesktopGeneral!.HideEmptyGroups);
        Assert.True(DesktopPreferenceSectionMapper.Apply(
            DesktopUpdatePreferences.Defaults, exported, [SettingsSectionId.DesktopGeneral]).Preferences.HideEmptyGroups);

        var shown = Document() with { DesktopGeneral = DesktopPreferenceSectionMapper.CaptureGeneral(DesktopUpdatePreferences.Defaults) };
        Assert.False(DesktopPreferenceSectionMapper.Apply(hiding, shown, [SettingsSectionId.DesktopGeneral]).Preferences.HideEmptyGroups);

        var older = exported with { DesktopGeneral = exported.DesktopGeneral with { HideEmptyGroups = null } };
        Assert.True(DesktopPreferenceSectionMapper.Apply(hiding, older, [SettingsSectionId.DesktopGeneral]).Preferences.HideEmptyGroups);
        Assert.False(DesktopPreferenceSectionMapper.Apply(
            DesktopUpdatePreferences.Defaults, older, [SettingsSectionId.DesktopGeneral]).Preferences.HideEmptyGroups);

        // And through the file itself, where the key is simply absent.
        var json = System.Text.Json.JsonSerializer.Serialize(DesktopPreferenceSectionMapper.CaptureGeneral(hiding));
        var withoutKey = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
        withoutKey.Remove("HideEmptyGroups");
        Assert.Null(System.Text.Json.JsonSerializer.Deserialize<DesktopGeneralSection>(withoutKey.ToJsonString())!.HideEmptyGroups);
    }

    /// <summary>
    /// Asking is a choice of its own, so an export that asks imports as asking; a choice a newer
    /// StorageHub has and this one does not leaves the setting as it was.
    /// </summary>
    [Fact]
    public void TheExistingFileChoiceTravelsAndAskingIsAChoice()
    {
        var asks = Document() with
        {
            DesktopGeneral = DesktopPreferenceSectionMapper.CaptureGeneral(DesktopUpdatePreferences.Defaults)
        };
        Assert.Null(asks.DesktopGeneral!.TransferConflictDefault);
        Assert.Null(DesktopPreferenceSectionMapper.Apply(Customised(), asks, [SettingsSectionId.DesktopGeneral])
            .Preferences.TransferConflictDefault);

        var newer = asks with
        {
            DesktopGeneral = asks.DesktopGeneral with { TransferConflictDefault = (TransferConflictChoice)99 }
        };
        Assert.Equal(
            TransferConflictChoice.OverwriteIfNewer,
            DesktopPreferenceSectionMapper.Apply(Customised(), newer, [SettingsSectionId.DesktopGeneral])
                .Preferences.TransferConflictDefault);
    }

    [Fact]
    public void ImportingNothingChangesNothing()
    {
        var current = Customised();

        var result = DesktopPreferenceSectionMapper.Apply(current, FullDocument(), []);

        Assert.Same(current, result.Preferences);
        Assert.Empty(result.Applied);
    }

    [Fact]
    public void ImportingOnlyShortcutsLeavesEveryOtherSettingAlone()
    {
        var current = Customised();
        var shortcuts = ShortcutSettings.Resolve(null);
        var document = Document() with
        {
            Shortcuts = ShortcutChord.Format(shortcuts),
            DesktopGeneral = DesktopPreferenceSectionMapper.CaptureGeneral(DesktopUpdatePreferences.Defaults)
        };

        var result = DesktopPreferenceSectionMapper.Apply(current, document, [SettingsSectionId.Shortcuts]);

        Assert.Equal([SettingsSectionId.Shortcuts], result.Applied);
        Assert.Equal(
            DesktopPreferenceSectionMapper.CaptureGeneral(current),
            DesktopPreferenceSectionMapper.CaptureGeneral(result.Preferences));
        Assert.Equal(current.ExternalEditorPath, result.Preferences.ExternalEditorPath);
        Assert.Equal(shortcuts.Count, result.Preferences.Shortcuts!.Count);
    }

    [Fact]
    public void ImportingConnectionDefaultsKeepsThisMachinesPrivateKeyReference()
    {
        // Normalize rebuilds the complete key set, so overlaying the imported subset onto the
        // current dictionary is the only thing standing between an import and a wiped key
        // reference. Without this, ticking "connection defaults" would silently break SFTP.
        var current = WithPrivateKey(LocalReference);
        var document = Document() with
        {
            ConnectionDefaults = DesktopPreferenceSectionMapper.CaptureConnectionDefaults(
                WithPrivateKey(ExportedReference) with
                {
                    ConnectionDefaults = Defaults("Sftp.port", "2222")
                })
        };

        var result = DesktopPreferenceSectionMapper.Apply(
            current, document, [SettingsSectionId.ConnectionDefaults]);

        Assert.Equal(LocalReference, result.Preferences.ConnectionDefaults![PrivateKeyKey]);
        Assert.Equal("2222", result.Preferences.ConnectionDefaults["Sftp.port"]);
    }

    [Fact]
    public void APrivateKeyReferenceIsNeverCapturedIntoTheSharedSection()
    {
        var captured = DesktopPreferenceSectionMapper.CaptureConnectionDefaults(
            WithPrivateKey("shs_reference"));

        Assert.DoesNotContain(
            captured.Keys,
            key => key.EndsWith(".privateKeyReference", StringComparison.Ordinal));
    }

    [Fact]
    public void TheMachineSpecificSectionCarriesThePrivateKeyReferenceAndRestoresIt()
    {
        var source = WithPrivateKey(ExportedReference);
        var document = Document() with
        {
            MachineSpecific = DesktopPreferenceSectionMapper.CaptureMachineSpecific(source)
        };

        var result = DesktopPreferenceSectionMapper.Apply(
            WithPrivateKey(LocalReference), document, [SettingsSectionId.MachineSpecific]);

        Assert.Equal(ExportedReference, result.Preferences.ConnectionDefaults![PrivateKeyKey]);
    }

    [Fact]
    public void MachineSpecificRestoresTheEditorPathAndWorkspaceLists()
    {
        var pinned = new WorkspaceShortcutEntry(Rooted(@"work\nightly.shw"), "Nightly", DateTimeOffset.UnixEpoch);
        var document = Document() with
        {
            MachineSpecific = new MachineSpecificSection(Rooted(@"Tools\editor.exe"), [pinned], [], null)
        };

        var result = DesktopPreferenceSectionMapper.Apply(
            DesktopUpdatePreferences.Defaults, document, [SettingsSectionId.MachineSpecific]);

        Assert.Equal(Rooted(@"Tools\editor.exe"), result.Preferences.ExternalEditorPath);
        Assert.Equal(pinned, Assert.Single(result.Preferences.PinnedWorkspaces!));
        Assert.Empty(result.Preferences.RecentWorkspaces!);
    }

    [Fact]
    public void AnUnusableEditorPathIsReportedAndTheCurrentOneKept()
    {
        var current = DesktopUpdatePreferences.Defaults with { ExternalEditorPath = Rooted(@"Tools\editor.exe") };
        var document = Document() with
        {
            MachineSpecific = new MachineSpecificSection(@"relative\editor.exe", null, null, null)
        };

        var result = DesktopPreferenceSectionMapper.Apply(
            current, document, [SettingsSectionId.MachineSpecific]);

        Assert.Equal(Rooted(@"Tools\editor.exe"), result.Preferences.ExternalEditorPath);
        Assert.Contains(SettingsSectionId.MachineSpecific, result.Blocked.Keys);
    }

    [Fact]
    public void AWorkspacePathThatNoLongerMakesSenseIsDroppedRatherThanBlockingTheSection()
    {
        var document = Document() with
        {
            MachineSpecific = new MachineSpecificSection(
                null,
                [
                    new WorkspaceShortcutEntry(@"relative\bad.shw", "Bad", DateTimeOffset.UnixEpoch),
                    new WorkspaceShortcutEntry(Rooted(@"work\good.shw"), "Good", DateTimeOffset.UnixEpoch)
                ],
                null,
                null)
        };

        var result = DesktopPreferenceSectionMapper.Apply(
            DesktopUpdatePreferences.Defaults, document, [SettingsSectionId.MachineSpecific]);

        Assert.Equal(Rooted(@"work\good.shw"), Assert.Single(result.Preferences.PinnedWorkspaces!).Path);
        Assert.Empty(result.Blocked);
    }

    [Fact]
    public void InvalidShortcutsAreReportedRatherThanSilentlyResettingThemAll()
    {
        // ShortcutSettings.Resolve falls back to the full default set for an invalid map. During
        // an import that would throw away every shortcut the user had, without a word.
        var current = Customised();
        var conflicting = ShortcutSettings.Resolve(null);
        var first = conflicting.Keys.First();
        conflicting[conflicting.Keys.Skip(1).First()] = conflicting[first];
        var document = Document() with { Shortcuts = ShortcutChord.Format(conflicting) };

        var result = DesktopPreferenceSectionMapper.Apply(current, document, [SettingsSectionId.Shortcuts]);

        Assert.Empty(result.Applied);
        Assert.Contains(SettingsSectionId.Shortcuts, result.Blocked.Keys);
        Assert.Equal(current.Shortcuts, result.Preferences.Shortcuts);
    }

    [Fact]
    public void AGeneralSectionOutsideTheBoundsSaveEnforcesIsRefusedWhole()
    {
        var current = Customised();
        var document = Document() with
        {
            DesktopGeneral = DesktopPreferenceSectionMapper.CaptureGeneral(DesktopUpdatePreferences.Defaults) with
            {
                MaximumTransferConcurrency = 9_999
            }
        };

        var result = DesktopPreferenceSectionMapper.Apply(current, document, [SettingsSectionId.DesktopGeneral]);

        Assert.Empty(result.Applied);
        Assert.Contains(SettingsSectionId.DesktopGeneral, result.Blocked.Keys);
        // Refused whole: nothing from the section leaked through.
        Assert.Equal(current.Appearance, result.Preferences.Appearance);
    }

    [Fact]
    public void AnUndefinedEnumValueFallsBackToTheCurrentOne()
    {
        var current = DesktopUpdatePreferences.Defaults with { Appearance = DesktopAppearance.Dark };
        var document = Document() with
        {
            DesktopGeneral = DesktopPreferenceSectionMapper.CaptureGeneral(DesktopUpdatePreferences.Defaults) with
            {
                Appearance = (DesktopAppearance)99,
                SshHostKeyDiscovery = (SshHostKeyDiscoveryMode)99
            }
        };

        var result = DesktopPreferenceSectionMapper.Apply(current, document, [SettingsSectionId.DesktopGeneral]);

        Assert.Equal(DesktopAppearance.Dark, result.Preferences.Appearance);
        Assert.Equal(current.SshHostKeyDiscovery, result.Preferences.SshHostKeyDiscovery);
    }

    [Fact]
    public void ASectionSelectedButAbsentFromTheFileIsSimplyNotApplied()
    {
        var current = Customised();

        var result = DesktopPreferenceSectionMapper.Apply(
            current, Document(), [.. Enum.GetValues<SettingsSectionId>()]);

        Assert.Empty(result.Applied);
        Assert.Empty(result.Blocked);
        Assert.Same(current, result.Preferences);
    }

    private const string PrivateKeyKey = "Sftp.privateKeyReference";

    // A vault reference is exactly "shs_" plus 43 base64url characters; anything else is dropped
    // by the connection-default validator, which would mask what these tests are checking.
    private const string LocalReference = "shs_" + "local00000000000000000000000000000000000000";
    private const string ExportedReference = "shs_" + "exported00000000000000000000000000000000000";

    private static SettingsExportDocument Document() =>
        SettingsExportSerializer.Create(DateTimeOffset.UnixEpoch, "StorageHub", null);

    private static SettingsExportDocument FullDocument() => Document() with
    {
        DesktopGeneral = DesktopPreferenceSectionMapper.CaptureGeneral(DesktopUpdatePreferences.Defaults),
        Shortcuts = ShortcutChord.Format(ShortcutSettings.Resolve(null)),
        ConnectionDefaults = ConnectionDefaultSettings.Normalize(null),
        MachineSpecific = new MachineSpecificSection(Rooted(@"other\editor.exe"), [], [], null)
    };

    private static DesktopUpdatePreferences Customised() => DesktopUpdatePreferences.Defaults with
    {
        Appearance = DesktopAppearance.Dark,
        MinimumConcurrency = 2,
        MaximumTransferConcurrency = 8,
        PerConnectionConcurrency = 4,
        MaximumSyncConcurrency = 3,
        AdaptiveConcurrency = false,
        DefaultWorkspaceLayout = WorkspaceLayout.TopAndBottom,
        DefaultWorkspacePaneCount = 3,
        ConfirmBeforeDeletingItems = false,
        ExternalEditorPath = Rooted(@"Tools\current.exe"),
        Shortcuts = ShortcutSettings.Resolve(null),
        SshTerminal = new SshTerminalPreferences("screen-256color"),
        TotalUploadBytesPerSecond = 512 * 1024,
        TotalDownloadBytesPerSecond = 2 * 1024 * 1024,
        NewScheduleTimeZone = ScheduleTimeZones.Normalize("Asia/Tokyo"),
        TransferConflictDefault = TransferConflictChoice.OverwriteIfNewer,
        AutoRefreshFolders = true,
        RemoteRefreshSeconds = 60,
        StrictTransferSafety = true,
        PreviewTransferChanges = true
    };

    private static DesktopUpdatePreferences WithPrivateKey(string reference) =>
        DesktopUpdatePreferences.Defaults with { ConnectionDefaults = Defaults(PrivateKeyKey, reference) };

    private static Dictionary<string, string> Defaults(string key, string value)
    {
        var defaults = ConnectionDefaultSettings.Normalize(null);
        defaults[key] = value;
        return defaults;
    }
}
