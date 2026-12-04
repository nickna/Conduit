using System.Text.Json.Serialization;

namespace ConduitLLM.Persistence;

/// <summary>Frozen token rates per million for a batch. Monetary amounts are USD.</summary>
public sealed record BatchPricingSnapshot(
    [property: JsonRequired] decimal InputPerMillion,
    [property: JsonRequired] decimal OutputPerMillion,
    [property: JsonRequired] decimal Multiplier,
    decimal? CachedInputPerMillion = null,
    decimal? CacheWritePerMillion = null,
    bool TrustProviderCost = false,
    decimal ProviderCostMarkup = 1m,
    int? ModelCostId = null);

/// <summary>Normalized accounting evidence. No provider payload or prompt text belongs here.</summary>
public sealed record BatchItemUsage(
    [property: JsonRequired] int InputTokens,
    [property: JsonRequired] int OutputTokens,
    int CachedInputTokens = 0,
    int CacheWriteTokens = 0,
    decimal? ProviderReportedCost = null);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(BatchPricingSnapshot))]
[JsonSerializable(typeof(BatchItemUsage))]
public partial class BatchAccountingJsonContext : JsonSerializerContext;
