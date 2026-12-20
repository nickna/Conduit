using System.Diagnostics;
using System.Net;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Services;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Gateway.UsageTracking;
using Microsoft.AspNetCore.Http.Features;
using GatewayOpsMetrics = ConduitLLM.Gateway.Services.GatewayOperationsMetricsService;

namespace ConduitLLM.Gateway.Endpoints;

public partial class ImagesEndpoints
{
    private static IResult? ValidateStreamOptions(ImageGenerationRequest request, bool queued = false)
    {
        if (queued && request.Stream == true)
            return OpenAIError(400, "Queued image jobs cannot stream. Use POST /v1/images/generations with stream=true.",
                "unsupported_parameter", param: "stream");
        return request.GetStreamingError() is { } invalid
            ? OpenAIError(400, invalid.Message, "invalid_parameter", param: invalid.Parameter)
            : null;
    }

    private async Task<IResult> StreamImageAsync(ImageGenerationRequest request, string alias,
        ModelProviderMapping mapping, bool supportsStreaming, Stopwatch elapsed, CancellationToken cancellationToken)
    {
        var client = supportsStreaming
            ? await _generation.GetStreamingClientAsync(alias, cancellationToken)
            : null;
        if (client is null)
            return OpenAIError(400, $"Image streaming is unavailable for model '{alias}' on its configured provider. " +
                "Use stream=false and omit partial_images, or choose a streaming image model.",
                "unsupported_parameter", param: "stream");

        var accounting = StartAccounting(request, CurrentVirtualKeyId, alias);
        request.Model = mapping.ProviderModelId;
        HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        var writer = Response.CreateEnhancedSSEWriter(_jsonOptions, enhancedEvents: false);
        var outcome = StreamTransportOutcome.ProviderFailed;
        Usage? reported = null;
        long received = 0;
        DateTimeOffset? firstEventAt = null;
        try
        {
            await foreach (var item in client.StreamImageGenerationAsync(request, cancellationToken: cancellationToken))
            {
                received++;
                firstEventAt ??= DateTimeOffset.UtcNow;
                if (item.Usage is { } update)
                    reported = reported?.WithStreamingUpdate(update) ?? update;

                // Previews do not count as generated images. Retain usage before storage or client I/O can fail.
                if (item.Usage != null || item.CompletedImage != null)
                {
                    var usage = PricingRuleInputs.ForImage(request, item.CompletedImage == null ? 0 : 1, reported);
                    accounting.RecordProviderUsage(usage, alias,
                        reported == null ? UsageEvidenceSource.Estimated : UsageEvidenceSource.Provider);
                }
                if (item.ErrorData is { } error)
                    throw new LLMCommunicationException("Image generation failed upstream.", null, error);

                if (item.CompletedImage is { } image)
                    await _generation.StoreGeneratedImagesAsync([new ImageData { B64Json = image }],
                        request, mapping, CurrentVirtualKeyId, HttpContext.TraceIdentifier, cancellationToken);

                await writer.WriteFrameAsync(item.Frame, cancellationToken);
                if (item.CompletedImage != null)
                {
                    outcome = StreamTransportOutcome.Completed;
                    GatewayOpsMetrics.RecordMediaOperation("generate", "image", "success", elapsed.Elapsed.TotalSeconds, request.Model);
                    return Results.Empty;
                }
            }
            throw new LLMCommunicationException("The image stream ended before a completed image arrived.");
        }
        catch (Exception ex) when (cancellationToken.IsCancellationRequested && ex is OperationCanceledException or IOException)
        {
            outcome = StreamTransportOutcome.ClientDisconnected;
        }
        catch (LLMCommunicationException ex) when (!Response.HasStarted &&
            ex.StatusCode is >= HttpStatusCode.OK and < HttpStatusCode.MultipleChoices)
        {
            // A successful upstream HTTP response may already represent billable work.
            // Do not invite the SDK to submit the same generation again.
            Response.Headers["x-should-retry"] = "false";
            GatewayOpsMetrics.RecordMediaOperation("generate", "image", "error", elapsed.Elapsed.TotalSeconds, request.Model);
            return OpenAIError(502, "The image provider accepted the request but did not return an image stream. " +
                "Check the model's streaming support before retrying.", "provider_response_error", "server_error", "stream");
        }
        catch (Exception ex) when (Response.HasStarted)
        {
            // Once a preview has been flushed, HTTP error middleware can no longer replace the response.
            _logger.LogWarning(ex, "Image generation stream ended before completion");
            GatewayOpsMetrics.RecordMediaOperation("generate", "image", "error", elapsed.Elapsed.TotalSeconds, request.Model);
            var error = _providerErrorTranslator.Translate(ex, mapping.Provider?.ProviderType.ToString());
            await writer.WriteErrorEventAsync(error.Message, error.Detail, cancellationToken);
        }
        finally
        {
            accounting.RecordTransport(new StreamTransportEvidence(outcome, received,
                writer.EventsWritten, writer.BytesWritten, firstEventAt, writer.FirstClientFlushAt, false));
        }
        return Results.Empty;
    }
}
