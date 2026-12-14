using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Extensions;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Configuration.Events;
using ConduitLLM.Configuration.Exceptions;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Services;
using ConduitLLM.Admin.DTOs;
using ConduitLLM.Admin.Services;
using ConduitLLM.Providers.Configuration;
using Microsoft.AspNetCore.Mvc;

namespace ConduitLLM.Admin.Endpoints
{
    public partial class ProviderCredentialsEndpoints
    {
        /// <summary>
        /// Gets all key credentials for a specific provider
        /// </summary>
        /// <param name="providerId">The ID of the provider</param>
        /// <returns>List of key credentials for the provider</returns>
        public async Task<IResult> GetProviderKeyCredentials(int providerId)
        {
            var keys = await RepositoryPaginationExtensions.GetAllViaPaginationAsync(
                _keyRepository.GetByProviderIdPaginatedAsync, providerId);
            var result = keys.Select(ToKeyDto);

            return Ok(result);
        }

        /// <summary>
        /// Gets a specific key credential
        /// </summary>
        /// <param name="providerId">The ID of the provider</param>
        /// <param name="keyId">The ID of the key</param>
        /// <returns>The key credential</returns>
        public async Task<IResult> GetProviderKeyCredential(int providerId, int keyId)
        {
            var key = await _credentialWriter.FindAsync(providerId, keyId, HttpContext.RequestAborted);

            if (key == null)
            {
                Logger.LogWarning("Key credential not found {KeyId} for provider {ProviderId}", keyId, providerId);
                return AdminResults.NotFoundEntity("Key credential", keyId);
            }

            return Ok(ToKeyDto(key));
        }

        /// <summary>
        /// Creates a new key credential for a provider
        /// </summary>
        /// <param name="providerId">The ID of the provider</param>
        /// <param name="request">The request containing key credential details</param>
        /// <returns>The created key credential</returns>
        public async Task<IResult> CreateProviderKeyCredential(int providerId, CreateKeyRequest request)
        {
            // Verify provider exists
            var provider = await _providerRepository.GetByIdAsync(providerId);
            if (provider == null)
            {
                return AdminResults.NotFoundEntity("Provider", providerId);
            }

            // Every declared secret must be supplied up front: a key that is missing one cannot
            // authenticate, and the failure would otherwise surface as an opaque provider rejection.
            var missingSecrets = ProviderConfigurationRegistry.GetMissingRequiredSecrets(
                provider.ProviderType, request.SecretSettings);
            if (missingSecrets.Count > 0)
            {
                return BadRequest(
                    $"{provider.ProviderType} requires: {string.Join(", ", missingSecrets)}.");
            }

            if (request.ProviderAccountGroup is < 0 or > 32)
                return BadRequest("Provider account group must be between 0 and 32.");

            var keyCredential = new ProviderKeyCredential
            {
                ProviderId = providerId,
                ApiKey = request.ApiKey,
                KeyName = request.KeyName,
                BaseUrl = request.BaseUrl,
                SecretSettings = request.SecretSettings,
                IsPrimary = request.IsPrimary,
                IsEnabled = request.IsEnabled,
                ProviderAccountGroup = (short)(request.ProviderAccountGroup ?? 0),
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };

            ProviderKeyCredentialCreated created;
            try
            {
                created = await _credentialWriter.CreateAsync(provider, keyCredential, HttpContext.RequestAborted);
            }
            catch (DuplicateProviderKeyException ex)
            {
                return AdminResults.Conflict(ex.Message, "duplicate_provider_key");
            }
            catch (ProviderCredentialValidationException ex)
            {
                return BadRequest(ex.Message);
            }

            var createdKeyId = created.KeyId;
            PublishEventFireAndForget(created, "create provider key", new { ProviderId = providerId, KeyId = createdKeyId });
            LogAdminAudit("Created", "ProviderKeyCredential", createdKeyId, $"Provider: {providerId}, KeyName: {LoggingSanitizer.S(keyCredential.KeyName)}");
            AdminOperationsMetricsService.RecordConfigurationChange("providerkey", "create");

            return Results.Created($"/v1/admin/providers/{providerId}/keys/{createdKeyId}", ToKeyDto(keyCredential));
        }

