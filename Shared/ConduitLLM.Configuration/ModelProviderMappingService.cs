using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Extensions;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Utilities;

using Microsoft.Extensions.Logging;

namespace ConduitLLM.Configuration
{
    /// <summary>
    /// Compatibility for callers constructing the old service directly. Hosts use the reader and Admin writer.
    /// </summary>
    [Obsolete("Use IModelProviderMappingReader for lookups and the Admin API for writes.")]
    public class ModelProviderMappingService : ModelProviderMappingReader, IModelProviderMappingService
    {
        private readonly ILogger<ModelProviderMappingService> _logger;
        private readonly IModelProviderMappingRepository _repository;
        private readonly IProviderRepository _providerRepository;

        public ModelProviderMappingService(
            ILogger<ModelProviderMappingService> logger,
            IModelProviderMappingRepository repository,
            IProviderRepository providerRepository) : base(repository)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
            _providerRepository = providerRepository ?? throw new ArgumentNullException(nameof(providerRepository));
        }

        public async Task AddMappingAsync(ModelProviderMapping mapping)
        {
            ArgumentNullException.ThrowIfNull(mapping);

            _logger.LogInformation("Adding mapping: {ModelAlias}", LoggingSanitizer.S(mapping.ModelAlias));

            mapping.ProviderId = await RequireProviderIdAsync(mapping.ProviderId);

            await _repository.CreateAsync(mapping);
        }

        private async Task<int> RequireProviderIdAsync(int providerId)
        {
            if (providerId <= 0)
                throw new InvalidOperationException("ProviderId is required for model provider mapping");

            var provider = await _providerRepository.GetByIdAsync(providerId);
            return provider?.Id ?? throw new InvalidOperationException($"Provider credentials not found for provider ID {providerId}");
        }

        public async Task DeleteMappingAsync(int id)
        {
            _logger.LogInformation("Deleting mapping with ID: {Id}", id);
            await _repository.DeleteAsync(id);
        }

        public async Task UpdateMappingAsync(ModelProviderMapping mapping)
        {
            ArgumentNullException.ThrowIfNull(mapping);

            _logger.LogInformation("Updating mapping: {ModelAlias}", LoggingSanitizer.S(mapping.ModelAlias));

            // An alias may have several provider candidates; update the exact row.
            var existingEntity = await _repository.GetByIdAsync(mapping.Id);
            if (existingEntity == null)
            {
                _logger.LogWarning("Mapping not found for model alias {ModelAlias}", LoggingSanitizer.S(mapping.ModelAlias));
                throw new InvalidOperationException("Mapping not found for the specified model alias");
            }

            var providerId = await RequireProviderIdAsync(mapping.ProviderId);
            existingEntity.ModelAlias = mapping.ModelAlias;
            existingEntity.ProviderModelId = mapping.ProviderModelId;
            existingEntity.ProviderId = providerId;
            existingEntity.IsEnabled = mapping.IsEnabled;
            existingEntity.ModelProviderTypeAssociationId = mapping.ModelProviderTypeAssociationId;
            existingEntity.ProviderOptions = mapping.ProviderOptions;
            existingEntity.RoutingPriority = mapping.RoutingPriority;
            existingEntity.RoutingWeight = mapping.RoutingWeight;

            await _repository.UpdateAsync(existingEntity);
        }

        public async Task<(bool success, string? errorMessage, ModelProviderMapping? createdMapping)> ValidateAndCreateMappingAsync(ModelProviderMapping mapping)
        {
            try
            {
                if (await ValidationErrorAsync(mapping, null) is { } error)
                    return (false, error, null);

                await AddMappingAsync(mapping);
                return (true, null, await GetMappingByIdAsync(mapping.Id));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating model provider mapping");
                return (false, $"An error occurred while creating the model provider mapping: {ex.Message}", null);
            }
        }

        public async Task<(bool success, string? errorMessage)> ValidateAndUpdateMappingAsync(int id, ModelProviderMapping mapping)
        {
            try
            {
                if (await ValidationErrorAsync(mapping, id) is { } error)
                    return (false, error);

                await UpdateMappingAsync(mapping);
                return (true, null);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating model provider mapping with ID {Id}", id);
                return (false, $"An error occurred while updating the model provider mapping: {ex.Message}");
            }
        }

        private async Task<string?> ValidationErrorAsync(ModelProviderMapping? mapping, int? updateId)
        {
            if (mapping is null) return "Mapping cannot be null";
            if (updateId.HasValue && updateId != mapping.Id) return "Mapping ID must match the update target.";
            if (updateId.HasValue && await GetMappingByIdAsync(updateId.Value) is null)
                return $"Model provider mapping not found: {updateId}";
            if (string.IsNullOrWhiteSpace(mapping.ModelAlias)) return "Model alias is required.";
            if (mapping.ProviderId <= 0) return "ProviderId is required for model provider mapping";
            if (mapping.RoutingWeight is < 0.1m or > 2.0m) return "RoutingWeight must be between 0.1 and 2.0.";

            var assignments = await _repository.GetAliasAssignmentsForWriteAsync(mapping.ModelAlias);
            if (assignments.Any(other => other.Id != updateId && other.ProviderId == mapping.ProviderId))
                return $"A mapping for alias '{mapping.ModelAlias}' and provider {mapping.ProviderId} already exists.";
            var modelId = await _repository.GetCanonicalModelIdForAssociationAsync(mapping.ModelProviderTypeAssociationId);
            if (modelId is null || assignments.Any(other => other.Id != updateId && other.ModelId != modelId))
                return "All mappings for an alias must reference the same canonical model.";
            return null;
        }

        public async Task<bool> ProviderExistsByIdAsync(int providerId)
        {
            try
            {
                var provider = await _providerRepository.GetByIdAsync(providerId);
                return provider != null;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error checking if provider exists by ID: {ProviderId}", providerId);
                return false;
            }
        }

        public async Task<List<(int Id, string ProviderName)>> GetAvailableProvidersAsync()
        {
            try
            {
                _logger.LogDebug("Getting all available providers");
                var providers = await RepositoryPaginationExtensions.GetAllViaPaginationAsync(
                    _providerRepository.GetPaginatedAsync);
                return providers.Select(p => (p.Id, p.ProviderName)).ToList();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting available providers");
                return new List<(int, string)>();
            }
        }
    }
}
