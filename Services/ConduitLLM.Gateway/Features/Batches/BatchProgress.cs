using System.Text.Json;
using System.Text.Json.Serialization;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Models.Batches;

namespace ConduitLLM.Gateway.Services.Batches;

// Persist only normalized, caller-safe diagnostics. Upstream identities have dedicated private columns.
internal sealed record BatchProgress
{
    public string? Status { get; init; }
    public string? TerminalStatus { get; init; }
    public DateTime? InProgressAt { get; init; }
    public DateTime? FinalizingAt { get; init; }
    public DateTime? ExpiresAt { get; init; }
    public DateTime? CancellingAt { get; init; }
    public int? CompletedCount { get; init; }
    public int? FailedCount { get; init; }
    public IReadOnlyList<BatchProviderError> Errors { get; init; } = [];
    public long UploadBytes { get; init; }
    public int Attempts { get; init; }
    public int Polls { get; init; }
    public bool CancelSent { get; init; }
    public bool NoInvocation { get; init; }
    // Private operator evidence. Public batch DTOs expose only sanitized lifecycle details.
    public decimal? ConfirmedCharge { get; init; }
    public BatchResolutionIntent? Resolution { get; init; }
    public BatchAttachment? Attachment { get; init; }

    public static BatchProgress FromJob(BatchJob job) => job.ProgressJson == null ? new() :
        JsonSerializer.Deserialize(job.ProgressJson, BatchWorkerJsonContext.Default.BatchProgress)
        ?? throw new InvalidDataException("Invalid batch progress.");
    public string Serialize() => JsonSerializer.Serialize(this, BatchWorkerJsonContext.Default.BatchProgress);
    public BatchProgress Error(string code, string message) =>
        this with { Errors = [.. Errors, new BatchProviderError(message, code)] };
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(BatchProgress))]
[JsonSerializable(typeof(BatchResolutionPlan))]
[JsonSerializable(typeof(BatchBillingInspection))]
[JsonSerializable(typeof(BatchLineInspection))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal partial class BatchWorkerJsonContext : JsonSerializerContext;
