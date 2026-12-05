using System.Text.Json;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Persistence.Interfaces;

using Microsoft.Extensions.Logging;

namespace ConduitLLM.Providers;

/// <summary>Common route selection before chat affinity or batch account pinning.</summary>
internal sealed class ChatRouteSelection(
    IModelProviderMappingService mappings,
    Func<IGlobalSettingsCacheService?> resolveSettings,
    IModelRoutePolicyReader? routePolicyReader,
    IModelProviderMappingRuntimeStore? runtimeMappingStore,
    ILogger logger)
{
    internal static bool IsConfigured(ModelProviderMapping mapping) =>
        mapping.IsEnabled && mapping.Provider?.IsEnabled == true && mapping.ModelProviderTypeAssociation?.IsEnabled == true;

    internal async Task<IReadOnlyList<ModelProviderMapping>> GetMappingsAsync(string alias) =>
        (await mappings.GetMappingsByModelAliasAsync(alias)).Where(IsConfigured).ToArray();

    internal static IReadOnlyList<ProviderKeyCredential> EnabledCredentials(IEnumerable<ProviderKeyCredential> credentials) =>
        credentials.Where(key => key.IsEnabled).OrderByDescending(key => key.IsPrimary).ThenBy(key => key.Id).ToArray();

    internal async Task<(bool RoutingEnabled, ModelRoutePolicy Policy, IReadOnlyList<ScoredRoute> Routes)> RankAsync(
        string alias, IReadOnlyList<ModelProviderMapping> configured, CancellationToken ct,
        IReadOnlyDictionary<int, decimal>? estimatedCosts = null)
    {
        var settings = resolveSettings();
        var switchValue = settings is null ? null : await settings.GetSettingValueAsync("Routing.Chat.Enabled");
        var routingEnabled = !bool.TryParse(switchValue, out var enabled) || enabled;
        var policy = await GetRoutePolicyAsync(alias, ct);
        if (!routingEnabled)
        {
            // Legacy routing uses only the first configured ID. Chat rechecks its circuit
            // when attempting the request. Batch checks before pinning the account.
            var first = configured.MinBy(mapping => mapping.Id);
            return (false, policy, first is null ? [] : [new ScoredRoute(first, 0.5m)]);
        }

        if (logger.IsEnabled(LogLevel.Debug))
        {
            foreach (var mapping in configured.Where(mapping => !RouteCircuitRegistry.IsAvailable(mapping.Id)))
            {
                logger.LogDebug(
                    "Excluding provider mapping {MappingId} for model {ModelAlias} because its route circuit is open or a recovery probe is already in progress",
                    mapping.Id, alias);
            }
        }
        return (true, policy, BalancedRouteScorer.Score(configured, policy, estimatedCosts));
    }

    private async Task<ModelRoutePolicy> GetRoutePolicyAsync(string alias, CancellationToken cancellationToken)
    {
        if (runtimeMappingStore is not null)
        {
            var persisted = await runtimeMappingStore.GetRoutePolicyAsync(alias, cancellationToken);
            if (persisted is not null && persisted.IsEnabled)
            {
                return new ModelRoutePolicy
                {
                    Id = persisted.Id,
                    ModelAlias = persisted.ModelAlias,
                    Strategy = persisted.Strategy,
                    CostWeight = persisted.CostWeight,
                    SpeedWeight = persisted.SpeedWeight,
                    QualityWeight = persisted.QualityWeight,
                    CacheAffinityEnabled = persisted.CacheAffinityEnabled,
                    AffinityTtlSeconds = persisted.AffinityTtlSeconds,
                    MaxAffinityScorePenalty = persisted.MaxAffinityScorePenalty,
                    IsEnabled = persisted.IsEnabled,
                    CreatedAt = persisted.CreatedAt,
                    UpdatedAt = persisted.UpdatedAt
                };
            }
        }
        else if (routePolicyReader is not null)
        {
            var persisted = await routePolicyReader.GetByAliasAsync(alias, cancellationToken);
            if (persisted is not null && persisted.IsEnabled) return persisted;
        }
        var result = new ModelRoutePolicy { ModelAlias = alias };
        var settings = resolveSettings();
        var json = settings is null ? null : await settings.GetSettingValueAsync("Routing.Defaults");
        if (string.IsNullOrWhiteSpace(json)) return result;

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.TryGetProperty("costWeight", out var cost)) result.CostWeight = cost.GetDecimal();
            if (root.TryGetProperty("speedWeight", out var speed)) result.SpeedWeight = speed.GetDecimal();
            if (root.TryGetProperty("qualityWeight", out var quality)) result.QualityWeight = quality.GetDecimal();
            if (root.TryGetProperty("cacheAffinityEnabled", out var affinity)) result.CacheAffinityEnabled = affinity.GetBoolean();
            if (root.TryGetProperty("affinityTtlSeconds", out var ttl)) result.AffinityTtlSeconds = ttl.GetInt32();
            if (root.TryGetProperty("maxAffinityScorePenalty", out var penalty)) result.MaxAffinityScorePenalty = penalty.GetDecimal();
        }
        catch (JsonException exception)
        {
            logger.LogError(exception, "Invalid Routing.Defaults configuration; using built-in defaults");
        }
        return result;
    }
}
