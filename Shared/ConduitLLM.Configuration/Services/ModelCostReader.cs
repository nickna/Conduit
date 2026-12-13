using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Extensions;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Configuration.Utilities;
using ConduitLLM.Persistence.Interfaces;

using Microsoft.Extensions.Logging;

namespace ConduitLLM.Configuration.Services;

/// <summary>Loads complete, active prices for managed billing lookups.</summary>
public class ModelCostReader : IModelCostReader, IModelCostScheduleReader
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
    public async Task<ModelCost?> GetCostForModelAsync(string modelId, CancellationToken cancellationToken = default) =>
        (await SelectForModelAsync(modelId, TimeProvider.System, cancellationToken)).Price;

    /// <inheritdoc />
    public async Task<ModelCostSelection> SelectForModelAsync(
        string modelId, TimeProvider clock, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(modelId))
        {
            throw new ArgumentException("Model ID cannot be empty", nameof(modelId));
        }

        // Older read-only repositories only expose paged catalog reads.
        var candidates = _prices is IModelCostCandidates targeted
            ? await targeted.GetCandidatesAsync(modelId, cancellationToken)
            : (await ReadAllAsync(cancellationToken)).Where(cost => cost.ModelProviderTypeAssociations
                .Any(link => link.IsEnabled && link.Identifier == modelId)).ToList();
        var now = clock.GetUtcNow().UtcDateTime;
        var modelCost = candidates
            .Where(cost => cost.IsEffectiveAt(now))
            .OrderByDescending(cost => cost.Priority)
            .ThenByDescending(cost => cost.EffectiveDate)
            .FirstOrDefault();

        if (modelCost == null)
        {
            _logger.LogDebug("No model cost found for identifier: {ModelId}", LoggingSanitizer.S(modelId));
        }

        // The winner can change before its own expiry. At equal priority a
        // later effective date wins, including at the precise activation instant.
        var refreshAt = modelCost?.ExpiryDate;
        foreach (var candidate in candidates)
        {
            if (candidate.EffectiveDate <= now || (modelCost is not null && candidate.Priority < modelCost.Priority))
                continue;
            if (candidate.NextTransitionAfter(now) is { } start && (refreshAt is null || start < refreshAt))
                refreshAt = start;
        }
        return new(modelCost, refreshAt);
    }

    /// <inheritdoc />
    public async Task<ModelCost?> GetCostByIdAsync(int modelCostId, CancellationToken cancellationToken = default) =>
        (await SelectByIdAsync(modelCostId, TimeProvider.System, cancellationToken)).Price;

    /// <inheritdoc />
    public async Task<ModelCostSelection> SelectByIdAsync(
        int id, TimeProvider clock, CancellationToken cancellationToken)
    {
        var cost = await _prices.GetByIdAsync(id, cancellationToken);
        var selection = ModelCostSelection.At(cost, clock.GetUtcNow().UtcDateTime);
        if (selection.Price is null)
            _logger.LogDebug("No currently active model cost for ID {ModelCostId}", id);
        return selection;
    }
}
