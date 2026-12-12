using ConduitLLM.Functions.Entities;
using ConduitLLM.Functions.Interfaces;
using ConduitLLM.Functions.Utilities;
using ConduitLLM.Persistence.Interfaces;

using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ConduitLLM.Functions.Services;

/// <summary>Cached request-time function pricing over the scalar persistence store.</summary>
public sealed class StoreBackedFunctionCostService : IFunctionCostReader
{
    private readonly IFunctionPricingRuntimeStore _store;
    private readonly FunctionCostCache _cache;

    public StoreBackedFunctionCostService(
        IFunctionPricingRuntimeStore store,
        IMemoryCache memoryCache,
        ILogger<StoreBackedFunctionCostService> logger,
        [FromKeyedServices(FunctionCostService.DistributedCacheKey)] IDistributedCache? distributedCache = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        ArgumentNullException.ThrowIfNull(logger);
        _cache = new FunctionCostCache(memoryCache, distributedCache, logger);
    }

    public Task<FunctionCost?> GetCostForConfigurationAsync(
        int functionConfigurationId, CancellationToken cancellationToken = default) =>
        _cache.GetConfigurationCostAsync(functionConfigurationId, LoadConfigurationCostAsync, cancellationToken);

    private Task<FunctionCost?> LoadConfigurationCostAsync(int id, CancellationToken cancellationToken) =>
        _store.FindEligibleCostAsync(id, DateTime.UtcNow, cancellationToken);

    public Task ClearCacheAsync() => _cache.ClearAsync();
}
