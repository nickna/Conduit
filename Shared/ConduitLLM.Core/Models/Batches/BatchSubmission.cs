using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;

namespace ConduitLLM.Core.Models.Batches;

/// <summary>Stable references only. Resolve the current secret for this exact credential when binding a client.</summary>
public readonly record struct BatchProviderAccount(
    int ProviderId, ProviderType ProviderType, int ProviderKeyCredentialId, short ProviderAccountGroup)
{
    public static BatchProviderAccount FromJob(BatchJob job) =>
        new(job.ProviderId, job.ProviderType, job.ProviderKeyCredentialId, job.ProviderAccountGroup);
}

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
