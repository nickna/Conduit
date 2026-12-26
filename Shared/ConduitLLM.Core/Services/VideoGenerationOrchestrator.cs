using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Configuration;
using IVirtualKeyRuntimeService = ConduitLLM.Core.Interfaces.IVirtualKeyRuntimeService;
using IModelProviderMappingReader = ConduitLLM.Configuration.Interfaces.IModelProviderMappingReader;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Metrics;
using ConduitLLM.Core.Serialization;
using ConduitLLM.Core.Models;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Core.Services.Abstractions;
using ConduitLLM.Core.Services.Strategies;
using ConduitLLM.Core.Validation;
using ConduitLLM.Core.Utilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ConduitLLM.Core.Services
{
    /// <summary>
    /// V2 implementation of video generation orchestrator using the generic base class.
    /// </summary>
    public class VideoGenerationOrchestrator : MediaGenerationOrchestrator<
        VideoGenerationRequest,
        VideoGenerationResponse,
        VideoGenerationRequested>,
        IEventHandler<VideoGenerationCancelled>
    {
        private readonly VideoGenerationRetryConfiguration _retryConfiguration;
        private readonly IMediaProcessingStrategy<VideoData> _base64Processor;
        private readonly IMediaProcessingStrategy<VideoData> _urlProcessor;

        // Implement abstract property accessors
        protected override string GetRequestId(VideoGenerationRequested request) => request.RequestId;
        protected override string GetModel(VideoGenerationRequested request) => request.ResolveRequest().Model;
        protected override string GetPrompt(VideoGenerationRequested request) => request.ResolveRequest().Prompt;
        protected override string GetVirtualKeyId(VideoGenerationRequested request) => request.VirtualKeyId;
        protected override string? GetWebhookUrl(VideoGenerationRequested request) => request.WebhookUrl;
        protected override Dictionary<string, string>? GetWebhookHeaders(VideoGenerationRequested request) =>
            request.WebhookHeaders == null ? null : new(request.WebhookHeaders);
        protected override string? GetCorrelationId(VideoGenerationRequested request) => request.CorrelationId;
        protected override bool GetIsAsync(VideoGenerationRequested request) => request.IsAsync;

        public VideoGenerationOrchestrator(
            ILLMClientFactory clientFactory,
            IAsyncTaskService taskService,
            IMediaStorageService storageService,
            IEventBus eventBus,
            IModelProviderMappingReader modelMappingService,
            IVirtualKeyRuntimeService virtualKeyService,
            ICostCalculationService costService,
            ICancellableTaskRegistry taskRegistry,
            IWebhookNotificationService webhookService,
            IOptions<VideoGenerationRetryConfiguration> retryConfiguration,
            IHttpClientFactory httpClientFactory,
            MinimalParameterValidator parameterValidator,
            MediaGenerationMetrics metrics,
            IProviderErrorTrackingService errorTrackingService,
            ILogger<VideoGenerationOrchestrator> logger,
            ConduitLLM.Configuration.Interfaces.IBatchSpendUpdateService? batchSpendService = null,
            IProviderErrorTranslator? providerErrorTranslator = null,
            IMediaTaskTerminalWriter? terminalWriter = null,
            IMediaTaskReconciliationStore? reconciliationStore = null)
            : base(clientFactory, taskService, storageService, eventBus,
                   modelMappingService, virtualKeyService, costService, taskRegistry,
                   webhookService, httpClientFactory, parameterValidator, metrics,
                   errorTrackingService, logger, batchSpendService, providerErrorTranslator, terminalWriter, reconciliationStore)
        {
            _retryConfiguration = retryConfiguration?.Value ?? new VideoGenerationRetryConfiguration();

            // Initialize processing strategies
            _base64Processor = new Base64MediaProcessor(storageService, eventBus,
                logger as ILogger<Base64MediaProcessor> ?? new NullLogger<Base64MediaProcessor>());
            _urlProcessor = new UrlMediaProcessor(httpClientFactory, storageService, eventBus,
                logger as ILogger<UrlMediaProcessor> ?? new NullLogger<UrlMediaProcessor>());
        }


        protected override bool ShouldProcessRequest(VideoGenerationRequested request)
        {
            // Only process async video requests
            return request.IsAsync;
        }

        protected override async Task<VideoGenerationResponse> ExecuteGenerationAsync(
            VideoGenerationRequest request,
            GenerationModelInfo modelInfo,
            VirtualKey virtualKey,
            CancellationToken cancellationToken)
        {
            // Get the client via the already-resolved provider instead of re-resolving the alias
            var client = await _clientFactory.GetClientByProviderIdAsync(modelInfo.ProviderId, modelInfo.ModelId, cancellationToken);
            if (client == null)
            {
                throw new NotSupportedException($"No provider available for model {modelInfo.ModelAlias}");
            }

            var videoClient = client.FindInChain<IVideoGenerationClient>()
                ?? throw new NotSupportedException(
                    $"Provider for model {modelInfo.ModelAlias} does not support video generation");

            request.DeferVideoDelivery = modelInfo.ProviderType == ConduitLLM.Configuration.ProviderType.MiniMax;
            VideoProgressScope.ConfigureClient(client);
            return await videoClient.CreateVideoAsync(request, null, cancellationToken);
        }

        private protected override IDisposable BeginGenerationScope(
            VideoGenerationRequested request,
            CancellationToken cancellationToken)
        {
            return new VideoProgressScope(async (taskId, status, progressPercentage) =>
            {
                _logger.LogInformation("Video generation progress for {TaskId}: {Status} at {Progress}%",
                    taskId, status, progressPercentage);

                await _taskService.UpdateTaskStatusAsync(
                    request.RequestId,
                    TaskState.Processing,
                    progress: progressPercentage,
                    cancellationToken: cancellationToken);

                await _eventBus.PublishAsync(new VideoGenerationProgress
                {
                    RequestId = request.RequestId,
                    ProgressPercentage = progressPercentage,
                    Status = status,
                    Message = $"Video generation {status.ToLowerInvariant()}",
                    CorrelationId = request.CorrelationId
                }, cancellationToken);
            });
        }

        protected override async Task<ProcessedMedia> ProcessMediaAsync(
            VideoGenerationResponse response,
            VideoGenerationRequested request,
            GenerationModelInfo modelInfo,
            VirtualKey virtualKey,
            CancellationToken cancellationToken)
        {
            var processedMedia = new ProcessedMedia();

            if (response.Data == null || !response.Data.Any())
            {
                return processedMedia;
            }

            // Process each video (usually just one)
            var tasks = response.Data.Select(async (videoData, index) =>
            {
                var context = new MediaProcessingContext
                {
                    MediaType = MediaType.Video,
                    Index = index,
                    ModelInfo = modelInfo,
                    Prompt = request.ResolveRequest().Prompt,
                    VirtualKeyId = virtualKey.Id,
                    RequestId = request.RequestId,
                    CorrelationId = request.CorrelationId
                };

                var miniMax = modelInfo.ProviderType == ConduitLLM.Configuration.ProviderType.MiniMax;
                try
                {
                    if (videoData.ResolveDownloadUrlAsync is { } resolve)
                    {
                        videoData.ResolveDownloadUrlAsync = null;
                        cancellationToken.ThrowIfCancellationRequested();
                        videoData.Url = await resolve(cancellationToken);
                    }
                    if (!string.IsNullOrEmpty(videoData.B64Json))
                        return await _base64Processor.ProcessAsync(videoData, context, cancellationToken);
                    if (!string.IsNullOrEmpty(videoData.Url))
                        return await _urlProcessor.ProcessAsync(videoData, context, cancellationToken);

                    if (miniMax)
                        throw new MediaDeliveryException(new InvalidOperationException("Missing generated video."));
                    _logger.LogWarning("Video data has neither B64Json nor Url");
                    return null;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (miniMax && ex is not MediaDeliveryException)
                {
                    // Keep private retrieval details out of terminal events and logs.
                    throw new MediaDeliveryException(new InvalidOperationException("Could not retrieve the generated video."));
                }
                catch (Exception ex) when (ex is not MediaDeliveryException)
                {
                    _logger.LogError(ex, "Failed to process video");
                    return null;
                }
            });

            var results = await Task.WhenAll(tasks);
            processedMedia.Items = results.Where(r => r != null).ToList()!;

            // Preserve provider-reported output metadata after media processing. The storage
            // strategies add operational metadata but do not carry VideoData.Metadata forward;
            // billing and completion events need the delivered values rather than request defaults.
            foreach (var item in processedMedia.Items)
            {
                var providerMetadata = response.Data.ElementAtOrDefault(item.Index)?.Metadata;
                if (providerMetadata == null)
                {
                    continue;
                }

                if (providerMetadata.Duration > 0)
                {
                    item.Metadata["duration"] = providerMetadata.Duration;
                }

                if (providerMetadata.Width > 0 && providerMetadata.Height > 0)
                {
                    item.Metadata["resolution"] = $"{providerMetadata.Width}x{providerMetadata.Height}";
                }

                if (providerMetadata.FileSizeBytes > 0)
                {
                    item.Metadata["fileSize"] = providerMetadata.FileSizeBytes;
                }
            }

            // Set primary URL to first video
            if (processedMedia.Items.Any())
            {
                processedMedia.Url = processedMedia.Items.First().Url;
            }

            return processedMedia;
        }

        protected override void ValidateParameters(VideoGenerationRequest request)
        {
            _parameterValidator.ValidateVideoParameters(request);
        }

        protected override async Task<VideoGenerationRequest> BuildGenerationRequestAsync(
            VideoGenerationRequested request,
            GenerationModelInfo modelInfo)
        {
            var generation = await ResolveGenerationRequestAsync(request, modelInfo);
            // A queued alias can be remapped. Check again before reserving or marking provider invocation.
            if (modelInfo.ProviderType == ConduitLLM.Configuration.ProviderType.MiniMax)
            {
                var (resolution, duration) = MiniMaxVideoParameters.Resolve(modelInfo.ModelId, generation);
                // Use the same default tier for the hold, provider submission, and final pricing.
                generation.Duration ??= duration;
                if (string.IsNullOrEmpty(generation.Size))
                {
                    generation.Size = resolution.ToLowerInvariant();
                }
            }
            return generation;
        }

        // Older events rebuild the request on each ResolveRequest call, losing provider defaults
        // or the recovered task metadata. Keep the validated request on the local event copy.
        private protected override VideoGenerationRequested BindGenerationRequest(
            VideoGenerationRequested request, VideoGenerationRequest generation) =>
            ReferenceEquals(request.Request, generation) ? request : request with { Request = generation };

        private async Task<VideoGenerationRequest> ResolveGenerationRequestAsync(
            VideoGenerationRequested request,
            GenerationModelInfo modelInfo)
        {
            var eventRequest = request.ResolveRequest();
            if (!string.IsNullOrWhiteSpace(eventRequest.Prompt))
            {
                eventRequest.Model = modelInfo.ModelId;
                return eventRequest;
            }

            // Extract request from task metadata if available
            var taskStatus = await _taskService.GetTaskStatusAsync(request.RequestId);
            if (taskStatus?.Metadata is TaskMetadata taskMetadata && taskMetadata.ExtensionData != null)
            {
                // Try to extract the full request from metadata
                if (taskMetadata.ExtensionData.TryGetValue("Request", out var requestObj))
                {
                    if (requestObj is VideoGenerationRequest req)
                    {
                        req.Model = modelInfo.ModelId;
                        return req;
                    }
                    else if (requestObj is System.Text.Json.JsonElement jsonReq)
                    {
                        var videoRequest = System.Text.Json.JsonSerializer.Deserialize(
                            jsonReq.GetRawText(),
                            AsyncTaskJsonContext.Default.VideoGenerationRequest);
                        if (videoRequest != null)
                        {
                            videoRequest.Model = modelInfo.ModelId;
                            return videoRequest;
                        }
                    }
                }
            }

            // Fallback to constructing from event parameters
            return new VideoGenerationRequest
            {
                Model = modelInfo.ModelId,
                Prompt = eventRequest.Prompt,
                Duration = eventRequest.Duration,
                Size = eventRequest.Size,
                Fps = eventRequest.Fps,
                N = 1
            };
        }

        protected override void ValidateModelSupport(GenerationModelInfo modelInfo, VideoGenerationRequested request)
        {
            // Check if model supports video generation
            // This would be checked via model capabilities in the database
            // For now, we'll pass through
        }

        protected override Usage CreateUsageObject(VideoGenerationRequested request, VideoGenerationResponse response)
        {
            var generationRequest = request.ResolveRequest();
            var providerMetadata = response.Data?.FirstOrDefault()?.Metadata;
            var resolution = providerMetadata is { Width: > 0, Height: > 0 }
                ? $"{providerMetadata.Width}x{providerMetadata.Height}"
                : generationRequest.Size ?? "1280x720";
            var duration = providerMetadata?.Duration > 0
                ? providerMetadata.Duration
                : response.Usage?.TotalDurationSeconds > 0
                    ? response.Usage.TotalDurationSeconds
                    : generationRequest.Duration ?? 5;

            var usage = PricingRuleInputs.ForVideo(generationRequest, duration, resolution);
            usage.PromptTokens = usage.CompletionTokens = usage.TotalTokens = 0;
            return usage;
        }

        protected override Usage CreateEstimatedUsageObject(VideoGenerationRequested request)
        {
            return CreateUsageObject(request, new VideoGenerationResponse());
        }

        protected override async Task PublishStartedEventAsync(VideoGenerationRequested request)
        {
            await _eventBus.PublishAsync(new VideoGenerationStarted
            {
                RequestId = request.RequestId,
                Provider = "pending",
                StartedAt = DateTime.UtcNow,
                EstimatedSeconds = 60,
                CorrelationId = request.CorrelationId
            });
        }

        protected override async Task PublishCompletedEventAsync(
            VideoGenerationRequested request,
            ProcessedMedia media,
            decimal cost,
            GenerationModelInfo modelInfo,
            TimeSpan duration)
        {
            // Fall back to request values only when the provider did not report delivered metadata.
            var generationRequest = request.ResolveRequest();
            double videoDuration = generationRequest.Duration ?? 5;
            var resolution = generationRequest.Size ?? "1280x720";

            // Extract file size from processed media metadata if available
            long fileSize = 0;
            string? previewUrl = null;
            if (media.Items?.Any() == true)
            {
                var firstItem = media.Items.First();
                if (firstItem.Metadata.TryGetValue("duration", out var durationObj) &&
                    durationObj is double actualDuration && actualDuration > 0)
                {
                    videoDuration = actualDuration;
                }
                if (firstItem.Metadata.TryGetValue("resolution", out var resolutionObj) &&
                    resolutionObj is string actualResolution && !string.IsNullOrWhiteSpace(actualResolution))
                {
                    resolution = actualResolution;
                }
                if (firstItem.Metadata.TryGetValue("fileSize", out var fileSizeObj) && fileSizeObj is long fs)
                {
                    fileSize = fs;
                }
                if (firstItem.Metadata.TryGetValue("thumbnailUrl", out var thumbObj) && thumbObj is string thumb)
                {
                    previewUrl = thumb;
                }
            }

            await _eventBus.PublishAsync(new VideoGenerationCompleted
            {
                RequestId = request.RequestId,
                VideoUrl = media.Url ?? string.Empty,
                PreviewUrl = previewUrl,
                Duration = videoDuration,
                Resolution = resolution,
                FileSize = fileSize,
                GenerationDuration = duration,
                Cost = cost,
                Provider = modelInfo.ProviderName,
                Model = generationRequest.Model,
                CompletedAt = DateTime.UtcNow,
                CorrelationId = request.CorrelationId
            });
        }

        protected override async Task PublishFailedEventAsync(
            VideoGenerationRequested request,
            CustomerFacingProviderError customerError,
            bool isRetryable,
            int retryCount,
            int maxRetries)
        {
            DateTime? nextRetryAt = null;
            if (isRetryable && _retryConfiguration.EnableRetries && retryCount < maxRetries)
            {
                var delaySeconds = _retryConfiguration.CalculateRetryDelay(retryCount);
                nextRetryAt = DateTime.UtcNow.AddSeconds(delaySeconds);
            }

            await _eventBus.PublishAsync(new VideoGenerationFailed
            {
                RequestId = request.RequestId,
                Error = customerError.Message,
                ErrorCode = customerError.ErrorCode,
                IsRetryable = isRetryable,
                RetryCount = retryCount,
                MaxRetries = maxRetries,
                NextRetryAt = nextRetryAt,
                FailedAt = DateTime.UtcNow,
                CorrelationId = request.CorrelationId
            });
        }

        protected override async Task PublishProgressEventAsync(
            VideoGenerationRequested request,
            int current,
            int total,
            string status)
        {
            await _eventBus.PublishAsync(new VideoGenerationProgress
            {
                RequestId = request.RequestId,
                ProgressPercentage = total > 0 ? (current * 100 / total) : 0,
                Status = status,
                Message = $"Video generation {status}",
                CorrelationId = request.CorrelationId
            });
        }

        protected override object CreateWebhookPayload(
            VideoGenerationRequested request,
            ProcessedMedia media,
            TimeSpan duration,
            string status,
            string? error = null)
        {
            var generationRequest = request.ResolveRequest();
            return new VideoCompletionWebhookPayload
            {
                TaskId = request.RequestId,
                Status = status,
                VideoUrl = media.Url,
                GenerationDurationSeconds = duration.TotalSeconds,
                Model = generationRequest.Model,
                Prompt = generationRequest.Prompt,
                Error = error
            };
        }

        protected override string GetMediaType() => "Video";

        protected override void LogGenerationDetails(
            VideoGenerationRequested request,
            GenerationModelInfo modelInfo,
            VideoGenerationRequest generationRequest)
        {
            var eventRequest = request.ResolveRequest();
            _logger.LogInformation(
                "Video generation request prepared: TaskId={TaskId}, Model={Model}, Provider={Provider}, " +
                "Duration={Duration}, Resolution={Resolution}, FPS={FPS}, PromptLength={PromptLength}",
                request.RequestId,
                eventRequest.Model,
                modelInfo.ProviderName,
                generationRequest.Duration,
                generationRequest.Size,
                generationRequest.Fps,
                eventRequest.Prompt.Length);
        }

        protected override bool IsRetryableError(
            Exception ex,
            CancellationToken callerToken)
        {
            // Use retry configuration settings
            if (!_retryConfiguration.EnableRetries)
            {
                return false;
            }

            return base.IsRetryableError(ex, callerToken);
        }

        /// <summary>
        /// Handles video generation cancellation events.
        /// </summary>
        public async Task HandleAsync(VideoGenerationCancelled cancellationEvent, IEventContext context)
        {
            if (!await SignalCancellationAsync(cancellationEvent.RequestId, context.CancellationToken))
                return;

            await _eventBus.PublishAsync(new VideoGenerationProgress
            {
                RequestId = cancellationEvent.RequestId,
                Status = "cancelled",
                Message = "Task cancelled by user request",
                CorrelationId = cancellationEvent.CorrelationId ?? Guid.NewGuid().ToString()
            });
        }
    }
}
