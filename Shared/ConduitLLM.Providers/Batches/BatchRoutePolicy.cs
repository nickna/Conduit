using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Persistence.Interfaces;

using Microsoft.Extensions.Logging;

namespace ConduitLLM.Providers.Batches;

/// <summary>Ranks a whole file once, without chat affinity, client creation or recovery probe claims.</summary>
public sealed class BatchRoutePolicy(
    IModelProviderMappingService mappings,
    ILogger<BatchRoutePolicy> logger,
    IGlobalSettingsCacheService? settings = null,
    IModelRoutePolicyReader? routePolicyReader = null,
    IModelProviderMappingRuntimeStore? runtimeMappingStore = null)
{
    private readonly ChatRouteSelection _selection = new(mappings, () => settings, routePolicyReader, runtimeMappingStore, logger);

    public async Task<IReadOnlyList<ModelProviderMapping>> GetMappingsAsync(string alias, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var configured = await _selection.GetMappingsAsync(alias);
        ct.ThrowIfCancellationRequested();
        return configured;
    }

    public static IReadOnlyList<ProviderKeyCredential> EnabledCredentials(IEnumerable<ProviderKeyCredential> credentials) =>
        ChatRouteSelection.EnabledCredentials(credentials);

    /// <summary>Only mappings with a batch estimate participate. Never substitute ordinary token prices.</summary>
    public async Task<IReadOnlyList<ModelProviderMapping>> OrderAsync(string alias, IReadOnlyList<ModelProviderMapping> eligible,
        IReadOnlyDictionary<int, decimal> estimatedCosts, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var priced = eligible.Where(mapping => ChatRouteSelection.IsConfigured(mapping) && estimatedCosts.ContainsKey(mapping.Id)).ToArray();
        if (priced.Length == 0) return [];

        var (_, _, routes) = await _selection.RankAsync(alias, priced, ct, estimatedCosts);
        ct.ThrowIfCancellationRequested();
        return routes.Where(route => RouteCircuitRegistry.IsAvailable(route.Mapping.Id)).Select(route => route.Mapping).ToArray();
    }
}
