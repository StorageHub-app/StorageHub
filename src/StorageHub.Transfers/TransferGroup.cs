using StorageHub.Domain.Identifiers;

namespace StorageHub.Transfers;

/// <summary>
/// The job a transfer came with: one paste, copy or drop, folders and loose files together, which
/// the queue shows as one row for many transfers. Not part of what a transfer does, so it is kept
/// beside the immutable intent rather than in it, and a transfer without one is simply on its own.
/// </summary>
public sealed record TransferGroup
{
    public const int MaximumNameLength = 255;
    public const int MaximumPathLength = 4_096;

    public TransferGroup(Guid id, string name, string sourcePath, string destinationPath)
    {
        if (id == Guid.Empty) throw new ArgumentException("A transfer group ID is required.", nameof(id));
        if (string.IsNullOrWhiteSpace(name) || name.Length > MaximumNameLength || name.Any(char.IsControl))
            throw new ArgumentException("A transfer group needs a short printable name.", nameof(name));
        ValidatePath(sourcePath, nameof(sourcePath));
        ValidatePath(destinationPath, nameof(destinationPath));
        Id = id;
        Name = name;
        SourcePath = sourcePath;
        DestinationPath = destinationPath;
    }

    public Guid Id { get; }
    public string Name { get; }
    public string SourcePath { get; }
    public string DestinationPath { get; }

    private static void ValidatePath(string path, string name)
    {
        ArgumentNullException.ThrowIfNull(path, name);
        if (path.Length > MaximumPathLength || path.Any(char.IsControl))
            throw new ArgumentException("A transfer group path is too long or not printable.", name);
    }
}

/// <summary>Which transfers a queue query reads.</summary>
/// <summary>
/// One of the things a job was made from: a folder that was dropped, counted by state with its
/// bytes, or, with an empty name, the loose files dropped beside the folders.
/// </summary>
public sealed record TransferGroupFolder(
    string Name,
    IReadOnlyDictionary<TransferState, int> StateCounts,
    long ExpectedBytes,
    long CompletedBytes);

public enum TransferQueueScope
{
    All,
    Ungrouped,
    Group
}

/// <summary>A group as a whole: its transfers counted by state, and its bytes.</summary>
public sealed record TransferGroupTotals(
    TransferGroup Group,
    TransferOperationKind Operation,
    string SourceProfileId,
    string DestinationProfileId,
    IReadOnlyDictionary<TransferState, int> StateCounts,
    long ExpectedBytes,
    long CompletedBytes,
    DateTimeOffset UpdatedUtc);

/// <summary>One transfer of a group, as much as acting on it needs.</summary>
public sealed record TransferGroupMember(TransferJobId TransferJobId, TransferState State, long Revision);
