using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Services;
using ConduitLLM.Core.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace ConduitLLM.Tests.Services.Orchestrators
{
    /// <summary>
    /// Unit tests for VideoGenerationOrchestrator.
    /// </summary>
    // Test client implementing the explicit video-generation capability.
    public class TestVideoClient : ILLMClient, IVideoGenerationClient
    {
        private readonly VideoGenerationResponse _response;
        
        public TestVideoClient(VideoGenerationResponse response)
        {
            _response = response;
        }
        
        public Task<VideoGenerationResponse> CreateVideoAsync(
            VideoGenerationRequest request,
            string? apiKey = null,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_response);
        }
        
        // ILLMClient interface methods (minimal implementation)
        public Task<ChatCompletionResponse> CreateChatCompletionAsync(ChatCompletionRequest request, string? apiKey = null, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<ConduitLLM.Core.Models.ImageGenerationResponse> CreateImageAsync(ConduitLLM.Core.Models.ImageGenerationRequest request, string? apiKey = null, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<EmbeddingResponse> CreateEmbeddingAsync(EmbeddingRequest request, string? apiKey = null, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public IAsyncEnumerable<ChatCompletionChunk> StreamChatCompletionAsync(ChatCompletionRequest request, string? apiKey = null, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<List<string>> ListModelsAsync(string? apiKey = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new List<string>());
        public void Dispose() { }
    }
    
    public class VideoGenerationOrchestratorTests : MediaGenerationOrchestratorTestBase<
        VideoGenerationOrchestrator,
        VideoGenerationRequest,
        VideoGenerationResponse,
        VideoGenerationRequested>
    {
        private readonly Mock<IOptions<VideoGenerationRetryConfiguration>> _retryConfigMock;
        private readonly Mock<IHttpClientFactory> _httpClientFactoryMock;

        protected override string GetRequestId(VideoGenerationRequested request) => request.RequestId;
        protected override string? GetWebhookUrl(VideoGenerationRequested request) => request.WebhookUrl;

        public VideoGenerationOrchestratorTests()
        {
            _retryConfigMock = new Mock<IOptions<VideoGenerationRetryConfiguration>>();
            _retryConfigMock.Setup(x => x.Value)
                .Returns(new VideoGenerationRetryConfiguration
                {
                    EnableRetries = true,
                    MaxRetries = 3,
                    BaseDelaySeconds = 1,
                    MaxDelaySeconds = 30
                });

            _httpClientFactoryMock = new Mock<IHttpClientFactory>();
        }

        protected override VideoGenerationOrchestrator CreateOrchestrator() => CreateOrchestrator(null);

        private VideoGenerationOrchestrator CreateOrchestrator(IBatchSpendUpdateService? batchSpend,
            IMediaTaskTerminalWriter? terminalWriter = null, IMediaTaskReconciliationStore? billing = null)
        {
            return new VideoGenerationOrchestrator(
                ClientFactoryMock.Object,
                TaskServiceMock.Object,
                StorageServiceMock.Object,
                EventBusMock.Object,
                ModelMappingServiceMock.Object,
                VirtualKeyServiceMock.Object,
                CostServiceMock.Object,
                TaskRegistryMock.Object,
                WebhookServiceMock.Object,
                _retryConfigMock.Object,
                HttpClientFactoryMock.Object,
                ParameterValidatorMock.Object,
                Metrics,
                ErrorTrackingServiceMock.Object,
                LoggerMock.Object as ILogger<VideoGenerationOrchestrator> ?? new Mock<ILogger<VideoGenerationOrchestrator>>().Object,
                batchSpend, terminalWriter: terminalWriter, reconciliationStore: billing);
        }

        protected override VideoGenerationRequested CreateTestEventRequest()
        {
            return new VideoGenerationRequested
            {
                RequestId = "test-task-id",
                Request = new VideoGenerationRequest
                {
                    Model = "test-model",
                    Prompt = "Generate a test video",
                    Duration = 5,
                    Size = "1280x720",
                    Fps = 30
                },
                VirtualKeyId = "1",  // Must be a valid integer string for parsing
                IsAsync = true,
                WebhookUrl = "https://example.com/webhook",
                WebhookHeaders = new() { ["Authorization"] = "Bearer callback-test" },
                CorrelationId = "test-correlation-id"
            };
        }

        protected override VideoGenerationResponse CreateTestResponse()
        {
            return new VideoGenerationResponse
            {
                Data = new List<VideoData>
                {
                    new VideoData
                    {
                        Url = "https://example.com/video.mp4",
                        RevisedPrompt = "Generated test video"
                    }
                }
            };
        }

        protected override void SetupSuccessfulGeneration(VideoGenerationResponse response)
        {
            // Use a test client with the explicit video-generation capability.
            var testClient = new TestVideoClient(response);
            
            ClientFactoryMock.Setup(x => x.GetClientByProviderIdAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(testClient);
            
            StorageServiceMock.Setup(x => x.StoreAsync(
                It.IsAny<Stream>(),
                It.IsAny<MediaMetadata>(),
                It.IsAny<IProgress<long>>()))
                .ReturnsAsync(new MediaStorageResult
                {
                    StorageKey = "video-key",
                    Url = "https://storage.example.com/video.mp4",
                    SizeBytes = 1024
                });
        }

        protected override void SetupFailedGeneration(Exception exception)
        {
            // Setup to simulate failure during orchestration
            ClientFactoryMock.Setup(x => x.GetClientByProviderIdAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(exception);
        }

        private sealed class VideoDownload(HttpResponseMessage response) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
                Task.FromResult(response);
        }

        private void SetupMiniMaxMapping(string providerModel)
        {
            ModelMappingServiceMock.Setup(x => x.GetMappingByModelAliasAsync("test-model"))
                .ReturnsAsync(new ModelProviderMapping
                {
                    Id = 1, ModelAlias = "test-model", ProviderModelId = providerModel, ProviderId = 1, IsEnabled = true,
                    Provider = new Provider
                    {
                        Id = 1, ProviderName = "fixture", ProviderType = ProviderType.MiniMax, IsEnabled = true
                    }
                });
        }

        [Theory]
        [InlineData("T2V-01", "720p", false)]
        [InlineData("MiniMax-Hailuo-02", "768p", false)]
        [InlineData("MiniMax-Hailuo-2.3", "768p", false)]
        [InlineData("MiniMax-Hailuo-02", "768p", true)]
        public async Task HandleAsync_MiniMaxDefaults_ReserveAndSettleTheSameVideoTier(
            string providerModel, string resolution, bool legacy)
        {
            var request = CreateTestEventRequest();
            request.Request!.Duration = null;
            request.Request.Size = null;
            if (legacy)
            {
                request = request with
                {
                    Request = null,
                    LegacyPayload = new()
                    {
                        ["model"] = JsonElement.Parse("\"test-model\""),
                        ["prompt"] = JsonElement.Parse("\"Generate a test video\"")
                    }
                };
            }
            SetupMiniMaxMapping(providerModel);
            SetupSuccessfulGeneration(CreateTestResponse());
            using var download = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new ByteArrayContent([1, 2, 3])
            };
            HttpClientFactoryMock.Setup(f => f.CreateClient(ConduitLLM.Core.Utilities.MediaRecoveryDestination.ClientName))
                .Returns(() => new HttpClient(new VideoDownload(download)));
            StorageServiceMock.Setup(s => s.StoreVideoAsync(It.IsAny<Stream>(), It.IsAny<VideoMediaMetadata>(),
                    It.IsAny<Action<long>>()))
                .ReturnsAsync(new MediaStorageResult { StorageKey = "video-key", Url = "https://storage.example.com/video.mp4" });
            var batch = new Mock<IBatchSpendUpdateService>();
            batch.Setup(x => x.TryReserveSpendAsync(1, 0.01m, It.IsAny<string>(), It.IsAny<string>()))
                .ReturnsAsync(true);

            await CreateOrchestrator(batch.Object).HandleAsync(request, CreateEventContext());

            batch.Verify(x => x.TryReserveSpendAsync(1, 0.01m, It.IsAny<string>(), It.IsAny<string>()), Times.Once);
            CostServiceMock.Verify(x => x.CalculateCostAsync(providerModel,
                It.Is<Usage>(usage => usage.VideoDurationSeconds.Equals(6d) && usage.VideoResolution == resolution &&
                    usage.PricingParameters!["duration"].Equals(6d) &&
                    (string)usage.PricingParameters["resolution"] == resolution &&
                    usage.PromptTokens == 0 && usage.CompletionTokens == 0 && usage.TotalTokens == 0),
                It.IsAny<CancellationToken>()), Times.Exactly(2));
            var completed = Assert.Single(EventBusMock.Invocations
                .Select(call => call.Arguments[0]).OfType<VideoGenerationCompleted>());
            Assert.Equal(request.RequestId, completed.RequestId);
            Assert.Equal(6d, completed.Duration);
            Assert.Equal(resolution, completed.Resolution);
        }

        [Theory]
        [InlineData("expired", false)]
        [InlineData("lookup-failed", false)]
        [InlineData("cancelled", false)]
        [InlineData("lookup-failed", true)]
        public async Task HandleAsync_MiniMaxDeliveryFailure_PreservesMeteredTaskForRecovery(
            string failure, bool enterprise)
        {
            var request = CreateTestEventRequest();
            request.Request!.Duration = 6;
            SetupMiniMaxMapping("T2V-01");
            var response = CreateTestResponse();
            using var cancellation = new CancellationTokenSource();
            var settledBeforeLookup = false;
            var billing = new Mock<IMediaTaskReconciliationStore>();
            var lookups = 0;
            var video = new VideoData
            {
                Metadata = new VideoMetadata { Duration = 6, Width = 1280, Height = 720 },
                ResolveDownloadUrlAsync = token =>
                {
                    lookups++;
                    var eventsSoFar = EventBusMock.Invocations.Select(call => call.Arguments[0]).ToList();
                    settledBeforeLookup = (enterprise
                        ? billing.Invocations.Any(i => i.Method.Name == nameof(IMediaTaskReconciliationStore.CommitSubscriptionSpendAsync))
                        : eventsSoFar.OfType<SpendUpdateRequested>().Any()) && eventsSoFar.OfType<MediaRequestCostRequested>().Any();
                    if (failure == "cancelled")
                    {
                        cancellation.Cancel();
                        token.ThrowIfCancellationRequested();
                    }
                    if (failure == "lookup-failed")
                        throw new HttpRequestException("private-token");

                    return Task.FromResult("https://media.provider.example/clip.mp4?signature=private-token");
                }
            };
            response.Data = [video];
            SetupSuccessfulGeneration(response);
            using var expired = new HttpResponseMessage(System.Net.HttpStatusCode.Gone);
            HttpClientFactoryMock.Setup(x => x.CreateClient(ConduitLLM.Core.Utilities.MediaRecoveryDestination.ClientName))
                .Returns(() => new HttpClient(new VideoDownload(expired)));
            var writer = new Mock<IMediaTaskTerminalWriter>();
            writer.Setup(x => x.CommitAsync(It.IsAny<MediaTaskTerminalTransition>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            var batch = new Mock<IBatchSpendUpdateService>();
            if (enterprise)
            {
                SetupPersistedSubscription(request, new("ENTERPRISE", 25, 2000));
                batch.Setup(x => x.TryReserveSpendAsync(1, 0.0075m, request.RequestId, It.IsNotNull<string>()))
                    .ReturnsAsync(true);
            }
            await CreateOrchestrator(enterprise ? batch.Object : null, writer.Object, billing.Object)
                .HandleAsync(request, CreateEventContext(cancellation.Token));

            Assert.True(request.Request.DeferVideoDelivery);
            Assert.True(settledBeforeLookup);
            Assert.Equal(1, lookups);
            Assert.Null(video.ResolveDownloadUrlAsync);
            if (failure != "expired")
                HttpClientFactoryMock.Verify(x => x.CreateClient(It.IsAny<string>()), Times.Never);

            var transition = Assert.IsType<MediaTaskTerminalTransition>(Assert.Single(writer.Invocations).Arguments[0]);
            Assert.Equal(request.RequestId, transition.TaskId);
            Assert.Equal(TaskState.Indeterminate, transition.State);
            Assert.False(string.IsNullOrEmpty(transition.ExpectedWorkerId));
            Assert.Null(transition.ResultJson);
            Assert.Null(transition.Webhook);
            Assert.DoesNotContain("private-token", transition.Error);
            var events = EventBusMock.Invocations.Select(call => call.Arguments[0]).ToList();
            if (enterprise)
            {
                Assert.Empty(events.OfType<SpendUpdateRequested>());
                billing.Verify(r => r.CommitSubscriptionSpendAsync(transition.ExpectedWorkerId!, 0.01m,
                    It.Is<SpendUpdateRequested>(e => e.RequestId == request.RequestId && e.Amount == 0.0075m && e.KeyId == 1),
                    CancellationToken.None), Times.Once);
                batch.Verify(x => x.TryReserveSpendAsync(1, 0.0075m, request.RequestId, It.IsNotNull<string>()), Times.Once);
            }
            else
            {
                var spend = Assert.Single(events.OfType<SpendUpdateRequested>());
                Assert.Equal(request.RequestId, spend.RequestId);
                Assert.Equal(0.01m, spend.Amount);
            }
            Assert.Equal(enterprise ? 0.0075m : 0.01m, Assert.Single(events.OfType<MediaRequestCostRequested>()).Cost);
            Assert.Empty(events.OfType<VideoGenerationCompleted>());
            Assert.Empty(events.OfType<VideoGenerationFailed>());
        }

        [Fact]
        public async Task HandleAsync_UnsupportedMiniMaxTier_FailsBeforeProviderInvocation()
        {
            var request = CreateTestEventRequest(); // Five seconds is invalid for T2V-01.
            SetupMiniMaxMapping("T2V-01");

            await Orchestrator.HandleAsync(request, CreateEventContext());

            TaskServiceMock.Verify(x => x.MarkProviderInvocationStartedAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            TaskServiceMock.Verify(x => x.UpdateTaskStatusAsync(
                request.RequestId, TaskState.Failed, It.IsAny<int?>(), It.IsAny<object?>(),
                It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
            ClientFactoryMock.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task HandleAsync_WhenSyncRequest_ShouldNotProcess()
        {
            // Arrange
            var request = new VideoGenerationRequested
            {
                RequestId = "sync-task-id",
                Request = new VideoGenerationRequest
                {
                    Model = "test-model",
                    Prompt = "Test prompt"
                },
                VirtualKeyId = "1",  // Must be a valid integer string for parsing
                IsAsync = false // Sync request
            };
            var context = CreateEventContext();

            // Act
            await Orchestrator.HandleAsync(request, context);

            // Assert - Should not process sync requests
            TaskServiceMock.Verify(x => x.UpdateTaskStatusAsync(
                It.IsAny<string>(),
                It.IsAny<TaskState>(),
                It.IsAny<int?>(),
                It.IsAny<object?>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()), Times.Never);
        }


        [Fact]
        public async Task HandleAsync_WithRetryConfiguration_ShouldRespectSettings()
        {
            // Arrange
            var request = CreateTestEventRequest();
            var context = CreateEventContext();
            var exception = new TimeoutException("Video generation timed out");

            SetupFailedGeneration(exception);

            // Act - Should handle timeout gracefully
            await Orchestrator.HandleAsync(request, context);

            // Assert - a timeout after invocation has an unknown provider outcome
            TaskServiceMock.Verify(x => x.UpdateTaskStatusAsync(
                request.RequestId,
                TaskState.Indeterminate,
                It.IsAny<int?>(),
                It.IsAny<object?>(),
                It.Is<string?>(message => message != null && message.Contains(exception.Message)),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task PublishStartedEvent_ShouldIncludeEstimatedTime()
        {
            // Arrange
            var request = CreateTestEventRequest();
            var context = CreateEventContext();
            var response = CreateTestResponse();

            SetupSuccessfulGeneration(response);

            // Act
            await Orchestrator.HandleAsync(request, context);

            // Assert
            EventBusMock.Verify(x => x.PublishAsync(
                It.Is<VideoGenerationStarted>(e =>
                    e.RequestId == request.RequestId &&
                    e.EstimatedSeconds == 60 &&
                    e.CorrelationId == request.CorrelationId),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task ProviderProgressUpdatesTheConduitTaskAndPreservesItsCorrelationId()
        {
            var task = CreateTestEventRequest();
            var response = CreateTestResponse();
            SetupSuccessfulGeneration(response);
            var client = new Mock<ILLMClient>();
            Func<string, string, int, Task>? reportProgress = null;
            client.As<IVideoProgressCallbackClient>()
                .Setup(x => x.SetProgressCallback(It.IsAny<Func<string, string, int, Task>>()))
                .Callback<Func<string, string, int, Task>>(callback => reportProgress = callback);
            client.As<IVideoGenerationClient>()
                .Setup(x => x.CreateVideoAsync(It.IsAny<VideoGenerationRequest>(), null, It.IsAny<CancellationToken>()))
                .Returns(async () =>
                {
                    await reportProgress!("provider-job-id", "Processing", 45);
                    return response;
                });
            ClientFactoryMock.Setup(x => x.GetClientByProviderIdAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(client.Object);

            var orchestrator = new VideoOrchestratorExtension(this);
            await orchestrator.HandleAsync(task, CreateEventContext());

            Assert.Equal(1, orchestrator.InvocationKey?.Id);
            TaskServiceMock.Verify(x => x.UpdateTaskStatusAsync(
                task.RequestId, TaskState.Processing, 45, null, null, It.IsAny<CancellationToken>()), Times.Once);
            EventBusMock.Verify(x => x.PublishAsync(
                It.Is<VideoGenerationProgress>(e => e.RequestId == task.RequestId &&
                    e.CorrelationId == task.CorrelationId && e.ProgressPercentage == 45 && e.Status == "Processing"),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        // Existing extensions override this slot and may delegate to the built-in implementation.
        private sealed class VideoOrchestratorExtension(VideoGenerationOrchestratorTests fixture)
            : VideoGenerationOrchestrator(
                fixture.ClientFactoryMock.Object, fixture.TaskServiceMock.Object, fixture.StorageServiceMock.Object,
                fixture.EventBusMock.Object, fixture.ModelMappingServiceMock.Object, fixture.VirtualKeyServiceMock.Object,
                fixture.CostServiceMock.Object, fixture.TaskRegistryMock.Object, fixture.WebhookServiceMock.Object,
                fixture._retryConfigMock.Object, fixture.HttpClientFactoryMock.Object, fixture.ParameterValidatorMock.Object,
                fixture.Metrics, fixture.ErrorTrackingServiceMock.Object, Mock.Of<ILogger<VideoGenerationOrchestrator>>())
        {
            public ConduitLLM.Configuration.Entities.VirtualKey? InvocationKey { get; private set; }

            protected override Task<VideoGenerationResponse> ExecuteGenerationAsync(VideoGenerationRequest request,
                GenerationModelInfo modelInfo, ConduitLLM.Configuration.Entities.VirtualKey virtualKey, CancellationToken cancellationToken)
            {
                InvocationKey = virtualKey;
                return base.ExecuteGenerationAsync(request, modelInfo, virtualKey, cancellationToken);
            }
        }

        [Fact]
        public async Task PublishCompletedEvent_ShouldIncludeVideoUrl()
        {
            // Arrange
            var request = CreateTestEventRequest();
            var context = CreateEventContext();
            var response = CreateTestResponse();

            SetupSuccessfulGeneration(response);

            // Act
            await Orchestrator.HandleAsync(request, context);

            // Assert
            EventBusMock.Verify(x => x.PublishAsync(
                It.Is<VideoGenerationCompleted>(e =>
                    e.RequestId == request.RequestId &&
                    !string.IsNullOrEmpty(e.VideoUrl) &&
                    e.CorrelationId == request.CorrelationId),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task PublishCompletedEvent_ShouldIncludeAllBillingFields()
        {
            // Arrange
            var request = CreateTestEventRequest();
            var context = CreateEventContext();
            var response = CreateTestResponse();

            // Setup specific cost for verification
            CostServiceMock.Setup(x => x.CalculateCostAsync(
                It.IsAny<string>(),
                It.IsAny<Usage>(),
                It.IsAny<CancellationToken>()))
                .ReturnsAsync(0.34m);

            SetupSuccessfulGeneration(response);

            // Act
            await Orchestrator.HandleAsync(request, context);

            // Assert - Verify all billing-critical fields are populated
            EventBusMock.Verify(x => x.PublishAsync(
                It.Is<VideoGenerationCompleted>(e =>
                    e.RequestId == request.RequestId &&
                    e.Cost == 0.34m &&
                    e.Model == request.Request!.Model &&
                    e.Duration == 5 &&
                    e.Resolution == "1280x720" &&
                    e.Provider == "Test Provider" && // From ModelMappingService mock
                    e.GenerationDuration > TimeSpan.Zero),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task ProviderReportedMetadata_ShouldDriveBillingAndCompletionEvent()
        {
            // Arrange - the provider delivers a 6-second 1080p video despite omitted parameters
            var request = new VideoGenerationRequested
            {
                RequestId = "test-task-id",
                Request = new VideoGenerationRequest
                {
                    Model = "test-model",
                    Prompt = "Generate a test video"
                },
                VirtualKeyId = "1",
                IsAsync = true,
                CorrelationId = "test-correlation-id"
            };
            var context = CreateEventContext();
            var response = CreateTestResponse();
            response.Data[0].Metadata = new VideoMetadata
            {
                Duration = 6,
                Width = 1920,
                Height = 1080
            };

            SetupSuccessfulGeneration(response);

            // Act
            await Orchestrator.HandleAsync(request, context);

            CostServiceMock.Verify(x => x.CalculateCostAsync(
                It.IsAny<string>(),
                It.Is<Usage>(usage =>
                    usage.VideoDurationSeconds == 6 &&
                    usage.VideoResolution == "1920x1080" &&
                    (double)usage.PricingParameters!["duration"] == 6 &&
                    (string)usage.PricingParameters["resolution"] == "1080p"),
                It.IsAny<CancellationToken>()), Times.Once);

            EventBusMock.Verify(x => x.PublishAsync(
                It.Is<VideoGenerationCompleted>(e =>
                    e.Duration == 6 &&
                    e.Resolution == "1920x1080"),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task PricingFailure_AfterMediaDelivery_CompletesTaskForReconciliation()
        {
            var request = CreateTestEventRequest();
            var context = CreateEventContext();
            var response = CreateTestResponse();

            CostServiceMock.Setup(x => x.CalculateCostAsync(
                    It.IsAny<string>(), It.IsAny<Usage>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("Malformed pricing configuration"));
            CostServiceMock.Setup(x => x.CalculateCostByIdAsync(
                    It.IsAny<int>(), It.IsAny<Usage>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("Malformed pricing configuration"));
            SetupSuccessfulGeneration(response);

            await Orchestrator.HandleAsync(request, context);

            EventBusMock.Verify(x => x.PublishAsync(
                It.Is<VideoGenerationCompleted>(e => e.RequestId == request.RequestId && e.Cost == 0m),
                It.IsAny<CancellationToken>()), Times.Once);
            EventBusMock.Verify(x => x.PublishAsync(
                It.IsAny<VideoGenerationFailed>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task ProviderTimeout_ShouldNotPublishRetryableFailure()
        {
            // Arrange
            var request = CreateTestEventRequest();
            var context = CreateEventContext();
            var exception = new TimeoutException("Temporary failure");

            SetupFailedGeneration(exception);

            // Act - Should handle failure gracefully
            await Orchestrator.HandleAsync(request, context);

            // Assert - retrying an unknown provider outcome could duplicate generation
            EventBusMock.Verify(x => x.PublishAsync(
                It.IsAny<VideoGenerationFailed>(),
                It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
