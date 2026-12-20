namespace StorageHub.Agent.Transfers;

/// <summary>
/// How many transfers may run: in all and on any one connection, and whether the agent tunes the
/// total itself between <see cref="Minimum"/> and <see cref="Maximum"/>. What the transfer queue
/// takes while it runs, from <see cref="TransferQueueAgentSubsystem.ApplyConcurrency"/>.
/// </summary>
public sealed record TransferConcurrencyLimits(bool Adaptive, int Minimum, int Maximum, int PerConnection)
{
    /// <summary>The most any of the limits may be: the queue toolbar's manual override ceiling.</summary>
    public const int Ceiling = AdaptiveConcurrencyController.AbsoluteMaximum;

    public bool HasValidBounds =>
        Minimum is >= 1 and <= Ceiling &&
        Maximum is >= 1 and <= Ceiling &&
        Minimum <= Maximum &&
        PerConnection is >= 1 and <= Ceiling;

    internal void Validate()
    {
        if (!HasValidBounds)
        {
            throw new ArgumentOutOfRangeException(
                nameof(TransferConcurrencyLimits),
                $"Transfer concurrency limits must be ordered between 1 and {Ceiling}.");
        }
    }
}
