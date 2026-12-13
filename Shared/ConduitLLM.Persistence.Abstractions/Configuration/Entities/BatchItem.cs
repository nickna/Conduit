namespace ConduitLLM.Configuration.Entities;

public enum BatchItemOutcome { Pending = 0, Succeeded = 1, Failed = 2, Cancelled = 3, Expired = 4 }

/// <summary>Manifest entry and write-once result. Request and response bodies stay in object storage.</summary>
public sealed class BatchItem
{
    public required string JobId { get; init; }
    public required string CustomId { get; init; }
    public int LineNumber { get; init; }
    public BatchItemOutcome Outcome { get; set; }
    public string? UsageJson { get; set; }
    public string? ResultDigest { get; set; }
    public decimal? Cost { get; set; }
    public int? RequestLogId { get; set; }
}
