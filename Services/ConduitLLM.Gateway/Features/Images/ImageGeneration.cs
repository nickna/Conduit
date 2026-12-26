using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ImageGenerationRequested = ConduitLLM.Core.Events.ImageGenerationRequested;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Serialization;
using ConduitLLM.Core.Services;
using ConduitLLM.Core.Services.Strategies;
using ConduitLLM.Gateway.UsageTracking;

namespace ConduitLLM.Gateway.Endpoints;

/// <summary>Executes image generation here or submits a durable command for a worker.</summary>
internal sealed class ImageGeneration(
    ILLMClientFactory clients,
    IMediaStorageService storage,
    IMediaLifecycleService lifecycle,
    Base64MediaProcessor base64Processor,
    UrlMediaProcessor urlProcessor,
    IMediaTaskSubmission submission,
    ILogger<ImagesEndpoints> logger)
{
    public async Task<IStreamingImageGenerationClient?> GetStreamingClientAsync(
        string alias, CancellationToken cancellationToken)
    {
        var client = await clients.GetClientAsync(alias, cancellationToken);
        return client.FindInChain<IStreamingImageGenerationClient>();
    }

    public async Task<ImageGenerationResponse> GenerateAsync(
        ImageGenerationRequest request, string alias, ModelProviderMapping mapping,
        int? virtualKeyId, string requestId, IRequestAccountingContext accounting,
        CancellationToken cancellationToken)
    {
        var client = await clients.GetClientAsync(alias);
        request.Model = mapping.ProviderModelId;
        // The Gateway can convert stored bytes to base64 after recording the completed generation.
        request.DeferImageDelivery = mapping.Provider?.ProviderType == ProviderType.MiniMax;
        var response = await client.CreateImageAsync(request, cancellationToken: cancellationToken);

        // Record the provider's work before any subsequent storage failure or cancellation.
        var usage = PricingRuleInputs.ForImage(request, response.Data.Count, response.Usage);
        // Preserve the existing usage fields on the wire without exposing derived rule inputs.
        if (response.Usage is { } reported)
        {
            reported.ImageCount = usage.ImageCount;
            reported.ImageQuality = usage.ImageQuality;
            reported.ImageResolution = usage.ImageResolution;
        }
        accounting.RecordProviderUsage(usage, alias,
            response.Usage is null ? UsageEvidenceSource.Estimated : UsageEvidenceSource.Provider);

        if (request.DeferImageDelivery)
        {
            cancellationToken.ThrowIfCancellationRequested();
            response.ThrowIfUndeliverable();
        }
        await StoreGeneratedImagesAsync(response.Data, request, mapping, virtualKeyId, requestId, cancellationToken);
        return response;
    }

    public Task<string> SubmitAsync(
        ImageGenerationRequest request, int virtualKeyId, string keyHash,
        string userId, SubscriptionTierPolicy? policy, CancellationToken cancellationToken)
    {
        var command = new ImageGenerationRequested
        {
            VirtualKeyId = virtualKeyId,
            VirtualKeyHash = keyHash,
            Request = request,
            UserId = userId,
            Priority = 0,
            RequestedAt = DateTime.UtcNow,
            CorrelationId = Guid.NewGuid().ToString()
        };

        // The worker revalidates ownership. Never persist the bearer credential.
        var metadata = new TaskMetadata(virtualKeyId)
        {
            Model = request.Model,
            Prompt = request.Prompt,
            CorrelationId = command.CorrelationId,
            Payload = System.Text.Json.JsonSerializer.Serialize(
                command, CoreMessagingJsonContext.Default.ImageGenerationRequested)
        };
        metadata.PinSubscription(policy);
        return submission.SubmitAsync(command, metadata, cancellationToken);
    }

    public async Task StoreGeneratedImagesAsync(
        IReadOnlyList<ImageData> images,
        ImageGenerationRequest request,
        ModelProviderMapping mapping,
        int? virtualKeyId,
        string requestId,
        CancellationToken cancellationToken)
    {
        var modelInfo = new GenerationModelInfo
        {
            ModelId = request.Model ?? "unknown",
            ModelAlias = mapping.ModelAlias ?? request.Model ?? "unknown",
            ProviderId = mapping.ProviderId,
            Provider = mapping.Provider,
            ModelCostId = mapping.ModelProviderTypeAssociation?.ModelCostId
        };

        for (var index = 0; index < images.Count; index++)
        {
            var imageData = images[index];
            if (string.IsNullOrEmpty(imageData.B64Json) && string.IsNullOrEmpty(imageData.Url))
            {
                logger.LogWarning("Image data has neither URL nor base64 content at index {Index}", index);
                continue;
            }

            var context = new MediaProcessingContext
            {
                MediaType = MediaType.Image,
                Index = index,
                ModelInfo = modelInfo,
                Prompt = request.Prompt,
                VirtualKeyId = virtualKeyId ?? 0,
                CreatedBy = request.User,
                RequestId = requestId,
                CorrelationId = requestId
            };

            ProcessedMediaItem processed;
            try
            {
                processed = !string.IsNullOrEmpty(imageData.B64Json)
                    ? await base64Processor.ProcessAsync(imageData, context, cancellationToken)
                    : await urlProcessor.ProcessAsync(imageData, context, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (exception is not MediaDeliveryException)
            {
                // A MiniMax response may still contain the signed provider URL. Do not return it on failure.
                if (request.DeferImageDelivery)
                    throw new MediaDeliveryException(new InvalidOperationException("Image storage failed."));
                logger.LogWarning(exception, "Failed to store generated image at index {Index}", index);
                continue;
            }

            imageData.Url = processed.Url;
            if (!string.IsNullOrEmpty(processed.StorageKey))
            {
                await TrackStoredImageAsync(processed, request, mapping, virtualKeyId);
            }

            // A streamed completion already carries the provider's base64 payload.
            if (request.Stream == true)
                continue;

            if (request.ResponseFormat == "b64_json" && !string.IsNullOrEmpty(processed.StorageKey))
            {
                using var storedStream = await storage.GetStreamAsync(processed.StorageKey);
                if (storedStream is null && request.DeferImageDelivery)
                    throw new MediaDeliveryException(new IOException("Stored image is unavailable."));
                if (storedStream is not null)
                {
                    using var buffer = new MemoryStream();
                    await storedStream.CopyToAsync(buffer, cancellationToken);
                    imageData.B64Json = Convert.ToBase64String(buffer.ToArray());
                }
                imageData.Url = null;
            }
            else if (request.ResponseFormat == "url")
            {
                imageData.B64Json = null;
            }
        }
    }

    private async Task TrackStoredImageAsync(
        ProcessedMediaItem processed,
        ImageGenerationRequest request,
        ModelProviderMapping mapping,
        int? ownerId)
    {
        if (ownerId is not int virtualKeyId || string.IsNullOrEmpty(processed.StorageKey))
        {
            logger.LogWarning("Could not determine virtual key ID for media tracking");
            return;
        }

        try
        {
            var info = await storage.GetInfoAsync(processed.StorageKey);
            await lifecycle.TrackMediaAsync(
                virtualKeyId,
                processed.StorageKey,
                "image",
                new MediaLifecycleMetadata
                {
                    ContentType = info?.ContentType ?? "image/png",
                    SizeBytes = info?.SizeBytes ?? 0,
                    Provider = mapping.Provider?.ProviderType.ToString() ?? "unknown",
                    Model = request.Model ?? "unknown",
                    Prompt = request.Prompt,
                    StorageUrl = processed.Url,
                    PublicUrl = processed.Url
                });
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "Failed to track media ownership for {StorageKey}, but continuing with response",
                processed.StorageKey);
        }
    }
}
