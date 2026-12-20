using StorageHub.Agent;
using StorageHub.Agent.Sync;
using StorageHub.Agent.Transfers;
using StorageHub.Contracts.Ipc;
using StorageHub.Ipc;

namespace StorageHub.Agent.Host;

/// <summary>
/// Takes settings from the desktop while the agent runs, through <see cref="AgentLiveSettingsHub"/>,
/// and answers with what the agent then runs with.
/// </summary>
internal sealed class AgentSettingsIpcCommandService(
    AgentLiveSettingsHub hub,
    TransferQueueAgentSubsystem transfers,
    SyncOutboxAgentSubsystem syncs) : IAgentIpcCommandHandler
{
    /// <summary>The consumer name the total speed limits are applied under.</summary>
    internal const string SpeedLimitsConsumer = "speed-limits";

    private const string InvalidRequestCode = "agent.settings.request.invalid";

    public bool CanHandle(string messageType) =>
        string.Equals(messageType, AgentSettingsIpcMessageTypes.ApplyRequest, StringComparison.Ordinal);

    public async ValueTask<AgentIpcCommandResponse> HandleAsync(
        IpcEnvelope request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!CanHandle(request.MessageType))
        {
            throw new NotSupportedException("The agent settings command is not supported.");
        }

        var payload = request.DeserializePayload<AgentSettingsApplyRequest>();
        if (payload is not { HasValidBounds: true })
        {
            return AgentIpcCommandResponse.Error(InvalidRequestCode, "The agent settings are invalid.");
        }

        var deferred = await hub.ApplyAsync(payload.Settings, cancellationToken).ConfigureAwait(false);
        return AgentIpcCommandResponse.Create(
            AgentSettingsIpcMessageTypes.ApplyResponse,
            new AgentSettingsApplyResponse(
                AgentSettingsIpcContract.CurrentVersion,
                AdaptiveTransfers: payload.Settings.TransferLimits.Adaptive,
                transfers.CurrentConcurrencyLimit,
                transfers.MaximumConcurrencyLimit,
                transfers.PerConnectionLimit,
                syncs.CurrentConcurrencyLimit,
                syncs.MaximumConcurrencyLimit,
                SpeedLimitsApplied: !deferred.Contains(SpeedLimitsConsumer, StringComparer.Ordinal)));
    }
}
