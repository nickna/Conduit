using System.Runtime.CompilerServices;
using System.Security.Cryptography;

using ConduitLLM.Configuration.Entities;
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
    public static BatchProviderAccount Bind(Provider provider, ProviderKeyCredential credential) =>
        BatchProviderEndpoint.Resolve(provider, credential).Account;

    public Task<IBatchProviderClient> CreateForJobAsync(BatchJob job, CancellationToken cancellationToken = default) =>
        CreateAsync(BatchProviderAccount.FromJob(job), cancellationToken);

    public async Task<IBatchProviderClient> CreateAsync(BatchProviderAccount account, CancellationToken cancellationToken = default)
    {
        // Admission can check decryptability and account configuration without making an HTTP request.
        var client = await ResolveAsync(account, cancellationToken);
        return account.Job is null ? client : new JobClient(this, account);
    }

    private async Task<OpenAICompatibleBatchClient> ResolveAsync(BatchProviderAccount account, CancellationToken cancellationToken)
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

        var endpoint = BatchProviderEndpoint.Resolve(provider, credential);
        if (!string.Equals(endpoint.Account.AccountFingerprint, account.AccountFingerprint, StringComparison.OrdinalIgnoreCase))
            throw new ConfigurationException("The pinned batch endpoint or account headers have changed.");

        // Never write plaintext back into the repository graph or expose decryption diagnostics to callers.
        string? key;
        try
        {
            key = protector.Reveal(credential.ApiKey);
        }
        catch (Exception ex) when (ex is InvalidOperationException or CryptographicException or FormatException)
        {
            throw new ConfigurationException("The pinned batch credential could not be decrypted.");
        }
        return new OpenAICompatibleBatchClient(endpoint, clients, key, account.Job?.ModelAlias);
    }

    // Workers can reuse a client across polls. Resolve again immediately before each operation
    // so a stale key, deleted account or changed endpoint cannot silently carry over.
    private sealed class JobClient(BatchProviderClientFactory factory, BatchProviderAccount account)
        : IBatchProviderClient, IRecoverableBatchResults
    {
        public BatchProviderCapabilities Capabilities => BatchProviderCatalog.Get(account.ProviderType);

        public async Task<BatchProviderFile> UploadAsync(Stream input, long bytes, CancellationToken cancellationToken = default)
        {
            var client = await factory.ResolveAsync(account, cancellationToken);
            return await client.UploadAsync(input, bytes, cancellationToken);
        }

        public async Task<BatchProviderJob> CreateAsync(BatchSubmission submission, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(submission);
            var job = account.Job!;
            if (submission.Model != job.ProviderModel || submission.Endpoint != job.Endpoint ||
                submission.CompletionWindow != job.CompletionWindow || submission.RequestCount != job.RequestCount ||
                (job.ProviderInputFileId != null && submission.InputFileId != job.ProviderInputFileId))
                throw new ConfigurationException("The batch submission does not match the persisted job.");
            var client = await factory.ResolveAsync(account, cancellationToken);
            return await client.CreateAsync(submission, cancellationToken);
        }

        public async Task<BatchProviderJob> GetAsync(string jobId, CancellationToken cancellationToken = default)
        {
            var client = await factory.ResolveAsync(account, cancellationToken);
            return await client.GetAsync(jobId, cancellationToken);
        }

        public async Task<BatchProviderJob> CancelAsync(string jobId, CancellationToken cancellationToken = default)
        {
            var client = await factory.ResolveAsync(account, cancellationToken);
            return await client.CancelAsync(jobId, cancellationToken);
        }

        public async Task DownloadFileAsync(string fileId, Stream destination, CancellationToken cancellationToken = default)
        {
            var client = await factory.ResolveAsync(account, cancellationToken);
            await client.DownloadFileAsync(fileId, destination, cancellationToken);
        }

        public async IAsyncEnumerable<BatchProviderRow> ReadResultsAsync(string fileId,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var client = await factory.ResolveAsync(account, cancellationToken);
            await foreach (var row in client.ReadResultsAsync(fileId, cancellationToken))
                yield return row;
        }

        public async Task DeleteFileAsync(string fileId, CancellationToken cancellationToken = default)
        {
            var client = await factory.ResolveAsync(account, cancellationToken);
            await client.DeleteFileAsync(fileId, cancellationToken);
        }

        public async IAsyncEnumerable<BatchProviderRow> ReadAvailableResultsAsync(string fileId, Action<int> invalidLine,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var client = await factory.ResolveAsync(account, cancellationToken);
            await foreach (var row in client.ReadAvailableResultsAsync(fileId, invalidLine, cancellationToken))
                yield return row;
        }
    }
}
