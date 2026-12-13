using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Caching;
using ConduitLLM.Core.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ZiggyCreatures.Caching.Fusion;

namespace ConduitLLM.Core.Services;

/// <summary>Adds catalog operations and post-write invalidation to managed pricing reads.</summary>
public sealed class FusionModelCostService : FusionModelCostReader, IModelCostService
{
    private readonly IModelCostService _management;
    private readonly IModelMappingCacheInvalidator? _mappings;
    private readonly ICachedPricingRulesService? _rules;
    private readonly IDiscoveryCacheService? _discovery;

    /// <summary>Creates the cache decorator with the selected loader and lookup profile.</summary>
    public FusionModelCostService(IModelCostService inner,
        [FromKeyedServices(ApplicationCacheOptions.ServiceKey)] IFusionCache cache,
        ApplicationCacheOptions options, ApplicationCacheGeneration generation, TimeProvider clock,
        ILogger<FusionModelCostService> logger,
        IModelMappingCacheInvalidator? mappings = null, ICachedPricingRulesService? rules = null,
        IDiscoveryCacheService? discovery = null, ModelCostCacheProfile profile = ModelCostCacheProfile.Complete)
        : base(inner, cache, options, generation, clock, logger, profile)
    {
        _management = inner;
        _mappings = mappings;
        _rules = rules;
        _discovery = discovery;
    }

    public Task<List<ModelCost>> ListModelCostsAsync(CancellationToken cancellationToken = default) =>
        ReadListAsync(_management.ListModelCostsAsync, cancellationToken);

    public async Task AddModelCostAsync(ModelCost value, CancellationToken cancellationToken = default)
    {
        await _management.AddModelCostAsync(value, cancellationToken);
        await InvalidateAfterWriteAsync(cancellationToken);
    }

    public async Task<bool> UpdateModelCostAsync(ModelCost value, CancellationToken cancellationToken = default)
    {
        var changed = await _management.UpdateModelCostAsync(value, cancellationToken);
        if (changed) await InvalidateAfterWriteAsync(cancellationToken);
        return changed;
    }

    public async Task<bool> DeleteModelCostAsync(int id, CancellationToken cancellationToken = default)
    {
        var changed = await _management.DeleteModelCostAsync(id, cancellationToken);
        if (changed) await InvalidateAfterWriteAsync(cancellationToken);
        return changed;
    }

    private async Task InvalidateAfterWriteAsync(CancellationToken token)
    {
        await ClearCacheAsync(token);
        if (_mappings is not null) await _mappings.InvalidateAsync(token);
        if (_rules is not null) await _rules.InvalidateAllAsync(token);
        if (_discovery is not null) await _discovery.InvalidateAllDiscoveryAsync(token);
    }
}
