using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Services;
using ConduitLLM.Configuration.Events;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Exceptions;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Configuration.Extensions;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Configuration.Utilities;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using Npgsql;

using ConduitLLM.Configuration.Interfaces;
namespace ConduitLLM.Configuration
{
    /// <summary>
    /// Service for managing providers.
    /// </summary>
    public class ProviderService : IProviderService, IProviderRuntimeSelectionSource
    {
        private readonly ILogger<ProviderService> _logger;
        private readonly IProviderRepository _repository;
        private readonly IProviderKeyCredentialRepository _keyRepository;
        private readonly ProviderKeyCredentialValidator _keyValidator;
        private readonly IEventBus _eventBus;

        public ProviderService(
            ILogger<ProviderService> logger,
            IProviderRepository repository,
            IProviderKeyCredentialRepository keyRepository,
            ProviderKeyCredentialValidator keyValidator,
            IEventBus eventBus)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
            _keyRepository = keyRepository ?? throw new ArgumentNullException(nameof(keyRepository));
            _keyValidator = keyValidator ?? throw new ArgumentNullException(nameof(keyValidator));
            _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
        }

        // A custom service or either replacement repository may enforce a different
        // credential policy. Even the built-in repositories can target separate stores.
        IProviderRuntimeSelectionReader? IProviderRuntimeSelectionSource.SelectionReader =>
            GetType() == typeof(ProviderService) &&
            _repository is ProviderRepository providers &&
            _keyRepository is ProviderKeyCredentialRepository credentials &&
            ReferenceEquals(providers.ContextFactory, credentials.ContextFactory)
                ? providers
                : null;

        public async Task AddProviderAsync(Provider provider)
        {
            if (provider == null)
            {
                throw new ArgumentNullException(nameof(provider));
            }

            _logger.LogInformation("Adding provider: {ProviderName} (Type: {ProviderType})", provider.ProviderName, provider.ProviderType);

            await _repository.CreateAsync(provider);
            _logger.LogInformation("Successfully added provider {ProviderId}: {ProviderName}", provider.Id, provider.ProviderName);
        }

        public async Task DeleteProviderAsync(int id)
        {
            _logger.LogInformation("Deleting provider with ID: {Id}", id);

            var success = await _repository.DeleteAsync(id);
            if (!success)
            {
                _logger.LogWarning("Provider with ID {Id} not found for deletion", id);
            }
            else
            {
                _logger.LogInformation("Successfully deleted provider with ID: {Id}", id);
            }
        }

        public async Task<List<Provider>> GetAllProvidersAsync()
        {
            _logger.LogDebug("Getting all providers");

            var providers = await RepositoryPaginationExtensions.GetAllViaPaginationAsync(
                _repository.GetPaginatedAsync);
            _logger.LogDebug("Retrieved {Count} providers", providers.Count);
            return providers;
        }

        public async Task<Provider?> GetProviderByIdAsync(int id)
        {
            _logger.LogDebug("Getting provider by ID: {Id}", id);

            var provider = await _repository.GetByIdAsync(id);
            if (provider == null)
            {
                _logger.LogDebug("Provider with ID {Id} not found", id);
            }
            else
            {
                _logger.LogDebug("Retrieved provider {ProviderId}: {ProviderName}", provider.Id, provider.ProviderName);
            }
            return provider;
        }

        public async Task<Provider?> GetByIdAsync(int id)
        {
            // Alias for consistency with AudioCapabilityDetector
            return await GetProviderByIdAsync(id);
        }

        public async Task<List<Provider>> GetAllEnabledProvidersAsync()
        {
            _logger.LogDebug("Getting all enabled providers");

            var providers = await RepositoryPaginationExtensions.GetAllViaPaginationAsync(
                _repository.GetPaginatedAsync);
            var enabledProviders = providers.Where(p => p.IsEnabled).ToList();
            _logger.LogDebug("Retrieved {Count} enabled providers out of {Total} total", enabledProviders.Count, providers.Count);
            return enabledProviders;
        }


