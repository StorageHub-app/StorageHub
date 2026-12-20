using System.Text.Json.Serialization;

namespace StorageHub.Contracts.Ipc;

public static class TransferQueueIpcContract
{
    public const int CurrentVersion = 1;

    public static bool IsSupported(int version) => version == CurrentVersion;
}

public static class TransferQueueIpcLimits
{
    public const int MaximumPageSize = 50;
    public const int MaximumStateFilters = 17;
    public const int MaximumRelativePathLength = 4_096;
    public const int MaximumOpaqueIdentityLength = 8_192;
    public const int MaximumContinuationTokenLength = 256;
    public const int MinimumPriority = -10_000;
    public const int MaximumPriority = 10_000;
    public const int MaximumGroups = 200;
    public const int MaximumGroupFolders = 200;
}

public static class TransferQueueIpcMessageTypes
{
    public const string EnqueueRequest = "transfer.enqueue.request";
    public const string EnqueueResponse = "transfer.enqueue.response";
    public const string ListRequest = "transfer.list.request";
    public const string ListResponse = "transfer.list.response";
    public const string StatusRequest = "transfer.status.request";
    public const string StatusResponse = "transfer.status.response";
    public const string CancelRequest = "transfer.cancel.request";
    public const string CancelResponse = "transfer.cancel.response";
    public const string RetryRequest = "transfer.retry.request";
    public const string RetryResponse = "transfer.retry.response";
    public const string ReconcileRequest = "transfer.reconcile.request";
    public const string ReconcileResponse = "transfer.reconcile.response";
    public const string ClearHistoryRequest = "transfer.history.clear.request";
    public const string ClearHistoryResponse = "transfer.history.clear.response";
    public const string PauseRequest = "transfer.pause.request";
    public const string PauseResponse = "transfer.pause.response";
    public const string GroupListRequest = "transfer.groups.list.request";
    public const string GroupListResponse = "transfer.groups.list.response";
    public const string GroupMutationRequest = "transfer.groups.mutate.request";
    public const string GroupMutationResponse = "transfer.groups.mutate.response";
    public const string GroupFoldersRequest = "transfer.groups.folders.request";
    public const string GroupFoldersResponse = "transfer.groups.folders.response";
}

[JsonConverter(typeof(JsonStringEnumConverter<TransferQueueOperation>))]
public enum TransferQueueOperation
{
    Copy,
    Move
}

[JsonConverter(typeof(JsonStringEnumConverter<TransferQueueVerification>))]
public enum TransferQueueVerification
{
    Size,
    StrongHashWhenAvailable,
    StrongHashRequired
}

[JsonConverter(typeof(JsonStringEnumConverter<TransferQueueState>))]
public enum TransferQueueState
{
    Pending,
    Preparing,
    Connecting,
    Transferring,
    Verifying,
    Finalizing,
    Paused,
    Retrying,
    BlockedCredential,
    BlockedTrust,
    Interrupted,
    NeedsReconciliation,
    RestartRequired,
    CleanupPending,
    Completed,
    Failed,
    Cancelled
}

[JsonConverter(typeof(JsonStringEnumConverter<TransferQueueMutationOutcome>))]
public enum TransferQueueMutationOutcome
{
    Applied,
    Accepted,
    NotFound,
    RevisionConflict,
    InvalidState
}

[JsonConverter(typeof(JsonStringEnumConverter<TransferReconciliationAction>))]
public enum TransferReconciliationAction
{
    Review,
    Restart,
    MarkCompleted,
    MarkFailed,
    Cancel
}

