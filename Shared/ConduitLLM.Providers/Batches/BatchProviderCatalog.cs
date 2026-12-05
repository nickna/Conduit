using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

using ConduitLLM.Configuration;
using ConduitLLM.Core.Models.Batches;

namespace ConduitLLM.Providers.Batches;

/// <summary>Only adapters with an explicitly supported native batch protocol are discoverable.</summary>
public static class BatchProviderCatalog
{
    private static readonly FrozenSet<string> OneDay =
        new[] { BatchProviderCapabilities.DefaultCompletionWindow }.ToFrozenSet(StringComparer.Ordinal);

    // Groq accepts durations from 24h through 7d. Expose whole hours and days in wire format.
    private static readonly FrozenSet<string> GroqWindows = Enumerable.Range(24, 168 - 24 + 1)
        .Select(hours => hours.ToString(CultureInfo.InvariantCulture) + "h")
        .Concat(Enumerable.Range(1, 7).Select(days => days.ToString(CultureInfo.InvariantCulture) + "d"))
        .ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenDictionary<ProviderType, BatchProviderCapabilities> Providers = new[]
    {
        // OpenAI documents eligibility per model and account-specific queued token limits.
        // https://developers.openai.com/api/docs/guides/batch
        new BatchProviderCapabilities(ProviderType.OpenAI, OneDay, SupportsFileDeletion: true,
            MaxFileBytes: 200_000_000L, MaxBatchesPerHour: 2_000),

        // The batch guide lists 200 MB, but the upload and create references both specify 100 MB.
        // Use the lower limit. Match the batch list against active models, including enterprise
        // Llama deployments when enabled for the account. Llama Guard 4 has been retired.
        // https://console.groq.com/docs/batch
        // https://console.groq.com/docs/api-reference
        // https://console.groq.com/docs/models
        new BatchProviderCapabilities(ProviderType.Groq, GroqWindows, SupportsFileDeletion: true,
            MaxFileBytes: 100_000_000L,
            EligibleModels: new[]
            {
                "openai/gpt-oss-20b",
                "openai/gpt-oss-120b",
                "llama-3.3-70b-versatile",
                "llama-3.1-8b-instant"
            }.ToFrozenSet(StringComparer.Ordinal)),

        // DeepInfra allows all supported real-time chat models and caps concurrency per user.
        // https://docs.deepinfra.com/batch/introduction
        new BatchProviderCapabilities(ProviderType.DeepInfra, OneDay, SupportsFileDeletion: true,
            MaxFileBytes: 200_000_000L, MaxConcurrentBatches: 100)
    }.ToFrozenDictionary(capabilities => capabilities.ProviderType);

    public static bool TryGet(ProviderType providerType, [NotNullWhen(true)] out BatchProviderCapabilities? capabilities) =>
        Providers.TryGetValue(providerType, out capabilities);

    public static BatchProviderCapabilities Get(ProviderType providerType) =>
        TryGet(providerType, out var capabilities) ? capabilities :
            throw new NotSupportedException($"Native batch inference is not supported for {providerType}.");
}
