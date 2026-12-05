using System.Collections.Frozen;

using ConduitLLM.Configuration;

namespace ConduitLLM.Core.Models.Batches;

/// <summary>
/// Limits for one provider's chat batch adapter. A null quota means there is no
/// fixed value in the catalog. Account and model quotas can be more restrictive.
/// </summary>
public sealed record BatchProviderCapabilities(
    ProviderType ProviderType,
    FrozenSet<string> SupportedCompletionWindows,
    bool SupportsFileDeletion,
    long MaxFileBytes,
    FrozenSet<string>? EligibleModels = null,
    int? MaxBatchesPerHour = null,
    int? MaxConcurrentBatches = null)
{
    public const string ChatEndpoint = "/v1/chat/completions";
    public const string DefaultCompletionWindow = "24h";

    public int MaxRequests => 50_000;

    /// <summary>
    /// The selected upstream chat model must explicitly support batch processing.
    /// A provider's published model list, when available, further restricts that selection.
    /// </summary>
    public bool SupportsModel(string model, bool modelSupportsBatch) =>
        modelSupportsBatch && !string.IsNullOrWhiteSpace(model) && model == model.Trim() &&
        (EligibleModels is null || EligibleModels.Contains(model));

    /// <summary>Validate the rewritten upstream file and its submission parameters before dispatch.</summary>
    public void Validate(string model, bool modelSupportsBatch, string endpoint, string completionWindow,
        long bytes, int requestCount)
    {
        if (!SupportsModel(model, modelSupportsBatch))
            throw new ArgumentException($"The selected model is not eligible for {ProviderType} chat batches.", nameof(model));
        if (endpoint != ChatEndpoint)
            throw new ArgumentException($"Batch requests must target {ChatEndpoint}.", nameof(endpoint));
        if (completionWindow is null || !SupportedCompletionWindows.Contains(completionWindow))
            throw new ArgumentException($"Unsupported {ProviderType} batch completion window.", nameof(completionWindow));
        if (bytes < 1 || bytes > MaxFileBytes)
            throw new ArgumentOutOfRangeException(nameof(bytes), $"A batch file must contain 1 to {MaxFileBytes} bytes.");
        if (requestCount < 1 || requestCount > MaxRequests)
            throw new ArgumentOutOfRangeException(nameof(requestCount), $"A batch must contain 1 to {MaxRequests} requests.");
    }
}
