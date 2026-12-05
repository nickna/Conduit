using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Unicode;

using ConduitLLM.Configuration;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Models.Batches;
using ConduitLLM.Core.Serialization;
using ConduitLLM.Core.Utilities;
using ConduitLLM.Gateway.Endpoints;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Providers.Batches;
using ConduitLLM.Providers.OpenAICompatible;

using Microsoft.Extensions.Options;

namespace ConduitLLM.Gateway.Services.Batches;

public sealed class BatchInputException(int line, string message, bool tooLarge = false)
    : Exception($"Line {line}. {message}")
{
    public int Line { get; } = line;
    public bool TooLarge { get; } = tooLarge;
}

public sealed record BatchRewriteTarget(
    ProviderType ProviderType, string ModelAlias, string ProviderModel, bool ModelSupportsBatch,
    int? ModelMaxOutputTokens = null, string CompletionWindow = BatchProviderCapabilities.DefaultCompletionWindow);

public sealed record BatchRewriteItem(
    string CustomId, int LineNumber, ChatCompletionRequest Request, int MaximumOutputTokens);

public sealed record BatchFileSummary(string ModelAlias, int RequestCount, long Bytes);

/// <summary>Validates the original file and prepares a separate, provider-specific staging stream.</summary>
public sealed class BatchJsonlProcessor(
    IOptions<BillingAdmissionOptions> billing, IOptions<BatchFileOptions> files)
{
    private const int MaxRequests = 50_000;
    private readonly long _maxBytes = Math.Min(200_000_000L, files.Value.MaxFileBytes);
    private readonly int _maxLineBytes = files.Value.MaxLineBytes;

    public Task ValidateAsync(Stream input, int maxLineBytes, CancellationToken ct) =>
        InspectAsync(input, maxLineBytes, ct);

    public Task<BatchFileSummary> InspectAsync(Stream input, int maxLineBytes, CancellationToken ct) =>
        ProcessAsync(input, maxLineBytes, null, null, null, ct);

    /// <summary>
    /// Only publish the destination and manifest after successful completion. On failure discard
    /// both. The optional observer can accumulate accounting evidence without retaining prompts.
    /// MaximumOutputTokens includes every requested choice.
    /// </summary>
    public Task<BatchFileSummary> RewriteAsync(
        Stream input, Stream destination, int maxLineBytes, BatchRewriteTarget target, CancellationToken ct,
        Func<BatchRewriteItem, CancellationToken, ValueTask>? observe = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(destination);
        if (ReferenceEquals(input, destination))
            throw new ArgumentException("Batch rewriting requires a separate destination.", nameof(destination));
        return ProcessAsync(input, maxLineBytes, destination, target, observe, ct);
    }

    private async Task<BatchFileSummary> ProcessAsync(Stream input, int maxLineBytes, Stream? destination,
        BatchRewriteTarget? target, Func<BatchRewriteItem, CancellationToken, ValueTask>? observe, CancellationToken ct)
    {
        maxLineBytes = Math.Min(maxLineBytes, _maxLineBytes);
        var caps = target is null ? null : BatchProviderCatalog.Get(target.ProviderType);
        var output = new ArrayBufferWriter<byte>();
        // Retaining unbounded caller IDs could keep nearly the whole file alive.
        // Hash the decoded, case-sensitive value so escaped spellings compare equally.
        var ids = new HashSet<string>(StringComparer.Ordinal);
        string? alias = null;
        long bytes = 0;
        await foreach (var line in BatchJsonLines.ReadAsync(input, maxLineBytes,
            static n => new BatchInputException(n, "The input line exceeds the byte limit.", true), ct))
        {
            int n = line.Number;
            if (line.EndOffset > _maxBytes)
                throw new BatchInputException(n, "The input file exceeds the byte limit.", true);
            if (n > MaxRequests)
                throw new BatchInputException(n, "The batch exceeds the request limit.", true);

            var (id, request) = Parse(line);
            if (!ids.Add(Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(id)))))
                throw new BatchInputException(n, "Duplicate custom_id.");
            alias ??= request.Model;
            if (request.Model != alias || (target != null && target.ModelAlias != alias))
                throw new BatchInputException(n, "All rows must use the same selected model alias.");

            if (target is null)
            {
                bytes = line.EndOffset;
                continue;
            }

            var bound = ApplyOutputBound(request, target, n);
            output.ResetWrittenCount();
            WriteRow(output, id, request, target.ProviderModel, n);
            if (output.WrittenCount > maxLineBytes)
                throw new BatchInputException(n, "The rewritten line exceeds the byte limit.", true);
            output.Write("\n"u8);
            bytes += output.WrittenCount;
            if (bytes > _maxBytes)
                throw new BatchInputException(n, "The rewritten file exceeds the Gateway byte limit.", true);
            // Check cumulative wire bytes including each newline. The last check covers
            // the complete submission, even when mapping expanded the original request.
            try
            {
                caps!.Validate(target.ProviderModel, target.ModelSupportsBatch, BatchProviderCapabilities.ChatEndpoint,
                    target.CompletionWindow, bytes, n);
            }
            catch (ArgumentOutOfRangeException)
            {
                throw new BatchInputException(n, "The rewritten file exceeds the provider's batch limits.", true);
            }
            catch (ArgumentException)
            {
                throw new BatchInputException(n, "The selected model or completion window is ineligible for this provider.");
            }
            await destination!.WriteAsync(output.WrittenMemory, ct);
            if (observe != null)
                await observe(new(id, n, request, bound), ct);
        }
        if (alias is null)
            throw new BatchInputException(1, "A batch must contain at least one request.");
        return new(alias, ids.Count, bytes);
    }

    private static (string Id, ChatCompletionRequest Request) Parse(BatchJsonLine line)
    {
        int n = line.Number;
        var bytes = line.Bytes;
        if (n == 1 && bytes.Span.StartsWith(Encoding.UTF8.Preamble))
            bytes = bytes[Encoding.UTF8.Preamble.Length..];
        if (!Utf8.IsValid(bytes.Span))
            throw new BatchInputException(n, "Expected UTF-8 JSON.");
        try
        {
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var row = doc.RootElement;
            if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("custom_id", out var id) ||
                id.ValueKind != JsonValueKind.String || id.GetString() is not { } customId ||
                string.IsNullOrWhiteSpace(customId) || customId.Contains('\0'))
                throw new BatchInputException(n, "A nonempty string custom_id is required.");
            if (!row.TryGetProperty("method", out var method) || !method.ValueEquals("POST") ||
                !row.TryGetProperty("url", out var url) || !url.ValueEquals(BatchProviderCapabilities.ChatEndpoint))
                throw new BatchInputException(n, "Expected POST /v1/chat/completions.");
            if (!row.TryGetProperty("body", out var body) || body.ValueKind != JsonValueKind.Object)
                throw new BatchInputException(n, "Expected a chat request body.");
            var request = body.Deserialize(CoreHttpJsonContext.Default.ChatCompletionRequest)!;
            ValidateChat(request, n);
            return (customId, request);
        }
        catch (InvalidRequestException ex)
        {
            // Shared content validation emits fixed messages and paths, without the submitted values.
            throw new BatchInputException(n, $"Invalid {ex.Param}. {ex.Message}");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or FormatException or OverflowException)
        {
            // JSON and converter exceptions can contain prompts, tool arguments and caller identifiers.
            throw new BatchInputException(n, "Invalid JSON or chat request fields.");
        }
    }

    private static void ValidateChat(ChatCompletionRequest request, int line)
    {
        if (string.IsNullOrWhiteSpace(request.Model) || request.Model.Contains('\0') || request.Messages is not { Count: > 0 })
            throw new BatchInputException(line, "A model alias and at least one message are required.");
        if (request.Stream == true || request.StreamOptions != null)
            throw new BatchInputException(line, "Streaming is unavailable for batch requests.");
        if (request.EnableAgenticMode == true || request.MaxAgenticIterations != null || request.FunctionConfigurationIds != null)
            throw new BatchInputException(line, "Automatic agentic execution and configured functions are unavailable in batches.");
        // Unknown fields otherwise pass through to providers. Reject alternate spellings that
        // could bypass the checks or introduce a second upstream execution or token control.
        if (request.ExtensionData?.Keys.Any(ReservedExtension) == true)
            throw new BatchInputException(line, "Unsupported batch execution option.");
        RejectAccountReferences(request.ExtensionData, line);
        if (request.MaxTokens is <= 0 || request.MaxCompletionTokens is <= 0 ||
            (request.MaxTokens != null && request.MaxCompletionTokens != null) || request.N is <= 0)
            throw new BatchInputException(line, "Use positive token and choice limits and only one output-token field.");
        if (request.Temperature is < 0 or > 2 || request.TopP is < 0 or > 1 ||
            request.PresencePenalty is < -2 or > 2 || request.FrequencyPenalty is < -2 or > 2 ||
            request.Stop is { Count: > 4 })
            throw new BatchInputException(line, "Invalid chat sampling options.");
        ChatContentValidationFilter.Validate(request);
        foreach (var message in request.Messages)
        {
            RejectAccountReferences(message.ExtensionData, line);
            // Chat audio replay takes an ID from the upstream account. Only inline
            // input_audio is safe while no owner-checked translation exists.
            if (message.Audio is not null)
                throw new BatchInputException(line, "Provider audio references are unavailable in batches.");
            if (message.Content is JsonElement { ValueKind: JsonValueKind.Array } parts)
                ValidateInlineFiles(parts, line);
            if (message.Role is not ("system" or "developer" or "user" or "assistant" or "tool" or "function"))
                throw new BatchInputException(line, "Unsupported message role.");
            if (message.Role == "tool" && string.IsNullOrWhiteSpace(message.ToolCallId))
                throw new BatchInputException(line, "A tool message requires tool_call_id.");
            if (message.Content is null && !(message.Role == "assistant" &&
                (message.ToolCalls is { Count: > 0 } ||
                 message.ExtensionData?.ContainsKey("function_call") == true ||
                 message.ExtensionData?.ContainsKey("refusal") == true)))
                throw new BatchInputException(line, "Missing message content.");
            if (message.ToolCalls?.Any(call => call?.Type != "function" || string.IsNullOrWhiteSpace(call.Id) ||
                string.IsNullOrWhiteSpace(call.Function?.Name) || call.Function.Arguments is null) == true)
                throw new BatchInputException(line, "Invalid tool call.");
        }
        if (request.Tools?.Any(tool => tool?.Type != "function" || string.IsNullOrWhiteSpace(tool.Function?.Name)) == true ||
            request.Functions?.Any(function => string.IsNullOrWhiteSpace(function?.Name)) == true)
            throw new BatchInputException(line, "Invalid function definition.");
        if (request.ResponseFormat is { } format &&
            (format.Type is not ("text" or "json_object" or "json_schema") ||
             (format.Type == "json_schema" && (string.IsNullOrWhiteSpace(format.JsonSchema?.Name) ||
                 format.JsonSchema.Schema.ValueKind != JsonValueKind.Object))))
            throw new BatchInputException(line, "Invalid response format.");
    }

    private static void ValidateInlineFiles(JsonElement parts, int line)
    {
        foreach (var part in parts.EnumerateArray())
        {
            if (!part.GetProperty("type").ValueEquals("file")) continue;
            var file = part.GetProperty("file"); // Shape checked by ChatContentValidationFilter.
            if (file.EnumerateObject().Any(p => p.Name.Replace("_", "").Equals("fileid", StringComparison.OrdinalIgnoreCase)) ||
                !file.TryGetProperty("file_data", out var data) || string.IsNullOrWhiteSpace(data.GetString()))
                throw new BatchInputException(line, "File content requires inline file_data. Provider file_id references are unavailable.");
        }
    }

    private static void RejectAccountReferences(Dictionary<string, JsonElement>? fields, int line)
    {
        // Restrict execution fields, without interpreting tool arguments or user schemas as references.
        if (fields?.Keys.Any(k => k.Replace("_", "").ToLowerInvariant() is
            "fileid" or "fileids" or "audio" or "audioid" or "vectorstoreids" or "previousresponseid" or
            "conversation" or "conversationid" or "prompt" or "promptid" or "assistantid" or "threadid") == true)
            throw new BatchInputException(line, "References to provider account resources are unavailable in batches.");
    }

    private static bool ReservedExtension(string key) => key.Replace("_", "").ToLowerInvariant() is
        "model" or "messages" or "stream" or "streamoptions" or "agenticmode" or "enableagenticmode" or
        "maxagenticiterations" or "maxiterations" or "functionconfigurationids" or "maxtokens" or
        "maxcompletiontokens" or "maxoutputtokens" or "maxnewtokens" or "n" or "bestof";

    private int ApplyOutputBound(ChatCompletionRequest request, BatchRewriteTarget target, int line)
    {
        int cap = Math.Min(billing.Value.MaximumOutputTokensCap, target.ModelMaxOutputTokens ?? int.MaxValue);
        int tokens = request.MaxCompletionTokens ?? request.MaxTokens ??
            Math.Min(cap, target.ModelMaxOutputTokens ?? billing.Value.DefaultMaximumOutputTokens);
        int choices = request.N ?? 1;
        if (tokens <= 0 || tokens > cap || choices > int.MaxValue / tokens)
            throw new BatchInputException(line, "Output-token limit exceeds the selected route or Gateway limit.");
        if (target.ProviderType == ProviderType.Groq && choices != 1)
            throw new BatchInputException(line, "Groq supports one choice per request.");

        // Send the same hard limit used by reservation, including when the caller omitted it.
        request.MaxTokens = target.ProviderType == ProviderType.DeepInfra ? tokens : null;
        request.MaxCompletionTokens = target.ProviderType == ProviderType.DeepInfra ? null : tokens;
        return tokens * choices;
    }

    private static void WriteRow(IBufferWriter<byte> output, string id, ChatCompletionRequest request, string model, int line)
    {
        try
        {
            using var writer = new Utf8JsonWriter(output);
            writer.WriteStartObject();
            writer.WriteString("custom_id", id);
            writer.WriteString("method", "POST");
            writer.WriteString("url", BatchProviderCapabilities.ChatEndpoint);
            writer.WritePropertyName("body");
            OpenAICompatibleClient.WriteBatchChatRequest(writer, request, model);
            writer.WriteEndObject();
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            throw new BatchInputException(line, "The chat request cannot be mapped for the selected provider.");
        }
    }
}
