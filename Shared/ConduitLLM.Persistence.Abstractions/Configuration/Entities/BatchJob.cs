namespace ConduitLLM.Configuration.Entities;

// Submitting is persisted before the remote create. A reclaimed job in this state
// needs reconciliation if the provider's job ID was never recorded.
public enum BatchJobState
{
    Ready = 0, Submitting = 1, Polling = 2, Finalizing = 3,
    Completed = 4, Failed = 5, Cancelled = 6, Expired = 7, NeedsReconciliation = 8
}

public enum BatchSettlementState { Pending = 0, Reserved = 1, Settled = 2, NeedsReconciliation = 3 }

/// <summary>Durable work record. Route, ownership and pricing are snapshots taken at admission.</summary>
public sealed class BatchJob
{
    public required string Id { get; init; }
    public int VirtualKeyId { get; init; }
    public int VirtualKeyGroupId { get; init; }
    public required string InputFileId { get; init; }
    public string? OutputFileId { get; set; }
    public string? ErrorFileId { get; set; }
    public required string ModelAlias { get; init; }
    public int MappingId { get; init; }
    public int ProviderId { get; init; }
    public ProviderType ProviderType { get; init; }
    public short ProviderAccountGroup { get; init; }
    public int ProviderKeyCredentialId { get; init; }
    // All three are null only for jobs admitted before account and token policy pinning.
    // Never reconstruct them from mutable provider configuration during an upgrade.
    public string? AccountFingerprint { get; init; }
    public int? MaximumOutputTokens { get; init; }
    public int? DefaultOutputTokens { get; init; }
    public required string ProviderModel { get; init; }
    public required string Endpoint { get; init; }
    public required string CompletionWindow { get; init; }
    public required string PricingJson { get; init; }
    public required string BillingRequestId { get; init; }
    public string? IdempotencyKeyHash { get; init; }
    public string? PayloadHash { get; init; }
    public string? MetadataJson { get; init; }
    public string? ProgressJson { get; set; }
    public string? ProviderInputFileId { get; set; }
    public string? ProviderJobId { get; set; }
    public string? ProviderOutputFileId { get; set; }
    public string? ProviderErrorFileId { get; set; }
    public BatchJobState State { get; set; }
    public BatchSettlementState Settlement { get; set; }
    public decimal ReservedAmount { get; set; }
    public decimal? SettledAmount { get; set; }
    public DateTime? BilledAt { get; set; }
    public int TotalCount { get; set; }
    public int CompletedCount { get; set; }
    public int FailedCount { get; set; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? CancellationRequestedAt { get; set; }
    public DateTime? NextActionAt { get; set; }
    public string? LeaseOwner { get; set; }
    public Guid? LeaseToken { get; set; }
    public DateTime? LeaseExpiresAt { get; set; }
}
