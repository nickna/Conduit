using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;

using ConduitLLM.Configuration.Entities;

namespace ConduitLLM.Configuration.DTOs;

[JsonNumberHandling(JsonNumberHandling.Strict)]
public record RoutePolicyDto
{
    public string ModelAlias { get; init; } = string.Empty;
    public string Strategy { get; init; } = "Balanced";
    [Range(0, 1)] public decimal CostWeight { get; init; } = 0.40m;
    [Range(0, 1)] public decimal SpeedWeight { get; init; } = 0.30m;
    [Range(0, 1)] public decimal QualityWeight { get; init; } = 0.30m;
    public bool CacheAffinityEnabled { get; init; } = true;
    [Range(1, 86400)] public int AffinityTtlSeconds { get; init; } = 1800;
    [Range(0, 1)] public decimal MaxAffinityScorePenalty { get; init; } = 0.10m;
    public bool IsEnabled { get; init; } = true;

    public virtual string? ValidationError()
    {
        if (!string.Equals(Strategy, "Balanced", StringComparison.OrdinalIgnoreCase))
            return "The routing strategy must be Balanced.";
        if (CostWeight is < 0 or > 1 || SpeedWeight is < 0 or > 1 || QualityWeight is < 0 or > 1)
            return "Route score weights must be between 0 and 1.";
        if (CostWeight + SpeedWeight + QualityWeight == 0)
            return "At least one route score weight must be positive.";
        if (AffinityTtlSeconds is < 1 or > 86400)
            return "Affinity TTL must be between 1 and 86400 seconds.";
        if (MaxAffinityScorePenalty is < 0 or > 1)
            return "Maximum affinity score penalty must be between 0 and 1.";
        return null;
    }

    public void ApplyTo(ModelRoutePolicy policy)
    {
        policy.Strategy = "Balanced";
        policy.CostWeight = CostWeight;
        policy.SpeedWeight = SpeedWeight;
        policy.QualityWeight = QualityWeight;
        policy.CacheAffinityEnabled = CacheAffinityEnabled;
        policy.AffinityTtlSeconds = AffinityTtlSeconds;
        policy.MaxAffinityScorePenalty = MaxAffinityScorePenalty;
    }
}

/// <summary>The policy document stored in Routing.Defaults. The switch has its own key.</summary>
[JsonNumberHandling(JsonNumberHandling.Strict)]
public record RoutingDefaults : RoutePolicyDto
{
    public int MappingPriority { get; init; } = 100;
    [Range(0.1, 2.0)] public decimal MappingWeight { get; init; } = 1.0m;

    public override string? ValidationError() =>
        base.ValidationError() ?? (MappingWeight is < 0.1m or > 2m ? "Mapping weight must be between 0.1 and 2." : null);
}

[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed record RoutingDefaultsDto : RoutingDefaults
{
    public const string DefaultsKey = "Routing.Defaults";
    public const string SwitchKey = "Routing.Chat.Enabled";

    public bool ChatRoutingEnabled { get; init; } = true;

    // Serialize the base contract so a structured edit never writes a second copy of the switch.
    public string SerializePolicy() => JsonSerializer.Serialize(this, RoutingSettingsJsonContext.Default.RoutingDefaults);

    /// <summary>Return a complete fallback policy on bad persisted data. Writers must reject any error.</summary>
    public static RoutingDefaultsDto Read(string? json, string? switchValue, out string? error)
    {
        error = null;
        RoutingDefaultsDto? policy = null;
        if (json is not null)
        {
            try
            {
                policy = JsonSerializer.Deserialize(json, RoutingSettingsJsonContext.Default.RoutingDefaultsDto);
                error = policy is null ? "Routing defaults must be a JSON object." : policy.ValidationError();
            }
            catch (JsonException)
            {
                error = "Routing defaults must be a JSON object with valid routing field types.";
            }
        }

        if (policy is null || error is not null)
            policy = new RoutingDefaultsDto();

        // Older documents contain chatRoutingEnabled. It never controlled Gateway routing.
        return policy with { ChatRoutingEnabled = !bool.TryParse(switchValue, out var enabled) || enabled };
    }
}

[JsonSourceGenerationOptions(
    GenerationMode = JsonSourceGenerationMode.Metadata,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(RoutingDefaults))]
[JsonSerializable(typeof(RoutingDefaultsDto))]
internal partial class RoutingSettingsJsonContext : JsonSerializerContext;