        public async Task UpdateProviderAsync(Provider provider)
        {
            if (provider == null)
            {
                throw new ArgumentNullException(nameof(provider));
            }

            _logger.LogInformation("Updating provider {ProviderId}: {ProviderName}", provider.Id, provider.ProviderName);

            provider.UpdatedAt = DateTime.UtcNow;
            var success = await _repository.UpdateAsync(provider);
            if (!success)
            {
                _logger.LogWarning("Failed to update provider {ProviderId}: {ProviderName}", provider.Id, provider.ProviderName);
            }
            else
            {
                _logger.LogInformation("Successfully updated provider {ProviderId}: {ProviderName}", provider.Id, provider.ProviderName);
            }
        }


        // Provider Key Credential methods
        public async Task<List<ProviderKeyCredential>> GetAllCredentialsAsync()
        {
            _logger.LogDebug("Getting all key credentials across all providers");

            var credentials = await RepositoryPaginationExtensions.GetAllViaPaginationAsync(
                _keyRepository.GetPaginatedAsync);
            _logger.LogDebug("Retrieved {Count} key credentials across all providers", credentials.Count);
            return credentials;
        }

        public async Task<List<ProviderKeyCredential>> GetKeyCredentialsByProviderIdAsync(int providerId)
        {
            _logger.LogDebug("Getting key credentials for provider ID: {ProviderId}", providerId);

            return await RepositoryPaginationExtensions.GetAllViaPaginationAsync(
                _keyRepository.GetByProviderIdPaginatedAsync, providerId);
        }

        public async Task<ProviderKeyCredential?> GetKeyCredentialByIdAsync(int keyId)
        {
            _logger.LogDebug("Getting key credential by ID: {KeyId}", keyId);

            return await _keyRepository.GetByIdAsync(keyId);
        }

        public async Task<ProviderKeyCredential> AddKeyCredentialAsync(int providerId, ProviderKeyCredential keyCredential)
        {
            if (keyCredential == null)
            {
                throw new ArgumentNullException(nameof(keyCredential));
            }

            _logger.LogInformation("Adding key credential for provider ID: {ProviderId}", providerId);

            try
            {
                // Validate we can add a new key
                var validationResult = await _keyValidator.ValidateAddKeyAsync(providerId);
                if (!validationResult.IsValid)
                {
                    throw new InvalidOperationException(validationResult.Errors[0].Message);
                }

                // If this is the first key or marked as primary, ensure it's the only primary
                var existingKeys = await RepositoryPaginationExtensions.GetAllViaPaginationAsync(
                    _keyRepository.GetByProviderIdPaginatedAsync, providerId);
                if (!existingKeys.Any() || keyCredential.IsPrimary)
                {
                    // Unset any existing primary keys
                    foreach (var existingKey in existingKeys.Where(k => k.IsPrimary))
                    {
                        existingKey.IsPrimary = false;
                        await _keyRepository.UpdateAsync(existingKey);
                    }
                    keyCredential.IsPrimary = true;
                }

                keyCredential.ProviderId = providerId;

                // Check if this API key already exists for this provider
                var allProviderKeys = await RepositoryPaginationExtensions.GetAllViaPaginationAsync(
                    _keyRepository.GetByProviderIdPaginatedAsync, providerId);
                if (allProviderKeys.Any(k => k.ApiKey == keyCredential.ApiKey))
                {
                    var provider = await _repository.GetByIdAsync(providerId);
                    if (provider == null)
                    {
                        _logger.LogWarning("Duplicate API key attempted for unknown provider {ProviderId}",
                            providerId);
                        throw new InvalidOperationException("Provider not found");
                    }
                    _logger.LogWarning("Duplicate API key attempted for provider {ProviderId} ({ProviderName})",
                        providerId, provider.ProviderName);
                    throw new DuplicateProviderKeyException(provider, providerId);
                }

                try
                {
                    var createdId = await _keyRepository.CreateAsync(keyCredential);

                    // After CreateAsync, the keyCredential entity has its Id populated
                    // and any auto-set properties (like IsPrimary) are updated
                    _logger.LogInformation("Successfully added key credential {KeyId} for provider {ProviderId}",
                        createdId, providerId);

                // Publish domain event
                await _eventBus.PublishAsync(new ProviderKeyCredentialCreated
                {
                    KeyId = createdId,
                    ProviderId = providerId,
                    IsPrimary = keyCredential.IsPrimary,
                    IsEnabled = keyCredential.IsEnabled,
                    Timestamp = DateTime.UtcNow,
                    CorrelationId = Guid.NewGuid().ToString()
                });

                    return keyCredential;
                }
                catch (DbUpdateException dbEx)
                {
                    if (IsUniqueConstraintViolation(dbEx))
                    {
                        // Get provider type for better error message
                        var provider = await _repository.GetByIdAsync(providerId);

                        _logger.LogWarning("Duplicate API key attempted for provider {ProviderId} ({ProviderName}) - caught from database constraint",
                            providerId, provider?.ProviderName);

                        throw new DuplicateProviderKeyException(provider ?? throw new InvalidOperationException("Provider not found"), providerId);
                    }

                    // Re-throw if not a unique constraint violation
                    throw;
                }
            }
            catch (DuplicateProviderKeyException)
            {
                // Re-throw DuplicateProviderKeyException as-is
                throw;
            }

        }

