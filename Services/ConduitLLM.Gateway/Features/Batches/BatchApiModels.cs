using System.Text.Json;
using System.Text.Json.Serialization;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Gateway.Serialization;
using ConduitLLM.Gateway.Services.Batches;

namespace ConduitLLM.Gateway.Endpoints;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BatchCreateRequest(string InputFileId, string Endpoint, string CompletionWindow,
    Dictionary<string, string>? Metadata = null);

public sealed record BatchRequestCounts(int Total, int Completed, int Failed);
public sealed record BatchErrorDetail(string Message, string? Code, string? Param, int? Line);
public sealed record BatchErrors(BatchErrorDetail[] Data)
{
    public string Object => "list";
}

public sealed record BatchPage(BatchObject[] Data, bool HasMore,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? FirstId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? LastId)
{
    public string Object => "list";
}

/// <summary>Only local identifiers, caller metadata and sanitized progress cross the public boundary.</summary>
public sealed record BatchObject(
    string Id, string InputFileId, string Model, string Endpoint, string CompletionWindow, string Status,
    long CreatedAt, long? InProgressAt, long? FinalizingAt, long? ExpiresAt, long? CancellingAt,
    long? CompletedAt, long? FailedAt, long? ExpiredAt, long? CancelledAt,
    string? OutputFileId, string? ErrorFileId, BatchRequestCounts RequestCounts,
    Dictionary<string, string>? Metadata, BatchErrors? Errors)
{
    public string Object => "batch";

    internal static BatchObject From(BatchJob job)
    {
        var progress = BatchProgress.FromJob(job);
        var status = job.State switch
        {
            BatchJobState.Completed => "completed",
            BatchJobState.Cancelled => "cancelled",
            BatchJobState.Expired => "expired",
            BatchJobState.Failed => "failed",
            _ when job.CancellationRequestedAt.HasValue => "cancelling",
            BatchJobState.NeedsReconciliation => "in_progress",
            BatchJobState.Finalizing => "finalizing",
            BatchJobState.Polling => progress.Status switch
            {
                "validating" => "validating",
                "cancelling" => "cancelling",
                "finalizing" => "finalizing",
                _ => "in_progress"
            },
            _ => "validating"
        };
        var terminal = status is "completed" or "cancelled" or "expired" or "failed";
        var errors = progress.Errors.Select(error =>
            new BatchErrorDetail(error.Message, error.Code, error.Param, error.Line)).ToList();
        if (job.State == BatchJobState.NeedsReconciliation)
        {
            errors.RemoveAll(error => error.Code == "reconciliation_required");
            errors.Add(new("The upstream outcome is uncertain. Contact the operator for reconciliation. Do not resubmit this batch.",
                "reconciliation_required", null, null));
        }

        var counts = new BatchRequestCounts(job.TotalCount,
            terminal ? job.CompletedCount : progress.CompletedCount ?? job.CompletedCount,
            terminal ? job.FailedCount : progress.FailedCount ?? job.FailedCount);
        var metadata = job.MetadataJson is null ? null :
            JsonSerializer.Deserialize(job.MetadataJson, GatewayHttpJsonContext.Default.DictionaryStringString);
        var finished = Unix(job.CompletedAt);
        return new(job.Id, job.InputFileId, job.ModelAlias, job.Endpoint, job.CompletionWindow, status,
            new DateTimeOffset(job.CreatedAt).ToUnixTimeSeconds(),
            Unix(progress.InProgressAt), Unix(progress.FinalizingAt), Unix(progress.ExpiresAt),
            Unix(progress.CancellingAt ?? job.CancellationRequestedAt),
            status == "completed" ? finished : null, status == "failed" ? finished : null,
            status == "expired" ? finished : null, status == "cancelled" ? finished : null,
            job.OutputFileId, job.ErrorFileId, counts, metadata, errors.Count == 0 ? null : new(errors.ToArray()));
    }

    private static long? Unix(DateTime? value) => value is { } time ? new DateTimeOffset(time).ToUnixTimeSeconds() : null;
}