        /// <summary>
        /// Updates a key credential
        /// </summary>
        /// <param name="providerId">The ID of the provider</param>
        /// <param name="keyId">The ID of the key</param>
        /// <param name="request">The update request containing new key credential values</param>
        /// <returns>No content if successful</returns>
        public Task<IResult> UpdateProviderKeyCredential(int providerId, int keyId, UpdateKeyRequest request) =>
            PatchProviderKeyCredential(providerId, keyId, MergePatch<UpdateKeyRequest>.FromValue(request));

        private async Task<IResult> PatchProviderKeyCredential(int providerId, int keyId, MergePatch<UpdateKeyRequest> patch)
        {
            var key = await _credentialWriter.FindAsync(providerId, keyId, HttpContext.RequestAborted);
            if (key == null)
            {
                Logger.LogWarning("Key credential not found for update {KeyId}", keyId);
                return AdminResults.NotFoundEntity("Key credential", keyId);
            }

            // Track changes with before/after values
            var changes = new List<(string Property, string? OldValue, string? NewValue)>();

            var wasPrimary = key.IsPrimary;

            if (patch.TryGetPatchedProperty(
                    nameof(UpdateKeyRequest.KeyName),
                    key.KeyName,
                    out string? keyName)
                && key.KeyName != keyName)
            {
                changes.Add(("KeyName", key.KeyName, keyName));
                key.KeyName = keyName;
            }
            if (patch.TryGetPatchedProperty(
                    nameof(UpdateKeyRequest.ApiKey),
                    key.ApiKey,
                    out string? apiKey))
            {
                changes.Add(("ApiKey", "***", "***")); // Never log API key values
                key.ApiKey = apiKey;
            }
            if (patch.TryGetPatchedProperty(
                    nameof(UpdateKeyRequest.BaseUrl),
                    key.BaseUrl,
                    out string? baseUrl)
                && key.BaseUrl != baseUrl)
            {
                changes.Add(("BaseUrl", key.BaseUrl, baseUrl));
                key.BaseUrl = baseUrl;
            }
            if (patch.TryGetPatchedProperty(
                    nameof(UpdateKeyRequest.SecretSettings),
                    key.SecretSettings,
                    out Dictionary<string, string>? secretSettings))
            {
                changes.Add(("SecretSettings", "***", "***"));
                if (key.Provider is { } provider)
                {
                    var missing = ProviderConfigurationRegistry.GetMissingRequiredSecrets(provider.ProviderType, secretSettings);
                    if (missing.Count > 0)
                        return BadRequest($"{provider.ProviderType} requires: {string.Join(", ", missing)}.");
                }
                key.SecretSettings = secretSettings;
            }
            if (patch.TryGetPatchedProperty(
                    nameof(UpdateKeyRequest.IsPrimary),
                    key.IsPrimary,
                    out var isPrimary)
                && key.IsPrimary != isPrimary)
            {
                changes.Add(("IsPrimary", key.IsPrimary.ToString(), isPrimary.ToString()));
                key.IsPrimary = isPrimary;
            }
            if (patch.TryGetPatchedProperty(
                    nameof(UpdateKeyRequest.IsEnabled),
                    key.IsEnabled,
                    out var isEnabled)
                && key.IsEnabled != isEnabled)
            {
                changes.Add(("IsEnabled", key.IsEnabled.ToString(), isEnabled.ToString()));
                key.IsEnabled = isEnabled;
            }
            if (patch.TryGetPatchedProperty(
                    nameof(UpdateKeyRequest.ProviderAccountGroup),
                    (int)key.ProviderAccountGroup,
                    out var providerAccountGroup)
                && key.ProviderAccountGroup != providerAccountGroup)
            {
                if (providerAccountGroup is < 0 or > 32)
                    return BadRequest("Provider account group must be between 0 and 32.");
                changes.Add(("ProviderAccountGroup", key.ProviderAccountGroup.ToString(), providerAccountGroup.ToString()));
                key.ProviderAccountGroup = (short)providerAccountGroup;
            }

            ProviderKeyCredentialUpdated? updated;
            try
            {
                updated = await _credentialWriter.UpdateAsync(key, wasPrimary, changes.Select(c => c.Property), HttpContext.RequestAborted);
            }
            catch (DuplicateProviderKeyException ex)
            {
                return AdminResults.BadRequest(ex.Message, "duplicate_provider_key");
            }
            catch (ProviderCredentialValidationException ex)
            {
                return BadRequest(ex.Message);
            }
            if (updated is null)
                return AdminResults.NotFoundEntity("Key credential", keyId);
            if (wasPrimary != key.IsPrimary && !changes.Any(change => change.Property == nameof(key.IsPrimary)))
                changes.Add((nameof(key.IsPrimary), wasPrimary.ToString(), key.IsPrimary.ToString()));

            if (changes.Count > 0)
            {
                LogAdminAuditWithChanges("ProviderKeyCredential", keyId, changes, $"Provider: {providerId}");
            }
            else
            {
                LogAdminAudit("Updated", "ProviderKeyCredential", keyId, $"Provider: {providerId} (no changes detected)");
            }
            AdminOperationsMetricsService.RecordConfigurationChange("providerkey", "update");

            if (updated.ChangedProperties.Length > 0)
                PublishEventFireAndForget(updated, "update provider key", new { ProviderId = providerId, KeyId = keyId });

            return Ok(ToKeyDto(key));
        }

