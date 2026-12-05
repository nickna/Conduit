using System.Text.Json;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Persistence;

namespace ConduitLLM.Core.Models.Batches;

/// <summary>Upstream progress is independent of the local worker and settlement states.</summary>
public enum BatchProviderStatus
{
    Unknown, Validating, InProgress, Finalizing, Completed, Failed, Expired, Cancelling, Cancelled
}

public sealed record BatchProviderError(
    string Message, string? Code = null, string? Type = null, string? Param = null, int? Line = null);

public sealed record BatchProviderFile(
    string Id, string? FileName, string? Purpose, string? Status, long? Bytes,
    DateTimeOffset? CreatedAt, DateTimeOffset? ExpiresAt);

public sealed record BatchProviderJob(
    string Id, BatchProviderStatus Status, string? RawStatus,
    string? InputFileId, string? OutputFileId, string? ErrorFileId,
    int? TotalCount, int? CompletedCount, int? FailedCount,
    IReadOnlyList<BatchProviderError> Errors,
    string? Endpoint, string? CompletionWindow, DateTimeOffset? CreatedAt, DateTimeOffset? ExpiresAt)
{
    public bool IsTerminal => Status is BatchProviderStatus.Completed or BatchProviderStatus.Failed
        or BatchProviderStatus.Expired or BatchProviderStatus.Cancelled;
}

/// <summary>
/// CustomId identifies the submitted item. Id identifies the provider's result row
/// and RequestId identifies the inference request. Body survives disposal of the download.
/// Missing usage means the charge is unresolved. An estimate is separate from reported cost.
/// </summary>
public sealed record BatchProviderRow(
    string CustomId, string? Id, string? RequestId, int? StatusCode,
    JsonElement? Body, BatchItemUsage? Usage, BatchProviderError? Error,
    BatchItemOutcome Outcome, decimal? EstimatedCost = null, bool HasIncompleteUsage = false);
