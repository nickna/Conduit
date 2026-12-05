using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Exceptions;

namespace ConduitLLM.Core.Models.Batches;

/// <summary>Stable references only. Resolve the current secret for this exact credential when binding a client.</summary>
public readonly record struct BatchProviderAccount(
    int ProviderId, ProviderType ProviderType, int ProviderKeyCredentialId, short ProviderAccountGroup,
    string AccountFingerprint)
{
    /// <summary>Job-backed operations must retain the original submission parameters and result alias.</summary>
    public BatchProviderJobBinding? Job { get; private init; }

    public static BatchProviderAccount FromJob(BatchJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (job.AccountFingerprint is not { Length: 64 } fingerprint || !fingerprint.All(char.IsAsciiHexDigit))
            throw new ConfigurationException("The batch has no valid account fingerprint. Reconcile its original account before continuing.");
        if (string.IsNullOrWhiteSpace(job.ModelAlias))
            throw new ConfigurationException("The batch has no model alias.");
        return new(job.ProviderId, job.ProviderType, job.ProviderKeyCredentialId, job.ProviderAccountGroup,
            fingerprint.ToLowerInvariant())
        {
            Job = new(job.ModelAlias, job.ProviderModel, job.Endpoint, job.CompletionWindow, job.TotalCount, job.ProviderInputFileId)
        };
    }
}

public sealed record BatchProviderJobBinding(string ModelAlias, string ProviderModel, string Endpoint,
    string CompletionWindow, int RequestCount, string? ProviderInputFileId);

/// <summary>Admission facts describe the validated upstream file. Only protocol fields go on the wire.</summary>
public sealed record BatchSubmission(
    string InputFileId,
    string Model,
    bool ModelSupportsBatch,
    long Bytes,
    int RequestCount,
    string Endpoint = BatchProviderCapabilities.ChatEndpoint,
    string CompletionWindow = BatchProviderCapabilities.DefaultCompletionWindow,
    IReadOnlyDictionary<string, string>? Metadata = null);
