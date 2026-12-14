using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Events;
using ConduitLLM.Configuration.Exceptions;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Security;

namespace ConduitLLM.Configuration.Services;

/// <summary>
/// Shared by Admin and the compatibility provider service. The caller publishes the
/// returned event through its existing transport only after persistence succeeds.
/// </summary>
public sealed class ProviderCredentialWriter(
    IProviderKeyCredentialRepository keys, IProviderSecretProtector? protector)
{
    public async Task<ProviderKeyCredential?> FindAsync(int providerId, int keyId, CancellationToken ct)
    {
        var key = await keys.GetByIdAsync(keyId, ct);
        return key?.ProviderId == providerId ? key : null;
    }

    public async Task<ProviderKeyCredentialCreated> CreateAsync(
        Provider provider, ProviderKeyCredential key, CancellationToken ct = default)
    {
        key.ProviderId = provider.Id;
        await PrepareAsync(key, provider, checkDuplicate: true, exceptKeyId: null, ct);
        key.Id = await keys.CreateAsync(key, ct);
        return new ProviderKeyCredentialCreated
        {
            ProviderId = key.ProviderId, KeyId = key.Id, IsPrimary = key.IsPrimary, IsEnabled = key.IsEnabled,
            CorrelationId = Guid.NewGuid().ToString()
        };
    }

    public async Task<ProviderKeyCredentialUpdated?> UpdateAsync(
        ProviderKeyCredential key, bool wasPrimary, IEnumerable<string> changed, CancellationToken ct = default)
    {
        var properties = changed.ToList();
        await PrepareAsync(key, key.Provider, properties.Contains(nameof(key.ApiKey)), key.Id, ct);
        if (!await keys.UpdateAsync(key, ct))
            return null;

        // Enabling the only usable key can promote it even when the patch omits IsPrimary.
        if (wasPrimary != key.IsPrimary && !properties.Contains(nameof(key.IsPrimary)))
            properties.Add(nameof(key.IsPrimary));
        return new ProviderKeyCredentialUpdated
        {
            ProviderId = key.ProviderId, KeyId = key.Id, ChangedProperties = properties.ToArray(),
            CorrelationId = Guid.NewGuid().ToString()
        };
    }

    public async Task<ProviderKeyCredentialDeleted?> DeleteAsync(ProviderKeyCredential key, CancellationToken ct = default)
    {
        if (!await keys.DeleteAsync(key.Id, ct))
            return null;
        return new ProviderKeyCredentialDeleted
        {
            ProviderId = key.ProviderId, KeyId = key.Id, CorrelationId = Guid.NewGuid().ToString()
        };
    }

    private async Task PrepareAsync(ProviderKeyCredential key, Provider? provider, bool checkDuplicate,
        int? exceptKeyId, CancellationToken ct)
    {
        if (key.IsPrimary && !key.IsEnabled)
            throw new ProviderCredentialValidationException("Cannot set a disabled key as primary");

        if (checkDuplicate && !string.IsNullOrEmpty(key.ApiKey))
        {
            var value = protector is null ? key.ApiKey : protector.Reveal(key.ApiKey);
            var candidates = await GetApiKeysForComparisonAsync(key.ProviderId, exceptKeyId, ct);
            if (candidates.Any(other => RevealForComparison(other) == value))
            {
                if (provider is null)
                    throw new ProviderCredentialValidationException("An API key with this value already exists for this provider.");
                throw new DuplicateProviderKeyException(provider, key.ProviderId);
            }
        }

        // The legacy constructor accepts storage-ready credentials. Both hosts provide
        // a protector, including for opportunistic upgrades of older plaintext rows.
        if (protector is not null)
        {
            key.ApiKey = protector.Protect(key.ApiKey);
            key.SecretSettings = protector.ProtectAll(key.SecretSettings);
        }
    }

    private async Task<List<string>> GetApiKeysForComparisonAsync(int providerId, int? exceptKeyId, CancellationToken ct)
    {
        if (keys is IProviderApiKeySnapshotReader reader)
            return await reader.GetApiKeysForComparisonAsync(providerId, exceptKeyId, ct);

        // A custom repository can support the legacy one-page contract. Never combine
        // pages from different points in time or accept a partial result as unique.
        var (items, total) = await keys.GetByProviderIdPaginatedAsync(providerId, 1, 100, ct);
        if (items is null || items.Count != total || items.Any(item => item.ProviderId != providerId) ||
            items.Select(item => item.Id).Distinct().Count() != total)
            throw new ProviderCredentialValidationException("Could not verify API key uniqueness for this provider.");
        return items.Where(item => item.Id != exceptKeyId && item.ApiKey is not null)
            .Select(item => item.ApiKey!).ToList();
    }

    private string? RevealForComparison(string? stored)
    {
        // An unrelated unreadable row must not prevent an operator replacing a key.
        try { return protector is null ? stored : protector.Reveal(stored); }
        catch (InvalidOperationException) { return null; }
    }

    public async Task<ProviderKeyCredentialPrimaryChanged?> SetPrimaryAsync(
        int providerId, int keyId, CancellationToken ct = default)
    {
        var key = await FindAsync(providerId, keyId, ct);
        if (key is null)
            return null;
        if (!key.IsEnabled)
            throw new ProviderCredentialValidationException("Cannot set a disabled key as primary");

        int? previous;
        if (keys is IProviderPrimaryKeyStore store)
            previous = await store.SetPrimaryWithPreviousAsync(providerId, keyId, ct);
        else
        {
            // Custom repositories predate the transactional result.
            previous = (await keys.GetPrimaryKeyAsync(providerId, ct))?.Id ?? 0;
            if (!await keys.SetPrimaryKeyAsync(providerId, keyId, ct))
                return null;
        }

        return previous is null ? null : new ProviderKeyCredentialPrimaryChanged
        {
            ProviderId = providerId, OldPrimaryKeyId = previous.Value, NewPrimaryKeyId = keyId,
            CorrelationId = Guid.NewGuid().ToString()
        };
    }
}

public sealed class ProviderCredentialValidationException(string message) : InvalidOperationException(message);