public sealed record TransferQueueAddress(
    Guid ConnectionId,
    string RootIdentity,
    string RelativePath,
    string? NativeItemId = null,
    string? VersionId = null,
    string? EntityTag = null)
{
    public bool HasValidBounds =>
        ConnectionId != Guid.Empty &&
        IsBoundedOpaque(RootIdentity, required: true) &&
        RelativePath is not null &&
        RelativePath.Length <= TransferQueueIpcLimits.MaximumRelativePathLength &&
        !RelativePath.Any(char.IsControl) &&
        IsBoundedOpaque(NativeItemId, required: false) &&
        IsBoundedOpaque(VersionId, required: false) &&
        IsBoundedOpaque(EntityTag, required: false);

    private static bool IsBoundedOpaque(string? value, bool required) =>
        value is null
            ? !required
            : !string.IsNullOrWhiteSpace(value) &&
              value.Length <= TransferQueueIpcLimits.MaximumOpaqueIdentityLength &&
              !value.Any(char.IsControl);
}

public sealed record TransferEnqueueRequest(
    int ContractVersion,
    Guid TransferId,
    TransferQueueOperation Operation,
    TransferQueueAddress Source,
    TransferQueueAddress Destination,
    long? ExpectedLength,
    TransferQueueVerification Verification,
    int Priority = 0,
    string? ExpectedDestinationVersionId = null,
    string? ExpectedDestinationEntityTag = null,
    bool ReplaceExisting = false,
    bool Unverified = false,
    TransferQueueGroup? Group = null)
{
    // ReplaceExisting: the person agreed to replace a file already at the destination.
    // Unverified: the person agreed to replace or move without version evidence, as the relaxed
    // default allows. Both default false, so an older client and an older stored job stay strict.
    // Group: the dropped folder, or the loose files of one drop, this file came with.

    public bool HasValidBounds =>
        ContractVersion > 0 &&
        TransferId != Guid.Empty &&
        Enum.IsDefined(Operation) &&
        Source is not null && Source.HasValidBounds &&
        Destination is not null && Destination.HasValidBounds &&
        ExpectedLength is null or >= 0 &&
        Enum.IsDefined(Verification) &&
        Priority is >= TransferQueueIpcLimits.MinimumPriority and <= TransferQueueIpcLimits.MaximumPriority &&
        (ExpectedDestinationVersionId is null ||
            !string.IsNullOrWhiteSpace(ExpectedDestinationVersionId) &&
            ExpectedDestinationVersionId.Length <= TransferQueueIpcLimits.MaximumOpaqueIdentityLength &&
            !ExpectedDestinationVersionId.Any(char.IsControl)) &&
        (ExpectedDestinationEntityTag is null ||
            !string.IsNullOrWhiteSpace(ExpectedDestinationEntityTag) &&
            ExpectedDestinationEntityTag.Length <= TransferQueueIpcLimits.MaximumOpaqueIdentityLength &&
            !ExpectedDestinationEntityTag.Any(char.IsControl)) &&
        (Group is null || Group.HasValidBounds);
}

/// <summary>
/// What the queue shows as one row for many transfers: a folder that was dropped or pasted, or the
/// loose files that came with it. The paths are where it was taken from and where it goes, for
/// that row's Source and Destination; the files keep their own.
/// </summary>
public sealed record TransferQueueGroup(Guid Id, string Name, string SourcePath, string DestinationPath)
{
    public const int MaximumNameLength = 255;

    public bool HasValidBounds =>
        Id != Guid.Empty &&
        !string.IsNullOrWhiteSpace(Name) && Name.Length <= MaximumNameLength && !Name.Any(char.IsControl) &&
        SourcePath is not null && SourcePath.Length <= TransferQueueIpcLimits.MaximumRelativePathLength &&
        !SourcePath.Any(char.IsControl) &&
        DestinationPath is not null && DestinationPath.Length <= TransferQueueIpcLimits.MaximumRelativePathLength &&
        !DestinationPath.Any(char.IsControl);
}

/// <summary>Which transfers a list reads: all of them, those in no group, or one group's.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TransferListScope>))]
public enum TransferListScope
{
    All,
    Ungrouped,
    Group
}

public sealed record TransferEnqueueResponse(
    int ContractVersion,
    Guid TransferId,
    bool Accepted,
    bool AlreadyExisted,
    TransferQueueSummary? Transfer = null,
    StorageIpcFailure? Failure = null);

