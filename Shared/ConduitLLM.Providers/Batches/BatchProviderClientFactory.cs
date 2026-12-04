using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Security;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models.Batches;

namespace ConduitLLM.Providers.Batches;

public sealed class BatchProviderClientFactory(
    IProviderRepository providers,
    IProviderSecretProtector protector,
    IHttpClientFactory clients) : IBatchProviderClientFactory
{
    public async Task<IBatchProviderClient> CreateAsync(BatchProviderAccount account, CancellationToken cancellationToken = default)
    {
        // Both repositories return a fresh provider graph. Never select a replacement
        // primary key when a job's files belong to a different credential or account.
        _ = BatchProviderCatalog.Get(account.ProviderType);
        var provider = await providers.GetByIdAsync(account.ProviderId, cancellationToken);
        if (provider == null || !provider.IsEnabled || provider.Id != account.ProviderId || provider.ProviderType != account.ProviderType)
            throw new ConfigurationException("The batch provider is unavailable or has changed type.");

        var credential = provider.ProviderKeyCredentials.SingleOrDefault(key =>
            key.Id == account.ProviderKeyCredentialId && key.ProviderId == account.ProviderId &&
            key.ProviderAccountGroup == account.ProviderAccountGroup && key.IsEnabled);
        if (credential == null)
            throw new ConfigurationException("The pinned batch credential is unavailable or has changed account.");

        // Never write plaintext back into the repository graph.
        return new OpenAICompatibleBatchClient(provider, credential, clients, protector.Reveal(credential.ApiKey));
    }
}
