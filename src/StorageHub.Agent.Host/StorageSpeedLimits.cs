using CodeLogic;

namespace StorageHub.Agent.Host;

/// <summary>
/// The total speed limits the storage library runs with, changed while it runs.
/// </summary>
/// <remarks>
/// <para>
/// The library builds its shared token buckets from its configuration section, and rebuilds them
/// whenever that section is reloaded (<c>StorageLibrary.OnConfigChangedAsync</c>). StorageHub
/// already overrides the section in memory as it loads -- that is how the limits got there at
/// startup -- and a reload runs the override again on the fresh copy. So a change is: hold the new
/// values here, where the override reads them, and reload. Nothing is written to the library's
/// file; the desktop's settings stay the only record of the limits.
/// </para>
/// <para>
/// A transfer already moving keeps the bucket its stream opened with until it finishes, and every
/// transfer that opens after the reload shares the new one. For that short overlap the two
/// together may move a little more than the new total.
/// </para>
/// </remarks>
internal sealed class StorageSpeedLimits(long? upload, long? download)
{
    private const string LibraryId = "CL.Storage";
    private const string SectionName = "storage";

    // One reference swapped whole: the two limits are read and replaced together, and a nullable
    // long has no atomic exchange of its own (Interlocked's generic overload refuses it at run
    // time, which the configuration override reported only as "callback failed").
    private Limits _limits = new(upload, download);

    /// <summary>Read by the configuration override each time the library loads its section.</summary>
    public long? Upload => Volatile.Read(ref _limits).Upload;

    public long? Download => Volatile.Read(ref _limits).Download;

    /// <returns>False when the library would not take the limits until the agent restarts.</returns>
    public async ValueTask<bool> ApplyAsync(long? upload, long? download, CancellationToken cancellationToken)
    {
        var next = new Limits(upload, download);
        var previous = Volatile.Read(ref _limits);
        if (previous == next)
        {
            return true;
        }

        Volatile.Write(ref _limits, next);
        try
        {
            var result = await Libraries
                .ReloadConfigAsync(LibraryId, SectionName, changedBy: "StorageHub desktop", cancellationToken)
                .ConfigureAwait(false);
            if (result.Applied)
            {
                return true;
            }
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
        }

        // Not taken: what the override reads goes back to what the library is running with, so a
        // later reload for some other reason does not bring these in unannounced.
        Volatile.Write(ref _limits, previous);
        return false;
    }

    private sealed record Limits(long? Upload, long? Download);
}
