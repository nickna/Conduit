using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.DTOs;

namespace ConduitLLM.Admin.Interfaces;

/// <summary>
/// Service interface for managing model provider mappings through the Admin API
/// </summary>
public interface IAdminModelProviderMappingService
{
    /// <summary>
    /// Gets all model provider mappings
    /// </summary>
    /// <returns>List of all model provider mappings</returns>
    Task<IEnumerable<ModelProviderMapping>> GetAllMappingsAsync();

    /// <summary>
    /// Gets a model provider mapping by ID
    /// </summary>
    /// <param name="id">The ID of the mapping to retrieve</param>
    /// <returns>The model provider mapping, or null if not found</returns>
    Task<ModelProviderMapping?> GetMappingByIdAsync(int id);

    /// <summary>
    /// Gets a model provider mapping by model ID
    /// </summary>
    /// <param name="modelId">The model ID to look up</param>
    /// <returns>The model provider mapping, or null if not found</returns>
    Task<ModelProviderMapping?> GetMappingByModelIdAsync(int modelId);

    /// <summary>
    /// Gets all model provider mappings for a specific model
    /// </summary>
    /// <param name="modelId">The model ID to look up</param>
    /// <returns>List of model provider mappings for the specified model</returns>
    Task<IEnumerable<ModelProviderMapping>> GetMappingsByModelIdAsync(int modelId);

    /// <summary>Creates a mapping, optionally constrained to the model in the route.</summary>
    Task<ModelMappingWriteResult> AddMappingAsync(ModelProviderMapping mapping, int? modelId = null);

    /// <summary>Checks the original and patched association against the optional model scope.</summary>
    Task<ModelMappingWriteResult> UpdateMappingAsync(
        int id, UpdateModelProviderMappingDto patch, int? modelId = null);

    /// <summary>Merges provider options and validates the resulting mapping in the optional model scope.</summary>
    Task<ModelMappingWriteResult> PatchMappingAsync(
        int id, MergePatch<UpdateModelProviderMappingDto> patch, int? modelId = null);

    /// <summary>Deletes a mapping within the optional model scope.</summary>
    Task<ModelMappingWriteResult> DeleteMappingAsync(int id, int? modelId = null);

    /// <summary>
    /// Gets a list of all available providers
    /// </summary>
    /// <returns>List of providers with IDs and names</returns>
    Task<IEnumerable<Provider>> GetProvidersAsync();

    /// <summary>
    /// Resolves associations and conflicts for discovered provider models.
    /// </summary>
    Task<BulkModelMappingPreviewResponse> PreviewBulkMappingsAsync(
        BulkModelMappingPreviewRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves and creates discovered provider model mappings using partial-success semantics.
    /// Equivalent existing mappings are returned as successful idempotent results.
    /// </summary>
    Task<BulkModelMappingCreateResponse> CreateBulkMappingsAsync(
        BulkModelMappingCreateRequest request,
        CancellationToken cancellationToken = default);
}

public enum ModelMappingWriteStatus
{
    Success,
    Missing,
    Invalid,
    Conflict,
    Failed
}

public sealed record ModelMappingWriteResult(
    ModelMappingWriteStatus Status,
    ModelProviderMapping? Mapping = null,
    string? Error = null);
