using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Models;

namespace ConduitLLM.Providers.OpenAICompatible;

public abstract partial class OpenAICompatibleClient
{
    // Only clients whose image endpoint supports the OpenAI SSE protocol opt into this capability.
    protected IAsyncEnumerable<ImageGenerationStreamEvent> StreamOpenAIImagesAsync(
        ImageGenerationRequest request, string? apiKey, CancellationToken cancellationToken)
    {
        ValidateRequest(request, "StreamImageGeneration");
        if (request.Stream != true)
            throw new NotSupportedException("StreamImageGenerationAsync requires stream=true.");
        if (request.GetStreamingError() is { } invalid)
            throw new NotSupportedException(invalid.Message);

        return RunStreamingAsync(ct => ReadImageStreamAsync(request, apiKey, ct),
            "StreamImageGeneration", request.Model ?? ProviderModelId, cancellationToken);
    }

    private async IAsyncEnumerable<ImageGenerationStreamEvent> ReadImageStreamAsync(
        ImageGenerationRequest request, string? apiKey, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var client = CreateHttpClient(apiKey);
        using var message = new HttpRequestMessage(HttpMethod.Post, GetImageGenerationEndpoint())
        {
            Content = JsonContent.Create(MapImageRequest(request), GetRequiredJsonTypeInfo<Dictionary<string, object?>>(DefaultJsonOptions))
        };
        foreach (var header in CreateStandardHeaders(apiKey))
            message.Headers.TryAddWithoutValidation(header.Key, header.Value);
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        using var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync(cancellationToken);
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity &&
                RejectedStreamingParameter(error) is { } parameter)
                throw new InvalidRequestException($"The image provider rejected '{parameter}' for this model.",
                    "unsupported_parameter", parameter);
            throw new LLMCommunicationException($"{ProviderName} returned HTTP {(int)response.StatusCode} for image generation.",
                response.StatusCode, error) { ProviderName = ProviderName };
        }
        if (!string.Equals(response.Content.Headers.ContentType?.MediaType, "text/event-stream", StringComparison.OrdinalIgnoreCase))
            throw new LLMCommunicationException("The image provider returned a non-streaming response.",
                response.StatusCode, responseBody: null);

        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancellationToken), Encoding.UTF8);
        await foreach (var lines in ReadMediaFramesAsync(reader, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            ImageGenerationStreamEvent? frame;
            try
            {
                frame = ReadImageFrame(lines, response);
            }
            catch (JsonException)
            {
                throw new LLMCommunicationException("The image provider returned malformed event JSON.");
            }
            if (frame == null) continue;
            if (frame.CompletedImage != null) RecordUsage(frame.Usage, "StreamImageGeneration");
            yield return frame;
            // A single image has exactly one terminal event. Do not wait for EOF or a [DONE] marker.
            if (frame.CompletedImage != null || frame.ErrorData != null) yield break;
        }
        throw new LLMCommunicationException("The image stream ended before a completed image arrived.");
    }

    private static string? RejectedStreamingParameter(string responseBody)
    {
        try
        {
            using var document = JsonDocument.Parse(responseBody);
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object &&
                error.TryGetProperty("param", out var field) && field.ValueKind == JsonValueKind.String &&
                field.GetString() is "stream" or "partial_images")
                return field.GetString();
        }
        catch (JsonException)
        {
            // Keep the provider status for unstructured errors. Never infer a caller error from free text.
        }
        return null;
    }

    private static ImageGenerationStreamEvent? ReadImageFrame(List<string> lines, HttpResponseMessage response)
    {
        var (eventName, data) = ReadMediaFields(lines);
        if (data.Length == 0 && string.IsNullOrEmpty(eventName)) return null; // Keepalive.
        if (data == "[DONE]")
            throw new LLMCommunicationException("The image stream reached [DONE] before a completed image arrived.");

        using var document = JsonDocument.Parse(data);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new LLMCommunicationException("The image provider returned an invalid event payload.");
        var type = root.TryGetProperty("type", out var field) && field.ValueKind == JsonValueKind.String
            ? field.GetString() : null;
        if (eventName == "error" || type == "error" || (root.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null))
        {
            // An upstream error can still report tokens consumed before generation stopped.
            var errorUsage = ReadMediaUsage(root, response, isDone: false, out _);
            if (errorUsage != null) errorUsage.ImageCount = null;
            return new ImageGenerationStreamEvent(
                "event: error\ndata: {\"error\":{\"type\":\"server_error\",\"message\":\"Image generation failed.\"}}\n\n",
                errorUsage, ErrorData: data);
        }

        if (type is not ("image_generation.partial_image" or "image_generation.completed") ||
            (eventName is not (null or "" or "message") && eventName != type))
            throw new LLMCommunicationException("The image provider returned an unexpected event type.");
        if (!root.TryGetProperty("b64_json", out var fieldData) || fieldData.ValueKind != JsonValueKind.String ||
            fieldData.GetString() is not { Length: > 0 } image || !Base64.IsValid(image, out var bytes) || bytes == 0)
            throw new LLMCommunicationException("The image provider returned invalid base64 image data.");

        var completed = type == "image_generation.completed";
        if (!completed && (!root.TryGetProperty("partial_image_index", out var index) || index.ValueKind != JsonValueKind.Number ||
            !index.TryGetInt32(out var value) || value < 0))
            throw new LLMCommunicationException("The image provider returned an invalid partial image index.");
        var usage = ReadMediaUsage(root, response, completed, out var hasPrivateCost);
        if (hasPrivateCost) RemoveMediaCost(lines, data);
        if (usage != null) usage.ImageCount = completed ? 1 : null;
        return new ImageGenerationStreamEvent(string.Join('\n', lines) + "\n\n", usage, CompletedImage: completed ? image : null);
    }
}
