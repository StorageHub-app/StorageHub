using StorageHub.Contracts.Ipc;
using StorageHub.Desktop.Localization;

namespace StorageHub.Desktop;

/// <summary>
/// One paste, copy or drop as one job in the queue: everything it brought, folders and loose files
/// together, is a single row whose details say what is inside it.
/// </summary>
internal static class TransferJobs
{
    /// <summary>How many of the dropped items a job's name lists before saying how many more.</summary>
    private const int NamesShown = 3;

    /// <summary>
    /// The job for a selection on its way to a destination, or null for a single plain file, which
    /// is a job of one and clearer as its own row.
    /// </summary>
    internal static TransferQueueGroup? For(
        PaneSelectionSnapshot source,
        PaneDestinationSnapshot destination,
        Guid? id = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        if (source.Items.Count == 0 || source.Items is [{ IsContainer: false }]) return null;

        var job = new TransferQueueGroup(
            id is { } known && known != Guid.Empty ? known : Guid.NewGuid(),
            Name(source.Items.Select(static item => item.Name)),
            source.Context.RelativePath,
            destination.Context.RelativePath);
        return job.HasValidBounds ? job : null;
    }

    /// <summary>
    /// A job's name: the first few things in it by name, then how many more: "maps, sounds,
    /// models +4 more".
    /// </summary>
    internal static string Name(IEnumerable<string?> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var named = names
            .Where(static name => !string.IsNullOrWhiteSpace(name))
            .Select(static name => new string(name!.Where(static character => !char.IsControl(character)).ToArray()))
            .ToArray();
        if (named.Length == 0) return Ui.Transfer.GroupLooseFiles;

        var shown = string.Join(", ", named.Take(NamesShown));
        var name = named.Length > NamesShown
            ? Ui.Format(Ui.Transfer.JobMoreFormat, shown, named.Length - NamesShown)
            : shown;
        return name.Length <= TransferQueueGroup.MaximumNameLength
            ? name
            : string.Concat(name.AsSpan(0, TransferQueueGroup.MaximumNameLength - 1), "…");
    }
}
