using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models.Batches;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;

using Microsoft.Extensions.Options;

namespace ConduitLLM.Gateway.Services.Batches;

internal sealed record BatchIngestion(BatchFile? OutputFile, BatchFile? ErrorFile, bool NeedsReconciliation,
    IReadOnlyList<BatchProviderError> Errors);

/// <summary>
/// Stage both upstream files before publishing any row. The worker atomically attaches
/// the returned descriptors under its lease. Uncommitted private objects are swept as orphans.
/// </summary>
internal sealed class BatchResultIngestor(IBatchRuntimeStore store, IBatchObjectStore objects,
    IOptions<BatchFileOptions> options, TimeProvider? clock = null)
{
    private sealed record Staged(long Offset, int Length, BatchItemOutcome Outcome, string? UsageJson, string Digest);

    private sealed class Slot(int line)
    {
        public int Line { get; } = line;
        public Staged? Result { get; set; }
        public bool Conflict { get; set; }
    }

    internal static BatchProviderError SafeError(BatchProviderError error)
    {
        // A syntactically valid provider code can still contain a secret or a caller's text.
        string code = error.Code switch
        {
            "batch_expired" or "expired" => "batch_expired",
            "batch_cancelled" or "batch_canceled" or "cancelled" or "canceled" => "batch_cancelled",
            "invalid_request_error" or "invalid_request" or "invalid_jsonl" or "invalid_json" or
            "invalid_url" or "invalid_model" or "model_not_found" or "invalid_value" or "missing_required_parameter" or
            "invalid_prompt" or "context_length_exceeded" or "content_policy_violation" or "rate_limit_exceeded" or
            "token_limit_exceeded" or "request_timeout" or "server_error" or "internal_error" or "batch_failed" => error.Code,
            _ => "batch_provider_error"
        };
        return new(code switch
        {
            "batch_expired" => "The batch request expired.",
            "batch_cancelled" => "The batch request was cancelled.",
            _ => "The provider reported a batch error."
        }, code, Line: error.Line is > 0 ? error.Line : null);
    }

    internal async Task<BatchIngestion> IngestAsync(BatchJob job, BatchLease lease, IBatchProviderClient client,
        BatchProgress progress, CancellationToken ct)
    {
        if (job.Id != lease.JobId) throw new BatchLeaseLostException();

        // Keep only fixed-size lookup keys and offsets in memory. The second manifest pass
        // supplies the original IDs for fenced writes and produces files in input order.
        var slots = new Dictionary<string, Slot>(StringComparer.Ordinal);
        var issues = new Dictionary<string, BatchProviderError>(StringComparer.Ordinal);
        void Flag(string code, string message) => issues.TryAdd(code, new(message, code));

        await foreach (var item in ManifestAsync(job, ct))
            slots.Add(Key(item.CustomId), new(item.LineNumber));
        if (slots.Count != job.TotalCount)
            Flag("batch_manifest_mismatch", "The batch manifest count is inconsistent.");

        await using var staged = BatchTemporaryFile.Open();
        await ReadProviderFilesAsync(job, client, slots, staged, Flag, ct);

        // Inline provider diagnostics refer to one-based input lines. A job-wide error
        // alone cannot prove that any particular request completed or went unbilled.
        var errors = progress.Errors.Select(SafeError).ToList();
        var inline = errors.Where(e => e.Line.HasValue).ToLookup(e => e.Line!.Value);
        await using var output = BatchTemporaryFile.Open();
        await using var failures = BatchTemporaryFile.Open();
        var buffer = new byte[64 * 1024];
        int completed = 0, failed = 0, interrupted = 0, matchedLines = 0;
        await foreach (var item in ManifestAsync(job, ct))
        {
            var slot = slots[Key(item.CustomId)];
            if (inline.Contains(item.LineNumber))
            {
                matchedLines++;
                await AddInlineErrorsAsync(job, item.CustomId, slot, inline[item.LineNumber], staged, Flag, ct);
            }
            if (slot.Conflict)
            {
                Flag("batch_result_conflict", "Conflicting provider results require reconciliation.");
                continue;
            }
            if (slot.Result is not { } result)
            {
                Flag("batch_result_missing", "The provider did not report every request.");
                continue;
            }

            var write = await store.RecordItemAsync(lease, new BatchItem
            {
                JobId = job.Id, CustomId = item.CustomId, LineNumber = item.LineNumber,
                Outcome = result.Outcome, UsageJson = result.UsageJson, ResultDigest = result.Digest
            }, ct);
            BatchWorkerMetrics.Item(job.ProviderType, result.Outcome, write);
            if (write == BatchWriteResult.LeaseLost) throw new BatchLeaseLostException();
            if (write is not (BatchWriteResult.Applied or BatchWriteResult.AlreadyApplied))
            {
                Flag("batch_result_conflict", "Conflicting provider results require reconciliation.");
                continue;
            }

            bool success = result.Outcome == BatchItemOutcome.Succeeded;
            if (success) completed++;
            else if (result.Outcome == BatchItemOutcome.Failed) failed++;
            else interrupted++;

            staged.Position = result.Offset;
            var destination = success ? output : failures;
            for (int remaining = result.Length; remaining > 0;)
            {
                int size = Math.Min(remaining, buffer.Length);
                await staged.ReadExactlyAsync(buffer.AsMemory(0, size), ct);
                await destination.WriteAsync(buffer.AsMemory(0, size), ct);
                remaining -= size;
            }
        }
        if (matchedLines != inline.Count || progress.Errors.Any(e => e.Line is <= 0))
            Flag("batch_result_unknown", "The provider returned an unrecognized request.");
        // Some providers count unexecuted expired or cancelled lines as failures.
        if ((progress.CompletedCount is int expected && expected != completed) ||
            (progress.FailedCount is int expectedFailures && expectedFailures != failed && expectedFailures != failed + interrupted))
            Flag("batch_count_mismatch", "The reported request counts do not match the results.");

        errors.AddRange(issues.Values);
        var outputFile = await UploadAsync(job, output, BatchFilePurpose.Output, ct);
        var errorFile = await UploadAsync(job, failures, BatchFilePurpose.Error, ct);
        return new(outputFile, errorFile, issues.Count != 0, errors);
    }

    private static async Task ReadProviderFilesAsync(BatchJob job, IBatchProviderClient client,
        Dictionary<string, Slot> slots, FileStream staged, Action<string, string> flag, CancellationToken ct)
    {
        void Invalid(int _) => flag("batch_result_invalid", "Some provider result rows could not be read.");
        foreach (var fileId in new[] { job.ProviderOutputFileId, job.ProviderErrorFileId }.Distinct(StringComparer.Ordinal))
        {
            if (fileId is null) continue;
            try
            {
                var rows = client is IRecoverableBatchResults recoverable
                    ? recoverable.ReadAvailableResultsAsync(fileId, Invalid, ct)
                    : client.ReadResultsAsync(fileId, ct);
                await foreach (var row in rows.WithCancellation(ct))
                {
                    ct.ThrowIfCancellationRequested();
                    if (!slots.TryGetValue(Key(row.CustomId), out var slot))
                    {
                        flag("batch_result_unknown", "The provider returned an unrecognized request.");
                        continue;
                    }
                    await StageAsync(job, slot, row, staged, flag, ct);
                }
            }
            catch (BatchProviderException ex) when (ex.Kind is BatchFailureKind.InvalidResponse or BatchFailureKind.Rejected)
            {
                BatchWorkerMetrics.FailedOperation(job.ProviderType, ex.Kind);
                flag("batch_file_unavailable", "A provider result file could not be read.");
            }
            catch (InvalidDataException)
            {
                Invalid(0);
            }
        }
    }

    private static async Task AddInlineErrorsAsync(BatchJob job, string customId, Slot slot,
        IEnumerable<BatchProviderError> errors, FileStream staged, Action<string, string> flag, CancellationToken ct)
    {
        foreach (var error in errors)
        {
            var outcome = error.Code switch
            {
                "batch_cancelled" => BatchItemOutcome.Cancelled,
                "batch_expired" => BatchItemOutcome.Expired,
                _ => BatchItemOutcome.Failed
            };
            if (slot.Result is { } existing)
            {
                // Multiple validation messages for the same failed line are common.
                // Prefer the detailed file evidence when the outcomes agree.
                slot.Conflict |= outcome != existing.Outcome;
                continue;
            }
            staged.Position = staged.Length;
            await StageAsync(job, slot, new(customId, null, null, null, null, null, error, outcome),
                staged, flag, ct);
        }
    }

    private static string Key(string id) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(id)));

    private async IAsyncEnumerable<BatchItem> ManifestAsync(BatchJob job, [EnumeratorCancellation] CancellationToken ct)
    {
        int after = 0;
        while (true)
        {
            var page = await store.ListItemsAsync(job.VirtualKeyId, job.Id, after, 500, ct);
            if (page.Count == 0) yield break;
            foreach (var item in page)
            {
                if (item.JobId != job.Id || item.LineNumber <= after)
                    throw new InvalidDataException("Invalid batch manifest order or ownership.");
                after = item.LineNumber;
                yield return item;
            }
        }
    }

    private static async Task StageAsync(BatchJob job, Slot slot, BatchProviderRow row, FileStream staged,
        Action<string, string> flag, CancellationToken ct)
    {
        if (slot.Conflict) return;
        bool success = row.Outcome == BatchItemOutcome.Succeeded;
        if (row.Outcome == BatchItemOutcome.Pending || !Enum.IsDefined(row.Outcome) ||
            (success && (row.Error != null || row.StatusCode is < 200 or >= 300 ||
                row.Body is not { ValueKind: JsonValueKind.Object })))
        {
            flag("batch_result_invalid", "Some provider result rows could not be read.");
            slot.Conflict = true;
            return;
        }
        var usage = row.HasIncompleteUsage ? null : row.Usage;
        if (usage != null && (usage.InputTokens < 0 || usage.OutputTokens < 0 || usage.CachedInputTokens < 0 ||
            usage.CacheWriteTokens < 0 || (long)usage.CachedInputTokens + usage.CacheWriteTokens > usage.InputTokens ||
            usage.ProviderReportedCost < 0 || usage.ReasoningTokens < 0 || usage.ReasoningTokens > usage.OutputTokens))
        {
            usage = null;
        }
        if (usage is null && row.Usage == null && !row.HasIncompleteUsage && row.EstimatedCost == null &&
            !ReportsUsage(row.Body) && ConfirmedUnbilled(row))
            usage = new(0, 0);
        if (usage is null)
            flag("batch_usage_missing", "A potentially billable request has no complete usage report.");
        var json = usage == null ? null : JsonSerializer.Serialize(usage, BatchAccountingJsonContext.Default.BatchItemUsage);
        ReadOnlyMemory<byte> bytes;
        string digest;
        try
        {
            bytes = BatchResultJson.Write(job, slot.Line, row);
            digest = BatchResultJson.Digest(row, bytes.Span);
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException or ArgumentException)
        {
            flag("batch_result_invalid", "Some provider result rows could not be read.");
            slot.Conflict = true;
            return;
        }
        if (slot.Result is { } previous)
        {
            slot.Conflict = previous.Digest != digest || previous.Outcome != row.Outcome || previous.UsageJson != json;
            return;
        }
        slot.Result = new(staged.Position, bytes.Length, row.Outcome, json, digest);
        await staged.WriteAsync(bytes, ct);
    }

    private static bool ConfirmedUnbilled(BatchProviderRow row)
    {
        // Match individual evidence only. A job-wide expiry or cancellation can contain
        // charged completions. Timeouts and unknown failures are not proof of zero spend.
        if (row.Outcome is BatchItemOutcome.Expired or BatchItemOutcome.Cancelled) return true;
        if (row.Outcome != BatchItemOutcome.Failed) return false;
        if (row.StatusCode is >= 500) return false;
        return row.Error?.Code is "invalid_request_error" or "invalid_request" or "invalid_jsonl" or "invalid_json" or
            "invalid_url" or "invalid_model" or "model_not_found" or "invalid_value" or "missing_required_parameter" or
            "invalid_prompt" or "context_length_exceeded";
    }

    private static bool ReportsUsage(JsonElement? body)
    {
        if (body is not { ValueKind: JsonValueKind.Object } value) return false;
        return HasUsage(value) || (value.TryGetProperty("x_groq", out var groq) &&
            groq.ValueKind == JsonValueKind.Object && HasUsage(groq));

        static bool HasUsage(JsonElement value) =>
            value.EnumerateObject().Any(p => p.Name is "usage" or "cost" or "estimated_cost" &&
                p.Value.ValueKind != JsonValueKind.Null);
    }

    private async Task<BatchFile?> UploadAsync(BatchJob job, FileStream stream, BatchFilePurpose purpose, CancellationToken ct)
    {
        if (stream.Length == 0) return null;
        var key = Guid.NewGuid().ToString("N");
        stream.Position = 0;
        await objects.PutAsync(key, stream, ct);
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        return new BatchFile
        {
            Id = $"file-{Guid.NewGuid():N}", ObjectKey = key, VirtualKeyId = job.VirtualKeyId,
            FileName = purpose == BatchFilePurpose.Output ? "batch-output.jsonl" : "batch-errors.jsonl",
            Purpose = purpose, SizeBytes = stream.Length, CreatedAt = now, ExpiresAt = now.AddDays(options.Value.RetentionDays)
        };
    }
}
