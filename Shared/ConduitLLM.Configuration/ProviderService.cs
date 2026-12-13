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
using ConduitLLM.Configuration.Security;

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
        private readonly ProviderCredentialWriter _credentials;

        public ProviderService(
            ILogger<ProviderService> logger,
            IProviderRepository repository,
            IProviderKeyCredentialRepository keyRepository,
            ProviderKeyCredentialValidator keyValidator,
            IEventBus eventBus)
            : this(logger, repository, keyRepository, keyValidator, eventBus, null) { }

        public ProviderService(
            ILogger<ProviderService> logger,
            IProviderRepository repository,
            IProviderKeyCredentialRepository keyRepository,
            ProviderKeyCredentialValidator keyValidator,
            IEventBus eventBus,
            IProviderSecretProtector? protector)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
            _keyRepository = keyRepository ?? throw new ArgumentNullException(nameof(keyRepository));
            _keyValidator = keyValidator ?? throw new ArgumentNullException(nameof(keyValidator));
            _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
            _credentials = new ProviderCredentialWriter(_keyRepository, protector);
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
            ArgumentNullException.ThrowIfNull(keyCredential);
            var validation = await _keyValidator.ValidateAddKeyAsync(providerId);
            if (!validation.IsValid)
                throw new InvalidOperationException(validation.Errors[0].Message);
            var provider = await _repository.GetByIdAsync(providerId)
                ?? throw new InvalidOperationException("Provider not found");
            ProviderKeyCredentialCreated created;
            try
            {
                created = await _credentials.CreateAsync(provider, keyCredential);
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
            {
                throw new DuplicateProviderKeyException(provider, providerId);
            }
            await _eventBus.PublishAsync(created);
            return keyCredential;
        }

        public async Task<bool> UpdateKeyCredentialAsync(int keyId, ProviderKeyCredential keyCredential)
        {
            ArgumentNullException.ThrowIfNull(keyCredential);
            var existing = await _keyRepository.GetByIdAsync(keyId);
            if (existing is null || (keyCredential.ProviderId != 0 && existing.ProviderId != keyCredential.ProviderId))
                return false;

            var changedProperties = new List<string>();
            if (keyCredential.ApiKey != existing.ApiKey) changedProperties.Add(nameof(ProviderKeyCredential.ApiKey));
            if (keyCredential.BaseUrl != existing.BaseUrl) changedProperties.Add(nameof(ProviderKeyCredential.BaseUrl));
            if (keyCredential.IsEnabled != existing.IsEnabled) changedProperties.Add(nameof(ProviderKeyCredential.IsEnabled));
            if (keyCredential.IsPrimary != existing.IsPrimary) changedProperties.Add(nameof(ProviderKeyCredential.IsPrimary));
            if (keyCredential.KeyName != existing.KeyName) changedProperties.Add(nameof(ProviderKeyCredential.KeyName));
            if (keyCredential.ProviderAccountGroup != existing.ProviderAccountGroup) changedProperties.Add(nameof(ProviderKeyCredential.ProviderAccountGroup));

            if (!EquivalentSettings(keyCredential.SecretSettings, existing.SecretSettings))
                changedProperties.Add(nameof(ProviderKeyCredential.SecretSettings));

            keyCredential.Id = keyId;
            keyCredential.ProviderId = existing.ProviderId;
            keyCredential.Provider = existing.Provider;
            var updated = await _credentials.UpdateAsync(keyCredential, existing.IsPrimary, changedProperties);
            if (updated is null)
                return false;
            // A retry after a failed publish can observe the edit already committed.
            await _eventBus.PublishAsync(updated);
            return true;
        }

        private static bool EquivalentSettings(Dictionary<string, string>? first, Dictionary<string, string>? second) =>
            ReferenceEquals(first, second) || (first is not null && second is not null && first.Count == second.Count &&
                first.All(pair => second.TryGetValue(pair.Key, out var value) && value == pair.Value));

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

            var deleted = await _credentials.DeleteAsync(key);
            if (deleted is null)
                return false;
            await _eventBus.PublishAsync(deleted);
            return true;
        }

        public async Task<bool> SetPrimaryKeyAsync(int providerId, int keyId)
        {
            var change = await _credentials.SetPrimaryAsync(providerId, keyId);
            if (change is null)
                return false;
            // Reselection also invalidates caches after an earlier publish failed.
            await _eventBus.PublishAsync(change);
            return true;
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
