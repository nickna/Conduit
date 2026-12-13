namespace ConduitLLM.Configuration.Entities;

/// <summary>
/// Keep both billing identities available until settlement. The key may move to
/// another group, so these references are independent of its current membership.
/// </summary>
public sealed class BatchBillingOwner
{
    public required string JobId { get; init; }
    public int VirtualKeyId { get; init; }
    public int VirtualKeyGroupId { get; init; }
}