public sealed record TransferListRequest(
    int ContractVersion,
    TransferQueueState[] States,
    int PageSize = 25,
    string? ContinuationToken = null,
    TransferListScope Scope = TransferListScope.All,
    Guid? GroupId = null)
{
    public bool HasValidBounds =>
        ContractVersion > 0 &&
        Enum.IsDefined(Scope) &&
        (Scope == TransferListScope.Group ? GroupId is { } group && group != Guid.Empty : GroupId is null) &&
        States is not null &&
        States.Length is >= 1 and <= TransferQueueIpcLimits.MaximumStateFilters &&
        States.All(Enum.IsDefined) &&
        States.Distinct().Count() == States.Length &&
        PageSize is >= 1 and <= TransferQueueIpcLimits.MaximumPageSize &&
        (ContinuationToken is null ||
            ContinuationToken.Length is > 0 and <= TransferQueueIpcLimits.MaximumContinuationTokenLength &&
            !ContinuationToken.Any(char.IsControl));
}

public sealed record TransferListResponse(
    int ContractVersion,
    TransferQueueSummary[] Transfers,
    string? ContinuationToken,
    StorageIpcFailure? Failure = null,
    Dictionary<TransferQueueState, int>? StateCounts = null,
    // Every running transfer together, whichever states this page lists; null when none can say yet.
    long? TotalBytesPerSecond = null);

public sealed record TransferHistoryClearRequest(
    int ContractVersion,
    Guid[] TransferIds,
    bool ClearAll)
{
    public bool HasValidBounds =>
        ContractVersion > 0 &&
        TransferIds is not null &&
        TransferIds.Length <= TransferQueueIpcLimits.MaximumPageSize &&
        TransferIds.All(id => id != Guid.Empty) &&
        TransferIds.Distinct().Count() == TransferIds.Length &&
        ClearAll == (TransferIds.Length == 0);
}

public sealed record TransferHistoryClearResponse(
    int ContractVersion,
    int ClearedCount,
    StorageIpcFailure? Failure = null);

public sealed record TransferStatusRequest(int ContractVersion, Guid TransferId)
{
    public bool HasValidBounds => ContractVersion > 0 && TransferId != Guid.Empty;
}

public sealed record TransferStatusResponse(
    int ContractVersion,
    Guid TransferId,
    TransferQueueSummary? Transfer,
    StorageIpcFailure? Failure = null);

public sealed record TransferCancelRequest(int ContractVersion, Guid TransferId, long ExpectedRevision)
{
    public bool HasValidBounds =>
        ContractVersion > 0 && TransferId != Guid.Empty && ExpectedRevision >= 0;
}

public sealed record TransferRetryRequest(int ContractVersion, Guid TransferId, long ExpectedRevision)
{
    public bool HasValidBounds =>
        ContractVersion > 0 && TransferId != Guid.Empty && ExpectedRevision >= 0;
}

/// <summary>
/// Holds a transfer where it is: one waiting is set aside, one running stops at its next safe
/// point and keeps what it staged. Retry puts a paused transfer back in the queue, and a resumable
/// one goes on from where it stopped.
/// </summary>
public sealed record TransferPauseRequest(int ContractVersion, Guid TransferId, long ExpectedRevision)
{
    public bool HasValidBounds =>
        ContractVersion > 0 && TransferId != Guid.Empty && ExpectedRevision >= 0;
}

public sealed record TransferReconcileRequest(
    int ContractVersion,
    Guid TransferId,
    long ExpectedRevision,
    TransferReconciliationAction Action)
{
    public bool HasValidBounds =>
        ContractVersion > 0 &&
        TransferId != Guid.Empty &&
        ExpectedRevision >= 0 &&
        Enum.IsDefined(Action);
}

public sealed record TransferMutationResponse(
    int ContractVersion,
    Guid TransferId,
    TransferQueueMutationOutcome Outcome,
    TransferQueueSummary? Transfer = null,
    StorageIpcFailure? Failure = null);

