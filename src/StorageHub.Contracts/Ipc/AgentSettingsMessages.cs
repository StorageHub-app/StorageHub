namespace StorageHub.Contracts.Ipc;

/// <summary>
/// Settings the agent takes while it runs, from the desktop, without restarting and without
/// stopping anything already running. The agent still reads the same values from the desktop's
/// settings file as it starts, since the desktop need not be running then; this is how a change
/// reaches an agent that is already up.
/// </summary>
public static class AgentSettingsIpcContract
{
    public const int CurrentVersion = 1;

    public static bool IsSupported(int version) => version == CurrentVersion;
}

public static class AgentSettingsIpcMessageTypes
{
    public const string ApplyRequest = "agent.settings.apply.request";

    public const string ApplyResponse = "agent.settings.apply.response";
}

/// <summary>The bounds every live setting is held to, on both sides of the pipe.</summary>
public static class AgentLiveSettingsLimits
{
    /// <summary>Where the adaptive controller may start, for transfers and synchronizations.</summary>
    public const int MaximumStartingConcurrency = 16;

    /// <summary>The ceiling Settings offers for transfers in all.</summary>
    public const int MaximumTransferConcurrency = 32;

    /// <summary>The ceiling Settings offers for transfers on one connection.</summary>
    public const int MaximumPerConnectionConcurrency = 16;

    public const int MaximumSyncConcurrency = 16;

    /// <summary>
    /// The ceiling of the queue toolbar's override, which replaces both the total and the
    /// per-connection limit and so may go past either.
    /// </summary>
    public const int MaximumConcurrencyOverride = 64;

    /// <summary>16 GiB/s, the most a total speed limit may be.</summary>
    public const long MaximumSpeedLimitBytesPerSecond = 16L * 1024 * 1024 * 1024;
}

/// <summary>
/// Everything the agent takes live. Sent whole each time, never as a change, so a request that
/// was lost or reordered cannot leave the agent with a mix of two saves.
/// </summary>
/// <param name="TransferConcurrencyOverride">
/// A fixed number of transfers chosen in the queue toolbar, or null for what Settings says. Set, it
/// is both the total and the per-connection limit, and the agent stops tuning.
/// </param>
/// <param name="TotalUploadBytesPerSecond">Shared by every transfer; null is no limit.</param>
/// <param name="TotalDownloadBytesPerSecond">Shared by every transfer; null is no limit.</param>
public sealed record AgentLiveSettings(
    bool AdaptiveConcurrency,
    int MinimumConcurrency,
    int MaximumTransferConcurrency,
    int PerConnectionConcurrency,
    int MaximumSyncConcurrency,
    int? TransferConcurrencyOverride = null,
    long? TotalUploadBytesPerSecond = null,
    long? TotalDownloadBytesPerSecond = null)
{
    /// <summary>What an agent runs with when the desktop has never said otherwise.</summary>
    public static AgentLiveSettings Defaults { get; } = new(true, 1, 4, 2, 2);

    public bool HasValidBounds =>
        MinimumConcurrency is >= 1 and <= AgentLiveSettingsLimits.MaximumStartingConcurrency &&
        MaximumTransferConcurrency is >= 1 and <= AgentLiveSettingsLimits.MaximumTransferConcurrency &&
        MinimumConcurrency <= MaximumTransferConcurrency &&
        PerConnectionConcurrency is >= 1 and <= AgentLiveSettingsLimits.MaximumPerConnectionConcurrency &&
        MaximumSyncConcurrency is >= 1 and <= AgentLiveSettingsLimits.MaximumSyncConcurrency &&
        MinimumConcurrency <= MaximumSyncConcurrency &&
        TransferConcurrencyOverride is null or (>= 1 and <= AgentLiveSettingsLimits.MaximumConcurrencyOverride) &&
        IsValidSpeedLimit(TotalUploadBytesPerSecond) &&
        IsValidSpeedLimit(TotalDownloadBytesPerSecond);

    /// <summary>
    /// The transfer limits these settings come to: the override when there is one, fixed and on
    /// every connection alike, and otherwise what Settings says.
    /// </summary>
    public (bool Adaptive, int Minimum, int Maximum, int PerConnection) TransferLimits =>
        TransferConcurrencyOverride is { } fixedCount
            ? (false, Math.Min(MinimumConcurrency, fixedCount), fixedCount, fixedCount)
            : (AdaptiveConcurrency, MinimumConcurrency, MaximumTransferConcurrency, PerConnectionConcurrency);

    private static bool IsValidSpeedLimit(long? value) =>
        value is null or (> 0 and <= AgentLiveSettingsLimits.MaximumSpeedLimitBytesPerSecond);
}

public sealed record AgentSettingsApplyRequest(int ContractVersion, AgentLiveSettings Settings)
{
    public bool HasValidBounds =>
        AgentSettingsIpcContract.IsSupported(ContractVersion) &&
        Settings is { HasValidBounds: true };
}

/// <summary>What the agent runs with once it has taken the settings.</summary>
/// <param name="CurrentTransferConcurrency">
/// How many transfers may run now: the adaptive controller's place, or the fixed limit.
/// </param>
/// <param name="SpeedLimitsApplied">
/// False when the storage library would not take the total speed limits while running; they then
/// apply from the agent's next start, and the desktop says so.
/// </param>
public sealed record AgentSettingsApplyResponse(
    int ContractVersion,
    bool AdaptiveTransfers,
    int CurrentTransferConcurrency,
    int MaximumTransferConcurrency,
    int PerConnectionConcurrency,
    int CurrentSyncConcurrency,
    int MaximumSyncConcurrency,
    bool SpeedLimitsApplied)
{
    public bool HasValidBounds =>
        AgentSettingsIpcContract.IsSupported(ContractVersion) &&
        MaximumTransferConcurrency is >= 1 and <= AgentLiveSettingsLimits.MaximumConcurrencyOverride &&
        CurrentTransferConcurrency >= 1 && CurrentTransferConcurrency <= MaximumTransferConcurrency &&
        PerConnectionConcurrency is >= 1 and <= AgentLiveSettingsLimits.MaximumConcurrencyOverride &&
        MaximumSyncConcurrency is >= 1 and <= AgentLiveSettingsLimits.MaximumSyncConcurrency &&
        CurrentSyncConcurrency >= 1 && CurrentSyncConcurrency <= MaximumSyncConcurrency;
}
