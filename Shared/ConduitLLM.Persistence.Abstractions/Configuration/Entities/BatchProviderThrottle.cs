namespace ConduitLLM.Configuration.Entities;

/// <summary>Earliest time any Gateway replica may start another batch operation for this provider.</summary>
public sealed class BatchProviderThrottle
{
    public int ProviderId { get; init; }
    public DateTime NextAllowedAt { get; set; }
}
