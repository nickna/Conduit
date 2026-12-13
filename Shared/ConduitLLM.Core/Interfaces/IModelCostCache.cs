using ConduitLLM.Core.Events;
using ConduitLLM.Core.Models;

namespace ConduitLLM.Core.Interfaces
{
    /// <summary>Queues only legacy Redis cleanup after the required billing caches have expired.</summary>
    public interface ILegacyModelCostInvalidationQueue
    {
        Task QueueLegacyModelCostAsync(ModelCostChanged change);
    }

    /// <summary>
    /// Invalidates legacy Redis model costs and reports their statistics.
    /// Current pricing lookups go through IModelCostService.
    /// </summary>
    public interface IModelCostCache
    {
        /// <summary>
        /// Invalidate a specific Model Cost in cache
        /// </summary>
        /// <param name="modelCostId">The model cost ID to invalidate</param>
        Task InvalidateModelCostAsync(int modelCostId);

        /// <summary>Evict a group of IDs locally without publishing another Redis message.</summary>
        Task InvalidateModelCostsAsync(IReadOnlySet<int> modelCostIds);

        /// <summary>
        /// Invalidate Model Cost by pattern
        /// </summary>
        /// <param name="modelIdPattern">The model ID pattern to invalidate</param>
        Task InvalidateModelCostByPatternAsync(string modelIdPattern);

        /// <summary>
        /// Clear all Model Cost entries from cache
        /// Used when bulk changes occur or during system reinitialization
        /// </summary>
        Task ClearAllModelCostsAsync();

        /// <summary>
        /// Get cache performance statistics
        /// </summary>
        Task<CacheStats> GetStatsAsync();
    }
}
