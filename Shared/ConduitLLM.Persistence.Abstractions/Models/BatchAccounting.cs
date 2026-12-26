using System.Text.Json.Serialization;

namespace ConduitLLM.Persistence;

/// <summary>USD ceilings after rounding to the ledger's eight fractional digits.</summary>
public static class BatchAmountLimits
{
    public const decimal MaxItem = 9_999.99999999m; // RequestLogs.Cost numeric(12,8)
    public const decimal MaxTotal = long.MaxValue / 100_000_000m; // signed spend reservation units
    public const decimal MaxProviderEvidence = 9_999_999_999.99999999m; // provider cost and markup numeric(18,8)
}

/// <summary>Frozen token rates per million for a batch. Monetary amounts are USD.</summary>
public sealed record BatchPricingSnapshot(
    [property: JsonRequired] decimal InputPerMillion,
    [property: JsonRequired] decimal OutputPerMillion,
    [property: JsonRequired] decimal Multiplier,
    decimal? CachedInputPerMillion = null,
    decimal? CacheWritePerMillion = null,
    bool TrustProviderCost = false,
    decimal ProviderCostMarkup = 1m,
    int? ModelCostId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? ReasoningPerMillion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MaximumInputTokens = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BatchStandardCacheRates? StandardCacheRates = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? SubscriptionDiscountPctV1 = null);

/// <summary>Ordinary cache rates for a provider with different batch cache treatment. A null rate uses regular input pricing.</summary>
public sealed record BatchStandardCacheRates(decimal? ReadPerMillion, decimal? WritePerMillion);

/// <summary>Normalized accounting evidence. No provider payload or prompt text belongs here.</summary>
public sealed record BatchItemUsage(
    [property: JsonRequired] int InputTokens,
    [property: JsonRequired] int OutputTokens,
    int CachedInputTokens = 0,
    int CacheWriteTokens = 0,
    decimal? ProviderReportedCost = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ReasoningTokens = null);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(BatchPricingSnapshot))]
[JsonSerializable(typeof(BatchItemUsage))]
public partial class BatchAccountingJsonContext : JsonSerializerContext;
