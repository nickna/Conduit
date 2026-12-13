using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;

using Microsoft.Extensions.Logging;

namespace ConduitLLM.Configuration.Services;

/// <summary>Manages the complete model price catalog through the repository.</summary>
public class ModelCostService : ModelCostReader, IModelCostService
{
    private readonly IModelCostRepository _modelCostRepository;

    public ModelCostService(IModelCostRepository modelCostRepository, ILogger<ModelCostService> logger)
        : base(modelCostRepository, logger)
    {
        _modelCostRepository = modelCostRepository;
    }

    /// <summary>Preserves the constructor used by existing management clients and probes.</summary>
    public ModelCostService(
        IModelCostRepository modelCostRepository,
        IModelProviderMappingRepository modelProviderMappingRepository,
        ILogger<ModelCostService> logger)
        : this(modelCostRepository, logger)
    {
        ArgumentNullException.ThrowIfNull(modelProviderMappingRepository);
    }

    /// <inheritdoc />
    public Task<List<ModelCost>> ListModelCostsAsync(CancellationToken cancellationToken = default) =>
        ReadAllAsync(cancellationToken);

    /// <inheritdoc />
    public async Task AddModelCostAsync(ModelCost modelCost, CancellationToken cancellationToken = default)
    {
        if (modelCost == null)
        {
            throw new ArgumentNullException(nameof(modelCost));
        }

        modelCost.CreatedAt = DateTime.UtcNow;
        modelCost.UpdatedAt = DateTime.UtcNow;

        await _modelCostRepository.CreateAsync(modelCost, cancellationToken);
        _logger.LogInformation("Created model cost {CostName} (ID: {CostId}) with input={InputCost}/M, output={OutputCost}/M",
            modelCost.CostName, modelCost.Id, modelCost.InputCostPerMillionTokens, modelCost.OutputCostPerMillionTokens);
    }

    /// <inheritdoc />
    public async Task<bool> UpdateModelCostAsync(ModelCost modelCost, CancellationToken cancellationToken = default)
    {
        if (modelCost == null)
        {
            throw new ArgumentNullException(nameof(modelCost));
        }

        var existingCost = await _modelCostRepository.GetByIdAsync(modelCost.Id, cancellationToken);

        if (existingCost == null)
        {
            _logger.LogWarning("Attempted to update non-existent model cost {ModelCostId}", modelCost.Id);
            return false;
        }

        // Update properties
        existingCost.CostName = modelCost.CostName;
        existingCost.PricingModel = modelCost.PricingModel;
        existingCost.PricingConfiguration = modelCost.PricingConfiguration;
        existingCost.InputCostPerMillionTokens = modelCost.InputCostPerMillionTokens;
        existingCost.OutputCostPerMillionTokens = modelCost.OutputCostPerMillionTokens;
        existingCost.EmbeddingCostPerMillionTokens = modelCost.EmbeddingCostPerMillionTokens;
        existingCost.ModelType = modelCost.ModelType;
        existingCost.IsActive = modelCost.IsActive;
        existingCost.EffectiveDate = modelCost.EffectiveDate;
        existingCost.ExpiryDate = modelCost.ExpiryDate;
        existingCost.Description = modelCost.Description;
        existingCost.Priority = modelCost.Priority;
        existingCost.BatchProcessingMultiplier = modelCost.BatchProcessingMultiplier;
        existingCost.SupportsBatchProcessing = modelCost.SupportsBatchProcessing;
        existingCost.CachedInputCostPerMillionTokens = modelCost.CachedInputCostPerMillionTokens;
        existingCost.CachedInputWriteCostPerMillionTokens = modelCost.CachedInputWriteCostPerMillionTokens;
        existingCost.CostPerSearchUnit = modelCost.CostPerSearchUnit;
        existingCost.AudioCostPerMinute = modelCost.AudioCostPerMinute;
        existingCost.AudioCostPerThousandCharacters = modelCost.AudioCostPerThousandCharacters;
        existingCost.ReasoningCostPerMillionTokens = modelCost.ReasoningCostPerMillionTokens;
        existingCost.UpdatedAt = DateTime.UtcNow;

        var result = await _modelCostRepository.UpdateAsync(existingCost, cancellationToken);
        if (result)
        {
            _logger.LogInformation("Updated model cost {CostName} (ID: {ModelCostId})", existingCost.CostName, modelCost.Id);
        }
        return result;
    }

    /// <inheritdoc />
    public async Task<bool> DeleteModelCostAsync(int id, CancellationToken cancellationToken = default)
    {
        var result = await _modelCostRepository.DeleteAsync(id, cancellationToken);
        if (result)
        {
            _logger.LogInformation("Deleted model cost {ModelCostId}", id);
        }
        else
        {
            _logger.LogWarning("Attempted to delete non-existent model cost {ModelCostId}", id);
        }
        return result;
    }

    /// <inheritdoc />
    public Task ClearCacheAsync(CancellationToken cancellationToken = default)
    {
        // No-op: caching is handled by the FusionModelCostService decorator
        return Task.CompletedTask;
    }
}
