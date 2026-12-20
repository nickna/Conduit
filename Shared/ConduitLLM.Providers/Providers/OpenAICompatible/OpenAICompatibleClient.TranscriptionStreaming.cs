using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Models.Audio;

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
        await foreach (var lines in ReadMediaFramesAsync(reader, cancellationToken))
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

    private static (AudioTranscriptionStreamEvent Event, bool IsDone, bool IsEndMarker) ReadTranscriptionFrame(
        List<string> lines, HttpResponseMessage response)
    {
        var (eventName, data) = ReadMediaFields(lines);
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
            usage = ReadMediaUsage(root, response, isDone, out var hasPrivateCost);
            if (root.TryGetProperty("usage", out var details) && details.ValueKind == JsonValueKind.Object &&
                details.TryGetProperty("seconds", out var seconds) && seconds.ValueKind == JsonValueKind.Number && seconds.TryGetDouble(out var duration))
                usage!.AudioDurationSeconds ??= duration;
            if (isDone && root.TryGetProperty("duration", out var durationField) && durationField.ValueKind == JsonValueKind.Number && durationField.TryGetDouble(out var reportedDuration))
                (usage ??= new Usage()).AudioDurationSeconds ??= reportedDuration;
            if (hasPrivateCost)
                RemoveMediaCost(lines, data);
        }
        var result = new AudioTranscriptionStreamEvent(string.Join('\n', lines) + "\n\n", usage, isError ? data : null);
        return (result, isDone, isEndMarker);
    }
}
