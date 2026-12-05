using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Unicode;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Models.Batches;
using ConduitLLM.Core.Utilities;
using ConduitLLM.Persistence;

namespace ConduitLLM.Providers.Batches;

internal static class BatchResponseParser
{
    // A download can be much larger than memory. Bound even an unterminated line.
    internal const int MaxRowBytes = 16 * 1024 * 1024;

    internal static BatchProviderFile ParseFile(JsonElement file) =>
        new(RequiredId(file, "id"), Text(file, "filename"), Text(file, "purpose"),
            Text(file, "status"), Number(file, "bytes"), Time(file, "created_at"), Time(file, "expires_at"));

    internal static BatchProviderJob ParseJob(JsonElement job)
    {
        var id = RequiredId(job, "id");
        var raw = Text(job, "status");
        var status = raw?.ToLowerInvariant() switch
        {
            "validating" => BatchProviderStatus.Validating,
            "in_progress" => BatchProviderStatus.InProgress,
            "finalizing" => BatchProviderStatus.Finalizing,
            "completed" => BatchProviderStatus.Completed,
            "failed" => BatchProviderStatus.Failed,
            "expired" => BatchProviderStatus.Expired,
            "cancelling" or "canceling" => BatchProviderStatus.Cancelling,
            "cancelled" or "canceled" => BatchProviderStatus.Cancelled,
            _ => BatchProviderStatus.Unknown
        };
        var counts = Field(job, "request_counts");
        var errors = Field(job, "errors");
        if (errors.ValueKind == JsonValueKind.Object && errors.TryGetProperty("data", out var data))
            errors = data;
        var details = new List<BatchProviderError>();
        if (errors.ValueKind == JsonValueKind.Array)
        {
            foreach (var error in errors.EnumerateArray())
                details.Add(ParseError(error));
        }
        else if (Present(errors) && Text(errors, "object") != "list")
            details.Add(ParseError(errors));
        if (Present(Field(job, "error")))
            details.Add(ParseError(job));

        return new(id, status, raw, Text(job, "input_file_id"), Text(job, "output_file_id"),
            Text(job, "error_file_id"), Count(counts, "total"), Count(counts, "completed"),
            Count(counts, "failed"), details, Text(job, "endpoint"), Text(job, "completion_window"),
            Time(job, "created_at"), Time(job, "expires_at"));
    }

    internal static BatchProviderError ParseError(JsonElement payload)
    {
        var error = Field(payload, "error");
        if (!Present(error)) error = payload;
        var detail = Field(error, "detail");
        if (detail.ValueKind == JsonValueKind.Array && detail.GetArrayLength() > 0)
            detail = detail[0];
        var code = Scalar(Field(error, "code")) ?? Scalar(Field(payload, "code"));
        var type = Text(error, "type") ?? Text(detail, "type");
        var message = Text(error, "message") ?? Text(payload, "message") ?? Scalar(error)
            ?? Scalar(detail) ?? Text(detail, "msg") ?? code ?? type ?? "Unspecified batch provider error.";
        var param = Text(error, "param");
        if (param is null && Field(detail, "loc") is { ValueKind: JsonValueKind.Array } location)
            param = string.Join(".", location.EnumerateArray().Select(Scalar));
        var line = Field(error, "line");
        return new(message, code, type, param,
            line.ValueKind == JsonValueKind.Number && line.TryGetInt32(out var n) ? n : null);
    }

    /// <summary>Reads one JSONL row at a time. The caller owns the stream and any transport retries.</summary>
    internal static async IAsyncEnumerable<BatchProviderRow> ParseRowsAsync(
        Stream stream, [EnumeratorCancellation] CancellationToken cancellationToken = default, string? modelAlias = null,
        Action<int>? invalidLine = null)
    {
        await foreach (var (number, row) in ReadDocumentsAsync(stream, cancellationToken, invalidLine))
        {
            BatchProviderRow result;
            try
            {
                result = ParseRow(row, modelAlias, preserveInvalidUsage: invalidLine != null);
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException or InvalidOperationException or ArgumentException)
            {
                if (invalidLine != null)
                {
                    invalidLine(number);
                    continue;
                }
                throw new InvalidDataException($"Invalid batch result line {number}. {ex.Message}", ex);
            }
            yield return result;
        }
    }

