using ConduitLLM.Configuration.Entities;

namespace ConduitLLM.Configuration.Interfaces;

/// <summary>
/// Reports the previous primary from the same transaction that promotes the target.
/// Kept separate so existing custom credential repositories remain compatible.
/// </summary>
public interface IProviderPrimaryKeyStore
{
    /// <summary>Promote an enabled credential and return the primary it replaced in the same transaction.</summary>
    /// <returns>
    /// The previous key ID, <paramref name="keyId"/> if already primary, zero if none,
    /// or null if the target does not belong to the provider.
    /// </returns>
    Task<int?> SetPrimaryWithPreviousAsync(int providerId, int keyId, CancellationToken cancellationToken = default);
}

/// <summary>Reads the stored API keys for duplicate validation in a single snapshot.</summary>
public interface IProviderApiKeySnapshotReader
{
    /// <summary>Include disabled credentials and exclude the credential being edited, if any.</summary>
    Task<List<string>> GetApiKeysForComparisonAsync(
        int providerId, int? exceptKeyId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Complete persistence operations for provider credentials and primary-key
/// selection.
/// </summary>
public interface IProviderKeyCredentialRepository
{
    Task<(List<ProviderKeyCredential> Items, int TotalCount)> GetPaginatedAsync(
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<(List<ProviderKeyCredential> Items, int TotalCount)> GetByProviderIdPaginatedAsync(
        int providerId,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<ProviderKeyCredential?> GetByIdAsync(
        int id,
        CancellationToken cancellationToken = default);

    Task<int> CreateAsync(
        ProviderKeyCredential credential,
        CancellationToken cancellationToken = default);

    Task<bool> UpdateAsync(
        ProviderKeyCredential credential,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default);

    Task<ProviderKeyCredential?> GetPrimaryKeyAsync(
        int providerId,
        CancellationToken cancellationToken = default);

    Task<List<ProviderKeyCredential>> GetEnabledKeysByProviderIdAsync(
        int providerId,
        CancellationToken cancellationToken = default);

    Task<bool> SetPrimaryKeyAsync(
        int providerId,
        int keyId,
        CancellationToken cancellationToken = default);

    Task<bool> HasKeyCredentialsAsync(
        int providerId,
        CancellationToken cancellationToken = default);

    Task<int> CountByProviderIdAsync(
        int providerId,
        CancellationToken cancellationToken = default);
}
