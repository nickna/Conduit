using ConduitLLM.Configuration.Entities;

namespace ConduitLLM.Configuration.Interfaces;

/// <summary>
/// Looks up active prices for billing. Each result belongs to the caller,
/// including any related models and associations.
/// </summary>
public interface IModelCostReader
{
    /// <summary>
    /// Gets the cost for a specific model identifier
    /// </summary>
    /// <param name="modelId">The model identifier to get costs for</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>The model cost or null if not found</returns>
    Task<ModelCost?> GetCostForModelAsync(string modelId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets a model cost by its ID. This is the preferred lookup method when the ID is known.
    /// </summary>
    /// <param name="modelCostId">The ID of the model cost to retrieve</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>The model cost or null if not found</returns>
    Task<ModelCost?> GetCostByIdAsync(int modelCostId, CancellationToken cancellationToken = default);
}

/// <summary>Expires billing prices cached by ID or model identifier.</summary>
public interface IModelCostCacheInvalidator
{
    /// <summary>Clears the model cost cache.</summary>
    Task ClearCacheAsync(CancellationToken cancellationToken = default);
}

/// <summary>Manages the complete model price catalog.</summary>
public interface IModelCostService : IModelCostReader, IModelCostCacheInvalidator
{
    /// <summary>
    /// Lists all model costs in the system
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>List of all model costs</returns>
    Task<List<ModelCost>> ListModelCostsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds a new model cost to the system
    /// </summary>
    /// <param name="modelCost">The model cost to add</param>
    /// <param name="cancellationToken">Cancellation token</param>
    Task AddModelCostAsync(ModelCost modelCost, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates an existing model cost
    /// </summary>
    /// <param name="modelCost">The model cost to update</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>True if successfully updated, false if not found</returns>
    Task<bool> UpdateModelCostAsync(ModelCost modelCost, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a model cost by its ID
    /// </summary>
    /// <param name="id">The ID of the model cost to delete</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>True if successfully deleted, false if not found</returns>
    Task<bool> DeleteModelCostAsync(int id, CancellationToken cancellationToken = default);
}