    internal static async Task CopyResultsAsync(Stream input, Stream destination, string alias, CancellationToken ct)
    {
        var output = new ArrayBufferWriter<byte>();
        await foreach (var (_, row) in ReadDocumentsAsync(input, ct))
        {
            output.ResetWrittenCount();
            using (var writer = new Utf8JsonWriter(output))
                BatchResultAlias.WriteRow(writer, row, alias);
            output.Write("\n"u8);
            await destination.WriteAsync(output.WrittenMemory, ct);
        }
    }

    // Each document is borrowed until the next read. Normalized rows own their returned body.
    private static async IAsyncEnumerable<(int Number, JsonElement Row)> ReadDocumentsAsync(
        Stream stream, [EnumeratorCancellation] CancellationToken ct, Action<int>? invalidLine = null)
    {
        await foreach (var line in BatchJsonLines.ReadAsync(stream, MaxRowBytes,
            static number => new InvalidDataException($"Batch result line {number} exceeds {MaxRowBytes} bytes."), ct, invalidLine))
        {
            JsonDocument? document;
            try { document = ParseLine(line.Bytes, line.Number); }
            catch (InvalidDataException) when (invalidLine != null)
            {
                invalidLine(line.Number);
                continue;
            }
            using var ownedDocument = document;
            if (document != null)
                yield return (line.Number, document.RootElement);
        }
    }