public sealed record TransferQueueSummary(
    Guid TransferId,
    TransferQueueOperation Operation,
    Guid SourceConnectionId,
    string SourcePath,
    Guid DestinationConnectionId,
    string DestinationPath,
    TransferQueueState State,
    long Revision,
    int Attempt,
    int Priority,
    long? ExpectedBytes,
    long ProgressBytes,
    DateTimeOffset UpdatedUtc,
    DateTimeOffset? RetryAvailableUtc,
    string? ErrorCode,
    string? ErrorSummary,
    bool CanCancel,
    bool CanRetry,
    bool NeedsReconciliation,
    // How fast the transfer is moving now; null unless it is running and has run for a second.
    long? BytesPerSecond = null,
    // The group it came with; null for a transfer queued on its own.
    Guid? GroupId = null);

/// <summary>The groups with at least one transfer in any of these states, most recently changed first.</summary>
public sealed record TransferGroupListRequest(
    int ContractVersion,
    TransferQueueState[] States,
    int MaximumGroups = TransferQueueIpcLimits.MaximumGroups)
{
    public bool HasValidBounds =>
        ContractVersion > 0 &&
        States is not null &&
        States.Length is >= 1 and <= TransferQueueIpcLimits.MaximumStateFilters &&
        States.All(Enum.IsDefined) &&
        States.Distinct().Count() == States.Length &&
        MaximumGroups is >= 1 and <= TransferQueueIpcLimits.MaximumGroups;
}

public sealed record TransferGroupListResponse(
    int ContractVersion,
    TransferGroupSummary[] Groups,
    StorageIpcFailure? Failure = null);

/// <summary>
/// One group as a whole: how many of its transfers are in each state, whatever the tab, and how
/// many bytes it holds and has copied. Bytes of a running transfer count once it has finished.
/// </summary>
public sealed record TransferGroupSummary(
    TransferQueueGroup Group,
    TransferQueueOperation Operation,
    Guid SourceConnectionId,
    Guid DestinationConnectionId,
    Dictionary<TransferQueueState, int> StateCounts,
    long ExpectedBytes,
    long CompletedBytes,
    DateTimeOffset UpdatedUtc,
    // Every running transfer of the group together; null when none can say yet.
    long? BytesPerSecond = null);

/// <summary>A job's transfers by the folder each came with, for its details.</summary>
public sealed record TransferGroupFoldersRequest(
    int ContractVersion,
    Guid GroupId,
    int MaximumFolders = TransferQueueIpcLimits.MaximumGroupFolders)
{
    public bool HasValidBounds =>
        ContractVersion > 0 && GroupId != Guid.Empty &&
        MaximumFolders is >= 1 and <= TransferQueueIpcLimits.MaximumGroupFolders;
}

public sealed record TransferGroupFoldersResponse(
    int ContractVersion,
    Guid GroupId,
    TransferGroupFolderSummary[] Folders,
    StorageIpcFailure? Failure = null);

/// <summary>
/// One folder of a job, counted by state, with its bytes; an empty name is the loose files dropped
/// beside the folders. Bytes of a running transfer count once it has finished.
/// </summary>
public sealed record TransferGroupFolderSummary(
    string Name,
    Dictionary<TransferQueueState, int> StateCounts,
    long ExpectedBytes,
    long CompletedBytes);

[JsonConverter(typeof(JsonStringEnumConverter<TransferGroupAction>))]
public enum TransferGroupAction
{
    /// <summary>Cancels every transfer of the group that can still be cancelled.</summary>
    Cancel,

    /// <summary>Queues again every transfer of the group that failed or was cancelled.</summary>
    Retry
}

public sealed record TransferGroupMutationRequest(int ContractVersion, Guid GroupId, TransferGroupAction Action)
{
    public bool HasValidBounds => ContractVersion > 0 && GroupId != Guid.Empty && Enum.IsDefined(Action);
}

/// <summary>How many of the group's transfers the action was applied to, or was asked of.</summary>
public sealed record TransferGroupMutationResponse(
    int ContractVersion,
    Guid GroupId,
    int Affected,
    StorageIpcFailure? Failure = null);
