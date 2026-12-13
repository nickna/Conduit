using ConduitLLM.Configuration.Entities;

namespace ConduitLLM.Configuration.Interfaces;

/// <summary>Cached routing lookups. Each result belongs to its caller.</summary>
public interface IModelProviderMappingReader
{
    Task<ModelProviderMapping?> GetMappingByIdAsync(int id);
    Task<List<ModelProviderMapping>> GetAllMappingsAsync();
    /// <summary>First fully enabled route by priority and ID, or null if none is available.</summary>
    Task<ModelProviderMapping?> GetMappingByModelAliasAsync(string modelAlias);
    /// <summary>All routes in priority and ID order, including disabled routes.</summary>
    Task<List<ModelProviderMapping>> GetMappingsByModelAliasAsync(string modelAlias);
}

/// <summary>Legacy public contract retained for consumers migrating to the Admin API.</summary>
public interface IModelProviderMappingService : IModelProviderMappingReader
{
    [Obsolete("Use the Admin mapping API to validate and publish the new mapping.")]
    Task AddMappingAsync(ModelProviderMapping mapping);
    [Obsolete("Use the Admin mapping API for conditional updates and invalidation.")]
    Task UpdateMappingAsync(ModelProviderMapping mapping);
    [Obsolete("Use the Admin mapping API for deletion and invalidation.")]
    Task DeleteMappingAsync(int id);
    [Obsolete("Use the Admin mapping API to validate and publish the new mapping.")]
    Task<(bool success, string? errorMessage, ModelProviderMapping? createdMapping)> ValidateAndCreateMappingAsync(ModelProviderMapping mapping);
    [Obsolete("Use the Admin mapping API for conditional updates and invalidation.")]
    Task<(bool success, string? errorMessage)> ValidateAndUpdateMappingAsync(int id, ModelProviderMapping mapping);

    Task<bool> ProviderExistsByIdAsync(int providerId);
    Task<List<(int Id, string ProviderName)>> GetAvailableProvidersAsync();
}