    private static JsonDocument? ParseLine(ReadOnlyMemory<byte> bytes, int number)
    {
        if (number == 1 && bytes.Span.StartsWith(System.Text.Encoding.UTF8.Preamble))
            bytes = bytes[System.Text.Encoding.UTF8.Preamble.Length..];
        if (bytes.Span.IndexOfAnyExcept((byte)' ', (byte)'\t', (byte)'\r') < 0)
            return null;
        if (!Utf8.IsValid(bytes.Span))
            throw new InvalidDataException($"Invalid UTF-8 on batch result line {number}.");
        try
        {
            // Duplicate identifiers or usage fields would make accounting ambiguous.
            return JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowDuplicateProperties = false });
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Invalid JSON on batch result line {number}.", ex);
        }
    }

    private static BatchProviderRow ParseRow(JsonElement row, string? modelAlias, bool preserveInvalidUsage)
    {
        var customId = RequiredId(row, "custom_id");
        var response = Field(row, "response");
        var status = Count(response, "status_code");
        var body = Field(response, "body");
        var groq = Field(body, "x_groq");
        var requestId = Text(response, "request_id") ?? Text(row, "request_id")
            ?? Text(Field(row, "error"), "request_id") ?? Text(groq, "id");
        BatchProviderError? error = null;
        if (Present(Field(row, "error")))
            error = ParseError(row);
        else if (Present(Field(body, "error")) || status is < 200 or >= 300)
            error = ParseError(body);
        else if (body.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Expected a response body or an error.");

        var outcome = error is null ? BatchItemOutcome.Succeeded : error.Code switch
        {
            "batch_expired" or "expired" => BatchItemOutcome.Expired,
            "batch_cancelled" or "batch_canceled" or "cancelled" or "canceled" => BatchItemOutcome.Cancelled,
            _ => BatchItemOutcome.Failed
        };
        var usage = Field(body, "usage");
        if (!Present(usage)) usage = Field(groq, "usage");
        if (!Present(usage)) usage = Field(response, "usage");
        if (!Present(usage)) usage = Field(row, "usage");
        var errorDetails = Present(Field(row, "error")) ? Field(row, "error") : Field(body, "error");
        if (!Present(usage)) usage = Field(errorDetails, "usage");
        BatchItemUsage? normalized;
        decimal? estimate;
        try
        {
            normalized = ParseUsage(usage);
            estimate = Amount(usage, "estimated_cost");
        }
        catch (InvalidDataException) when (preserveInvalidUsage)
        {
            // Keep a valid completion available. Ingestion records unresolved evidence
            // and retains the upstream file for reconciliation.
            normalized = null;
            estimate = null;
        }
        bool incomplete = normalized == null && (Present(usage) || HasCost(body) || HasCost(row) || HasCost(errorDetails));
        JsonElement? resultBody = modelAlias != null && body.ValueKind == JsonValueKind.Object
            ? BatchResultAlias.RestoreBody(body, modelAlias, error is null)
            : Present(body) ? body.Clone() : null;
        return new(customId, Text(row, "id"), requestId, status, resultBody,
            normalized, error, outcome, estimate, incomplete);
    }

    private static bool HasCost(JsonElement value) =>
        Present(Field(value, "cost")) || Present(Field(value, "estimated_cost"));

    private static BatchItemUsage? ParseUsage(JsonElement usage)
    {
        var input = Count(usage, "prompt_tokens") ?? Count(usage, "input_tokens");
        var output = Count(usage, "completion_tokens") ?? Count(usage, "output_tokens");
        // Incomplete chat usage stays unresolved even if a total is available.
        if (input is null || output is null) return null;

        var details = Field(usage, "prompt_tokens_details");
        if (!Present(details)) details = Field(usage, "input_tokens_details");
        var cached = Count(details, "cached_tokens") ?? Count(usage, "prompt_cache_hit_tokens") ?? 0;
        var written = Count(details, "cache_write_tokens") ?? 0;
        var completion = Field(usage, "completion_tokens_details");
        if (!Present(completion)) completion = Field(usage, "output_tokens_details");
        var reasoning = Count(completion, "reasoning_tokens") ?? Count(usage, "reasoning_tokens");
        // The frozen contract has one cache-write rate and no audio rate. Never collapse
        // mixed lifetimes or unexpected audio into ordinary text charges.
        var lifetimes = Field(details, "cache_write_tokens_details");
        int shortWrites = Count(lifetimes, "ttl_30m_tokens") ?? 0;
        int longWrites = Count(lifetimes, "ttl_12h_tokens") ?? 0;
        if ((shortWrites > 0 && longWrites > 0) || (Present(lifetimes) && (long)shortWrites + longWrites != written) ||
            Count(details, "audio_tokens") > 0 || Count(completion, "audio_tokens") > 0)
            return null;
        return new(input.Value, output.Value, cached, written, Amount(usage, "cost"), reasoning);
    }

    private static JsonElement Field(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var field) ? field : default;

    private static bool Present(JsonElement value) => value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);

    private static string? Scalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => ReadString(value),
        JsonValueKind.Number => value.GetRawText(),
        _ => null
    };

    private static string? Text(JsonElement value, string name) =>
        Field(value, name) is { ValueKind: JsonValueKind.String } field ? ReadString(field) : null;

    private static string? ReadString(JsonElement value)
    {
        try { return value.GetString(); }
        catch (InvalidOperationException ex)
        {
            // System.Text.Json defers decoding escaped surrogates until GetString.
            throw new InvalidDataException("Invalid Unicode in the batch provider response.", ex);
        }
    }

    private static string RequiredId(JsonElement value, string name) =>
        Text(value, name) is { } id && !string.IsNullOrWhiteSpace(id) ? id
            : throw new InvalidDataException($"Missing or invalid {name}.");

    private static long? Number(JsonElement value, string name)
    {
        var field = Field(value, name);
        if (!Present(field)) return null;
        return field.ValueKind == JsonValueKind.Number && field.TryGetInt64(out var n) && n >= 0
            ? n : throw new InvalidDataException($"Invalid {name}.");
    }

    private static int? Count(JsonElement value, string name)
    {
        var n = Number(value, name);
        return n > int.MaxValue ? throw new InvalidDataException($"Invalid {name}.") : (int?)n;
    }

    private static decimal? Amount(JsonElement value, string name)
    {
        var field = Field(value, name);
        if (!Present(field)) return null;
        return field.ValueKind == JsonValueKind.Number && field.TryGetDecimal(out var amount) && amount >= 0
            ? amount : throw new InvalidDataException($"Invalid {name}.");
    }

    private static DateTimeOffset? Time(JsonElement value, string name)
    {
        var seconds = Number(value, name);
        if (seconds is null) return null;
        return seconds <= DateTimeOffset.MaxValue.ToUnixTimeSeconds()
            ? DateTimeOffset.FromUnixTimeSeconds(seconds.Value) : throw new InvalidDataException($"Invalid {name}.");
    }
}