        public async Task<bool> UpdateKeyCredentialAsync(int keyId, ProviderKeyCredential keyCredential)
        {
            if (keyCredential == null)
            {
                throw new ArgumentNullException(nameof(keyCredential));
            }

            _logger.LogInformation("Updating key credential ID: {KeyId}", keyId);

            // Validate the update
            if (!keyCredential.IsEnabled && keyCredential.IsPrimary)
            {
                var validationResult = await _keyValidator.ValidateDisableKeyAsync(keyId);
                if (!validationResult.IsValid)
                {
                    throw new InvalidOperationException(validationResult.Errors[0].Message);
                }
            }

            // Fetch the existing entity to track actual changes
            var existing = await _keyRepository.GetByIdAsync(keyId);
            if (existing == null)
            {
                _logger.LogWarning("Failed to update key credential {KeyId} - not found", keyId);
                return false;
            }

            var changedProperties = new List<string>();
            if (keyCredential.ApiKey != existing.ApiKey) changedProperties.Add(nameof(ProviderKeyCredential.ApiKey));
            if (keyCredential.BaseUrl != existing.BaseUrl) changedProperties.Add(nameof(ProviderKeyCredential.BaseUrl));
            if (keyCredential.IsEnabled != existing.IsEnabled) changedProperties.Add(nameof(ProviderKeyCredential.IsEnabled));
            if (keyCredential.IsPrimary != existing.IsPrimary) changedProperties.Add(nameof(ProviderKeyCredential.IsPrimary));
            if (keyCredential.KeyName != existing.KeyName) changedProperties.Add(nameof(ProviderKeyCredential.KeyName));
            if (keyCredential.ProviderAccountGroup != existing.ProviderAccountGroup) changedProperties.Add(nameof(ProviderKeyCredential.ProviderAccountGroup));

            keyCredential.Id = keyId;
            var success = await _keyRepository.UpdateAsync(keyCredential);

            if (success)
            {
                _logger.LogInformation("Successfully updated key credential {KeyId}, changed: [{ChangedProperties}]",
                    keyId, string.Join(", ", changedProperties));

                // Publish domain event with actual changed properties
                await _eventBus.PublishAsync(new ProviderKeyCredentialUpdated
                {
                    KeyId = keyId,
                    ProviderId = keyCredential.ProviderId,
                    ChangedProperties = changedProperties.ToArray(),
                    Timestamp = DateTime.UtcNow,
                    CorrelationId = Guid.NewGuid().ToString()
                });
            }

            return success;
        }

        public async Task<bool> DeleteKeyCredentialAsync(int keyId)
        {
            _logger.LogInformation("Deleting key credential ID: {KeyId}", keyId);

            var key = await _keyRepository.GetByIdAsync(keyId);
            if (key == null)
            {
                _logger.LogWarning("Key credential {KeyId} not found for deletion", keyId);
                return false;
            }

            // Ensure we don't delete the last enabled key
            var validationResult = await _keyValidator.ValidateProviderHasEnabledKeyAsync(key.ProviderId);
            if (!validationResult.IsValid && key.IsEnabled)
            {
                throw new InvalidOperationException("Cannot delete the last enabled key for a provider");
            }

            var success = await _keyRepository.DeleteAsync(keyId);

            if (success)
            {
                _logger.LogInformation("Successfully deleted key credential {KeyId}", keyId);

                // Publish domain event
                await _eventBus.PublishAsync(new ProviderKeyCredentialDeleted
                {
                    KeyId = keyId,
                    ProviderId = key.ProviderId,
                    Timestamp = DateTime.UtcNow,
                    CorrelationId = Guid.NewGuid().ToString()
                });
            }

            return success;
        }