        private ProviderKeyCredentialDto ToKeyDto(ProviderKeyCredential key)
        {
            // Mask the plaintext suffix operators recognize, never a coincidental ciphertext suffix.
            var apiKey = _secretProtector.Reveal(key.ApiKey);

            return new ProviderKeyCredentialDto
            {
                Id = key.Id,
                ProviderId = key.ProviderId,
                KeyName = key.KeyName,
                IsPrimary = key.IsPrimary,
                IsEnabled = key.IsEnabled,
                ProviderAccountGroup = key.ProviderAccountGroup,
                ApiKey = apiKey is null ? "***" : "***" + apiKey[^Math.Min(4, apiKey.Length)..],
                BaseUrl = key.BaseUrl,
                // Names only. Secret values are write-only by contract and never leave the server.
                ConfiguredSecretSettings = key.SecretSettings?.Keys.OrderBy(name => name, StringComparer.Ordinal).ToArray()
                    ?? Array.Empty<string>(),
                CreatedAt = key.CreatedAt,
                UpdatedAt = key.UpdatedAt
            };
        }

        /// <summary>
        /// Deletes a key credential
        /// </summary>
        /// <param name="providerId">The ID of the provider</param>
        /// <param name="keyId">The ID of the key to delete</param>
        /// <returns>No content if successful</returns>
        public async Task<IResult> DeleteProviderKeyCredential(int providerId, int keyId)
        {
            var key = await _credentialWriter.FindAsync(providerId, keyId, HttpContext.RequestAborted);
            if (key == null)
            {
                Logger.LogWarning("Key credential not found for deletion {KeyId}", keyId);
                return AdminResults.NotFoundEntity("Key credential", keyId);
            }

            var deleted = await _credentialWriter.DeleteAsync(key, HttpContext.RequestAborted);
            if (deleted is null)
                return AdminResults.NotFoundEntity("Key credential", keyId);

            LogAdminAudit("Deleted", "ProviderKeyCredential", keyId, $"Provider: {providerId}, KeyName: {LoggingSanitizer.S(key.KeyName)}");
            AdminOperationsMetricsService.RecordConfigurationChange("providerkey", "delete");

            PublishEventFireAndForget(deleted, "delete provider key", new { ProviderId = providerId, KeyId = keyId });
            return NoContent();
        }

        /// <summary>
        /// Sets a key as the primary key for a provider
        /// </summary>
        /// <param name="providerId">The ID of the provider</param>
        /// <param name="keyId">The ID of the key to set as primary</param>
        /// <returns>No content if successful</returns>
        public async Task<IResult> SetPrimaryKey(int providerId, int keyId)
        {
            ProviderKeyCredentialPrimaryChanged? change;
            try
            {
                change = await _credentialWriter.SetPrimaryAsync(providerId, keyId, HttpContext.RequestAborted);
            }
            catch (ProviderCredentialValidationException ex)
            {
                return BadRequest(ex.Message);
            }
            if (change is null)
                return AdminResults.NotFoundEntity("Key credential", keyId);

            LogAdminAudit("SetPrimary", "ProviderKeyCredential", keyId, $"Provider: {providerId}");
            AdminOperationsMetricsService.RecordConfigurationChange("providerkey", "set_primary");
            // A custom repository's separate pre-read cannot establish a no-op.
            if (_keyRepository is not IProviderPrimaryKeyStore || change.OldPrimaryKeyId != keyId)
                PublishEventFireAndForget(change, "set primary key", new { ProviderId = providerId, KeyId = keyId });
            return NoContent();
        }
    }
}
