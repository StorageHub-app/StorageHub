using System.Text.Json;
using StorageHub.Contracts.Ipc;
using StorageHub.Ipc;

namespace StorageHub.Desktop;

/// <summary>Hands the agent the settings it runs by, while it runs.</summary>
public interface IAgentSettingsAgentClient : IAsyncDisposable
{
    /// <summary>
    /// Sends <paramref name="settings"/> whole and returns what the agent then runs with.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// The agent answered, but not with settings: one from before live settings, which takes them
    /// only as it starts.
    /// </exception>
    Task<AgentSettingsApplyResponse> ApplyAsync(
        AgentLiveSettings settings,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Strict, correlated client for <see cref="AgentSettingsIpcContract"/>, one request at a time on a
/// pipe of its own, the way every other agent client here works.
/// </summary>
public sealed class NamedPipeAgentSettingsAgentClient : IAgentSettingsAgentClient
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);
    private readonly IpcClient _client;
    private readonly SemaphoreSlim _requestGate = new(1, 1);
    private long _sendSequence;
    private bool _disposed;

    public NamedPipeAgentSettingsAgentClient()
        : this(DesktopAgentIpcOptions.CreateClient(DesktopAgentIpcOptions.Create(
            AgentStatusMonitor.DefaultEndpoint,
            "StorageHub.Desktop.AgentSettings",
            TimeSpan.FromSeconds(2))))
    {
    }

    internal NamedPipeAgentSettingsAgentClient(IpcClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public async Task<AgentSettingsApplyResponse> ApplyAsync(
        AgentLiveSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var request = new AgentSettingsApplyRequest(AgentSettingsIpcContract.CurrentVersion, settings);
        if (!request.HasValidBounds)
        {
            throw new ArgumentOutOfRangeException(nameof(settings), "The agent settings are out of bounds.");
        }

        ObjectDisposedException.ThrowIf(_disposed, this);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(RequestTimeout);
        await _requestGate.WaitAsync(deadline.Token).ConfigureAwait(false);
        try
        {
            if (!_client.IsConnected)
            {
                _ = await _client.ConnectAsync(deadline.Token).ConfigureAwait(false);
            }

            var requestId = Guid.NewGuid();
            await _client.SendAsync(
                IpcEnvelope.Create(
                    AgentSettingsIpcMessageTypes.ApplyRequest,
                    requestId,
                    checked(Interlocked.Increment(ref _sendSequence)),
                    request),
                deadline.Token).ConfigureAwait(false);
            var envelope = await _client.ReceiveAsync(deadline.Token).ConfigureAwait(false);
            if (envelope.RequestId != requestId)
            {
                throw new InvalidDataException("The agent answered a different request.");
            }

            // An agent from before live settings has no handler for the request and answers with
            // an error, which is how the desktop knows to fall back to restarting it.
            if (!string.Equals(envelope.MessageType, AgentSettingsIpcMessageTypes.ApplyResponse, StringComparison.Ordinal))
            {
                throw new NotSupportedException("The agent does not take settings while it runs.");
            }

            AgentSettingsApplyResponse response;
            try
            {
                response = envelope.DeserializePayload<AgentSettingsApplyResponse>();
            }
            catch (JsonException error)
            {
                throw new InvalidDataException("The agent returned unreadable settings.", error);
            }

            return response is { HasValidBounds: true }
                ? response
                : throw new InvalidDataException("The agent returned settings out of bounds.");
        }
        catch (Exception)
        {
            // A failed exchange leaves the pipe in an unknown state; a late reply must never be
            // read as the answer to the next request.
            await DisconnectAsync().ConfigureAwait(false);
            throw;
        }
        finally
        {
            _requestGate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _requestGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await _client.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            _requestGate.Release();
            _requestGate.Dispose();
        }
    }

    private async Task DisconnectAsync()
    {
        try
        {
            await _client.DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The failure that made the pipe unusable is the one worth reporting.
        }
    }
}