        public async Task<bool> SetPrimaryKeyAsync(int providerId, int keyId)
        {
            _logger.LogInformation("Setting primary key {KeyId} for provider {ProviderId}", keyId, providerId);

            // Validate the key can be set as primary
            var validationResult = await _keyValidator.ValidateSetPrimaryAsync(keyId);
            if (!validationResult.IsValid)
            {
                throw new InvalidOperationException(validationResult.Errors[0].Message);
            }

            // Get the old primary key before changing
            var oldPrimaryKey = await _keyRepository.GetPrimaryKeyAsync(providerId);
            var oldPrimaryKeyId = oldPrimaryKey?.Id ?? 0;

            var success = await _keyRepository.SetPrimaryKeyAsync(providerId, keyId);

            if (success)
            {
                _logger.LogInformation("Successfully set key {KeyId} as primary for provider {ProviderId}",
                    keyId, providerId);

                // Publish domain event
                await _eventBus.PublishAsync(new ProviderKeyCredentialPrimaryChanged
                {
                    ProviderId = providerId,
                    OldPrimaryKeyId = oldPrimaryKeyId,
                    NewPrimaryKeyId = keyId,
                    Timestamp = DateTime.UtcNow,
                    CorrelationId = Guid.NewGuid().ToString()
                });
            }
            else
            {
                _logger.LogWarning("Failed to set key {KeyId} as primary - key not found", keyId);
            }

            return success;
        }

        public async Task<ProviderConnectionTestResultDto> TestProviderKeyCredentialAsync(int providerId, int keyId)
        {
            _logger.LogInformation("Testing key credential {KeyId} for provider {ProviderId}", keyId, providerId);

            try
            {
                // Get the key credential
                var key = await _keyRepository.GetByIdAsync(keyId);
                if (key == null || key.ProviderId != providerId)
                {
                    _logger.LogWarning("Key credential {KeyId} not found for provider {ProviderId}", keyId, providerId);
                    return new ProviderConnectionTestResultDto
                    {
                        Success = false,
                        Message = "Key credential not found",
                        ErrorDetails = $"Key with ID {keyId} was not found for provider {providerId}",
                        ProviderType = ProviderType.OpenAI, // Default to OpenAI for unknown
                        ProviderId = providerId
                    };
                }

                // Get the provider
                var provider = await _repository.GetByIdAsync(providerId);
                if (provider == null)
                {
                    _logger.LogWarning("Provider {ProviderId} not found", providerId);
                    return new ProviderConnectionTestResultDto
                    {
                        Success = false,
                        Message = "Provider not found",
                        ErrorDetails = $"Provider with ID {providerId} was not found",
                        ProviderType = ProviderType.OpenAI, // Default to OpenAI for unknown
                        ProviderId = providerId
                    };
                }

                // For now, we'll just return a successful test result
                // In a real implementation, this would actually test the key with the provider's API
                return new ProviderConnectionTestResultDto
                {
                    Success = key.IsEnabled,
                    Message = key.IsEnabled ? "Key is enabled and ready for use" : "Key is disabled",
                    ProviderType = provider.ProviderType,
                    ProviderId = provider.Id,
                    ProviderName = provider.ProviderName,
                    Timestamp = DateTime.UtcNow
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error testing key credential {KeyId} for provider {ProviderId}",
                    keyId, providerId);
                return new ProviderConnectionTestResultDto
                {
                    Success = false,
                    Message = "Test failed",
                    ErrorDetails = ex.Message,
                    ProviderType = ProviderType.OpenAI, // Default to OpenAI for unknown
                    ProviderId = providerId,
                    Timestamp = DateTime.UtcNow
                };
            }
        }

        /// <summary>
        /// Checks if a DbUpdateException is due to a unique constraint violation on the API key
        /// </summary>
        private static bool IsUniqueConstraintViolation(DbUpdateException dbEx)
            => DbUpdateExceptions.IsUniqueViolation(dbEx, "ProviderKeyCredential");
    }
}
