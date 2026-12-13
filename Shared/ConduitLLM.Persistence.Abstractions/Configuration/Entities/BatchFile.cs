namespace ConduitLLM.Configuration.Entities;

public enum BatchFilePurpose { Input = 0, Output = 1, Error = 2 }

/// <summary>Private object metadata. Deleted rows retain job history and cannot be reused.</summary>
public sealed class BatchFile
{
    public required string Id { get; init; }
    public int VirtualKeyId { get; init; }
    public BatchFilePurpose Purpose { get; init; }
    public required string ObjectKey { get; init; }
    public required string FileName { get; init; }
    public long SizeBytes { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime ExpiresAt { get; init; }
    public DateTime? DeletedAt { get; set; }
}
