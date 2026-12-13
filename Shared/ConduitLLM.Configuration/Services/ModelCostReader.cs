using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Extensions;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Utilities;

using Microsoft.Extensions.Logging;

namespace ConduitLLM.Configuration.Services;

/// <summary>Loads complete, active prices for managed billing lookups.</summary>
public class ModelCostReader : IModelCostReader
{
    private readonly IReadOnlyRepository<ModelCost, int> _prices;
    private protected readonly ILogger<ModelCostReader> _logger;

    public ModelCostReader(IReadOnlyRepository<ModelCost, int> modelCostRepository, ILogger<ModelCostReader> logger)
    {
        _prices = modelCostRepository ?? throw new ArgumentNullException(nameof(modelCostRepository));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    private protected Task<List<ModelCost>> ReadAllAsync(CancellationToken cancellationToken) =>
        RepositoryPaginationExtensions.GetAllViaPaginationAsync(
            _prices.GetPaginatedAsync, cancellationToken: cancellationToken);

    /// <inheritdoc />
    public async Task<ModelCost?> GetCostForModelAsync(string modelId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(modelId))
        {
            throw new ArgumentException("Model ID cannot be empty", nameof(modelId));
        }

        var allCosts = await ReadAllAsync(cancellationToken);

        // Find a cost where one of its associated ModelProviderTypeAssociations has this identifier
        var now = DateTime.UtcNow;
        var modelCost = allCosts
            .Where(cost => cost.IsActive && cost.EffectiveDate <= now)
            .Where(cost => !cost.ExpiryDate.HasValue || cost.ExpiryDate.Value > now)
            .Where(cost => cost.ModelProviderTypeAssociations.Any(assoc =>
                assoc.Identifier == modelId && assoc.IsEnabled))
            .OrderByDescending(cost => cost.Priority)
            .ThenByDescending(cost => cost.EffectiveDate)
            .FirstOrDefault();

        if (modelCost == null)
        {
            _logger.LogDebug("No model cost found for identifier: {ModelId}", LoggingSanitizer.S(modelId));
        }

        return modelCost;
    }

    /// <inheritdoc />
    public async Task<ModelCost?> GetCostByIdAsync(int modelCostId, CancellationToken cancellationToken = default)
    {
        var modelCost = await _prices.GetByIdAsync(modelCostId, cancellationToken);

        if (modelCost == null)
        {
            _logger.LogDebug("No model cost found for ID: {ModelCostId}", modelCostId);
            return null;
        }

        // Validate the cost is active and within date range
        var now = DateTime.UtcNow;
        if (!modelCost.IsActive || modelCost.EffectiveDate > now ||
            (modelCost.ExpiryDate.HasValue && modelCost.ExpiryDate.Value <= now))
        {
            _logger.LogDebug("Model cost ID {ModelCostId} exists but is not active or outside date range", modelCostId);
            return null;
        }

        return modelCost;
    }
}
