using StorageHub.Contracts.Ipc;

namespace StorageHub.Agent;

/// <summary>
/// Takes a part of <see cref="AgentLiveSettings"/> into whatever runs by it. Applying must not
/// stop work already running: a limit decides what starts next, never what is under way.
/// </summary>
/// <returns>False when this part could not be applied while running and waits for a restart.</returns>
public delegate ValueTask<bool> AgentLiveSettingsConsumer(AgentLiveSettings settings, CancellationToken cancellationToken);

/// <summary>
/// The settings the agent runs with now, and the one way they change while it runs: whole, one
/// change at a time, handed to every consumer in the order they were added.
/// </summary>
/// <remarks>
/// <para>
/// One change at a time so two saves close together cannot interleave, leaving the transfer queue
/// on one and the speed limits on the other. Whole rather than as differences so a change that is
/// lost, or arrives twice, leaves nothing half applied: the next one carries everything.
/// </para>
/// <para>
/// A new kind of live setting is a field on <see cref="AgentLiveSettings"/> and a consumer here;
/// the pipe, the desktop's client and this ordering need nothing more.
/// </para>
/// </remarks>
public sealed class AgentLiveSettingsHub : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<(string Name, AgentLiveSettingsConsumer Apply)> _consumers = [];
    private AgentLiveSettings _current;

    /// <param name="initial">What the agent started with, read from the desktop's settings file.</param>
    public AgentLiveSettingsHub(AgentLiveSettings initial)
    {
        ArgumentNullException.ThrowIfNull(initial);
        if (!initial.HasValidBounds)
        {
            throw new ArgumentOutOfRangeException(nameof(initial), "The starting agent settings are out of bounds.");
        }

        _current = initial;
    }

    public AgentLiveSettings Current => Volatile.Read(ref _current);

    /// <summary>
    /// Adds what a change is handed to. Added as the agent is put together, before the pipe takes
    /// requests; consumers are not given <see cref="Current"/>, which they were built from.
    /// </summary>
    public void Add(string name, AgentLiveSettingsConsumer apply)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(apply);
        _gate.Wait();
        try
        {
            _consumers.Add((name, apply));
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    /// <summary>
    /// Hands <paramref name="settings"/> to every consumer and keeps them as current.
    /// </summary>
    /// <returns>The consumers that could not apply their part while running, by name.</returns>
    public async Task<IReadOnlyList<string>> ApplyAsync(
        AgentLiveSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.HasValidBounds)
        {
            throw new ArgumentOutOfRangeException(nameof(settings), "The agent settings are out of bounds.");
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Kept before the consumers run: one that fails part way must not leave the next
            // change compared against settings nobody holds any more.
            Volatile.Write(ref _current, settings);
            var deferred = new List<string>();
            foreach (var (name, apply) in _consumers)
            {
                if (!await apply(settings, cancellationToken).ConfigureAwait(false))
                {
                    deferred.Add(name);
                }
            }

            return deferred;
        }
        finally
        {
            _ = _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();
}
