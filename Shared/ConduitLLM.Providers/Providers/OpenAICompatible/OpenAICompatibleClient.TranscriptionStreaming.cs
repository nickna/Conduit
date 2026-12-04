using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Models.Audio;
using ConduitLLM.Core.Serialization;

namespace ConduitLLM.Providers.OpenAICompatible;

public abstract partial class OpenAICompatibleClient
{
    /// <inheritdoc />
    public IAsyncEnumerable<AudioTranscriptionStreamEvent> StreamTranscriptionAsync(
        AudioTranscriptionRequest request, string? apiKey = null, CancellationToken cancellationToken = default)
    {
        return RunStreamingAsync(ct => ReadTranscriptionStreamAsync(request, apiKey, ct),
            "StreamTranscription", request.Model, cancellationToken);
    }

    private async IAsyncEnumerable<AudioTranscriptionStreamEvent> ReadTranscriptionStreamAsync(
        AudioTranscriptionRequest request, string? apiKey, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var client = CreateHttpClient(apiKey);
        using var message = CreateTranscriptionRequest(request, apiKey, stream: true);
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        using var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new LLMCommunicationException($"{ProviderName} returned HTTP {(int)response.StatusCode} for transcription.",
                response.StatusCode, error) { ProviderName = ProviderName };
        }
        if (!string.Equals(response.Content.Headers.ContentType?.MediaType, "text/event-stream", StringComparison.OrdinalIgnoreCase))
            throw new LLMCommunicationException($"{ProviderName} returned a non-streaming response to a streaming transcription request.");

        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancellationToken), Encoding.UTF8);
        var finished = false;
        await foreach (var lines in ReadTranscriptionFramesAsync(reader, cancellationToken))
        {
            (AudioTranscriptionStreamEvent Event, bool IsDone, bool IsEndMarker) frame;
            try
            {
                frame = ReadTranscriptionFrame(lines, response);
            }
            catch (JsonException)
            {
                throw new LLMCommunicationException("The transcription provider returned malformed event JSON.");
            }
            if (frame.IsEndMarker && !finished)
                throw new LLMCommunicationException("Transcription stream reached [DONE] before a terminal event.");
            finished |= frame.IsDone;
            yield return frame.Event;
            if (frame.IsEndMarker || frame.Event.ErrorData is not null) yield break;
        }
        if (!finished)
            throw new LLMCommunicationException($"{ProviderName} ended the transcription stream before a terminal event.");
    }

    // Bound the individual event, including unterminated lines. The final transcript may be
    // considerably larger than a delta, especially when the request includes word logprobs.
    private const int MaxTranscriptionFrameChars = 16 * 1024 * 1024;

    private static async IAsyncEnumerable<List<string>> ReadTranscriptionFramesAsync(
        StreamReader reader, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var buffer = new char[4096];
        var line = new StringBuilder();
        var lines = new List<string>();
        var frameSize = 0;
        var previousWasCr = false;
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
        {
            for (var i = 0; i < read; i++)
            {
                char ch = buffer[i];
                var isCrLf = previousWasCr && ch == '\n';
                previousWasCr = ch == '\r';
                if (isCrLf) continue;
                if (++frameSize > MaxTranscriptionFrameChars)
                    throw new LLMCommunicationException("The transcription provider exceeded the SSE frame size limit.");
                if (ch != '\n' && ch != '\r')
                {
                    line.Append(ch);
                    continue;
                }
                if (line.Length != 0)
                {
                    lines.Add(line.ToString());
                    line.Clear();
                    continue;
                }
                frameSize = 0;
                if (lines.Count > 0)
                {
                    yield return lines;
                    lines.Clear();
                }
            }
        }
    }

    private static (AudioTranscriptionStreamEvent Event, bool IsDone, bool IsEndMarker) ReadTranscriptionFrame(
        List<string> lines, HttpResponseMessage response)
    {
        string? eventName = null;
        var dataLines = new List<string>();
        foreach (var line in lines)
        {
            // SSE removes at most one space after the field separator.
            var colon = line.IndexOf(':');
            var field = colon < 0 ? line : line[..colon];
            if (field is not ("data" or "event")) continue;
            var value = colon < 0 ? string.Empty : line[(colon + 1)..];
            if (value.StartsWith(' ')) value = value[1..];
            if (field == "data") dataLines.Add(value);
            else eventName = value;
        }
        var data = string.Join('\n', dataLines);
        Usage? usage = null;
        var isError = eventName == "error";
        var isDone = false;
        var isEndMarker = data == "[DONE]";
        if (data.Length > 0 && !isEndMarker)
        {
            using var document = JsonDocument.Parse(data);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new LLMCommunicationException("The transcription provider returned an invalid event payload.");
            var type = root.TryGetProperty("type", out var field) && field.ValueKind == JsonValueKind.String
                ? field.GetString() : eventName;
            isError |= type == "error" || (root.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null);
            isDone = type == "transcript.text.done" || eventName == "transcript.text.done";
            usage = ReadTranscriptionUsage(root, response, isDone, out var hasPrivateCost);
            if (hasPrivateCost)
                RemoveTranscriptionCost(lines, data);
        }
        var result = new AudioTranscriptionStreamEvent(string.Join('\n', lines) + "\n\n", usage, isError ? data : null);
        return (result, isDone, isEndMarker);
    }

    private static Usage? ReadTranscriptionUsage(JsonElement root, HttpResponseMessage response, bool isDone, out bool hasPrivateCost)
    {
        hasPrivateCost = false;
        Usage? usage = null;
        if (root.TryGetProperty("usage", out var details) && details.ValueKind == JsonValueKind.Object)
        {
            usage = details.Deserialize(CoreHttpJsonContext.Default.Usage)!;
            hasPrivateCost = details.TryGetProperty("cost", out _);
            ExtractProviderUsageFromExtensionData(usage);
            if (details.TryGetProperty("seconds", out var seconds) && seconds.ValueKind == JsonValueKind.Number && seconds.TryGetDouble(out var duration))
                usage.AudioDurationSeconds ??= duration;
            if (details.TryGetProperty("input_tokens", out var input) && input.ValueKind == JsonValueKind.Number && input.TryGetInt32(out var inputTokens))
                usage.PromptTokens ??= inputTokens;
            if (details.TryGetProperty("output_tokens", out var output) && output.ValueKind == JsonValueKind.Number && output.TryGetInt32(out var outputTokens))
                usage.CompletionTokens ??= outputTokens;
        }
        if (!isDone) return usage;
        if (root.TryGetProperty("duration", out var field) && field.ValueKind == JsonValueKind.Number && field.TryGetDouble(out var reportedDuration))
            (usage ??= new Usage()).AudioDurationSeconds ??= reportedDuration;
        if (response.Headers.TryGetValues("X-Generation-Id", out var ids))
        {
            usage ??= new Usage();
            (usage.Metadata ??= new Dictionary<string, object>())["generation_id"] = ids.First();
        }
        return usage;
    }

    private static void RemoveTranscriptionCost(List<string> lines, string data)
    {
        // Preserve the event metadata and every provider field except upstream cost.
        var payload = JsonNode.Parse(data)!.AsObject();
        payload["usage"]!.AsObject().Remove("cost");
        static bool IsData(string line) => line == "data" || line.StartsWith("data:", StringComparison.Ordinal);
        var firstData = lines.FindIndex(IsData);
        lines.RemoveAll(IsData);
        lines.Insert(firstData, $"data: {payload.ToJsonString()}");
    }
}
