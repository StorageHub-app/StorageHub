using System.Text.Json;
using StorageHub.Contracts.Ipc;

namespace StorageHub.Agent.Host;

/// <summary>
/// The transfer policy the desktop chose: how many transfers and syncs run at once, and the speed
/// limit shared by everything StorageHub uploads or downloads. Null limits are no limit.
/// </summary>
/// <remarks>
/// What the agent starts with. Changes after that arrive over the pipe as
/// <see cref="AgentLiveSettings"/>, which this becomes through <see cref="ToLiveSettings"/>.
/// </remarks>
internal sealed record AgentTransferConfiguration(
    bool Adaptive,
    int Minimum,
    int MaximumTransfers,
    int PerConnection,
    int MaximumSyncs,
    long? TotalUploadBytesPerSecond = null,
    long? TotalDownloadBytesPerSecond = null,
    int? TransferConcurrencyOverride = null)
{
    private const long MaximumSpeedLimit = AgentLiveSettingsLimits.MaximumSpeedLimitBytesPerSecond;

    public static AgentTransferConfiguration Defaults { get; } = new(true, 1, 4, 2, 2);

    /// <summary>
    /// Reads the concurrency policy the desktop chose, from whichever file the desktop currently
    /// keeps it in.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Two files are probed because a given installation may be on either side of the settings
    /// migration, and both are legitimate: <c>config.json</c> is what the desktop writes now, and
    /// <c>settings.json</c> is what it wrote before. New first, so a migrated installation never
    /// reads a stale file the desktop has stopped updating.
    /// </para>
    /// <para>
    /// Getting this wrong is silent -- the agent would simply run at default concurrency and
    /// nothing would say so -- which is why it probes rather than assuming.
    /// </para>
    /// <para>
    /// The size and reparse-point checks stay here rather than being taken on trust from the
    /// desktop. This is a different process reading a file it does not own.
    /// </para>
    /// </remarks>
    public static AgentTransferConfiguration Load(string desktopDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(desktopDirectory);
        return ReadFile(Path.Combine(desktopDirectory, "config.json"), minimumSchema: 1)
            ?? ReadFile(Path.Combine(desktopDirectory, "settings.json"), minimumSchema: 4)
            ?? Defaults;
    }

    private static AgentTransferConfiguration? ReadFile(string settingsPath, int minimumSchema)
    {
        try
        {
            var file = new FileInfo(settingsPath);
            if (!file.Exists || file.Length is <= 0 or > 64 * 1024 ||
                (file.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                return null;
            }

            using var stream = new FileStream(
                settingsPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                4096,
                FileOptions.SequentialScan);
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            var schema = ReadInt(root, "schemaVersion", 0);
            var candidate = new AgentTransferConfiguration(
                ReadBool(root, "adaptiveConcurrency", Defaults.Adaptive),
                ReadInt(root, "minimumConcurrency", Defaults.Minimum),
                ReadInt(root, "maximumTransferConcurrency", Defaults.MaximumTransfers),
                ReadInt(root, "perConnectionConcurrency", Defaults.PerConnection),
                ReadInt(root, "maximumSyncConcurrency", Defaults.MaximumSyncs));
            // A file that is present but out of bounds resolves to the defaults here rather than
            // falling through to the older file: the desktop's current answer is "these", and a
            // superseded file is not a better one.
            if (schema < minimumSchema)
            {
                return Defaults;
            }

            // Each limit stands alone: one the agent cannot use is no limit, and does not cost the
            // concurrency policy beside it. The toolbar override likewise: one out of range is none.
            return (candidate.HasValidBounds ? candidate : Defaults) with
            {
                TotalUploadBytesPerSecond = ReadSpeedLimit(root, "totalUploadBytesPerSecond"),
                TotalDownloadBytesPerSecond = ReadSpeedLimit(root, "totalDownloadBytesPerSecond"),
                TransferConcurrencyOverride = ReadInt(root, "transferConcurrencyOverride", 0) is
                    >= 1 and <= AgentLiveSettingsLimits.MaximumConcurrencyOverride and var fixedCount
                    ? fixedCount
                    : null
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return Defaults;
        }
    }

    /// <summary>The same settings as the desktop sends them while the agent runs.</summary>
    public AgentLiveSettings ToLiveSettings() => new(
        Adaptive,
        Minimum,
        MaximumTransfers,
        PerConnection,
        MaximumSyncs,
        TransferConcurrencyOverride,
        TotalUploadBytesPerSecond,
        TotalDownloadBytesPerSecond);

    // Held to the bounds the pipe holds a live change to, the speed limits and the override
    // aside: each of those is read on its own above.
    private bool HasValidBounds => (this with
    {
        TotalUploadBytesPerSecond = null,
        TotalDownloadBytesPerSecond = null,
        TransferConcurrencyOverride = null
    }).ToLiveSettings().HasValidBounds;

    // TryGetInt32 and TryGetInt64 throw, rather than answer false, for anything that is not a
    // number, and "no limit" is written as null. The agent read every installation's settings that
    // way once the desktop had saved them, and stopped at startup on the first null it met.
    private static int ReadInt(JsonElement root, string name, int fallback) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out var result) ? result : fallback;

    private static long? ReadSpeedLimit(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt64(out var result) &&
        result is > 0 and <= MaximumSpeedLimit
            ? result
            : null;

    private static bool ReadBool(JsonElement root, string name, bool fallback) =>
        root.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : fallback;
}
