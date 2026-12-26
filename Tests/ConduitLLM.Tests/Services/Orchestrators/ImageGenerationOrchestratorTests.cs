using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Models.Pricing;
using ConduitLLM.Core.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using ConduitLLM.Configuration.Interfaces;
using Moq;
using Xunit;

namespace ConduitLLM.Tests.Services.Orchestrators
{
    /// <summary>
    /// Unit tests for ImageGenerationOrchestrator.
    /// </summary>
    public class ImageGenerationOrchestratorTests : MediaGenerationOrchestratorTestBase<
        ImageGenerationOrchestrator,
        ConduitLLM.Core.Models.ImageGenerationRequest,
        ConduitLLM.Core.Models.ImageGenerationResponse,
        ImageGenerationRequested>
    {
        private Mock<ILLMClient>? _imageClientMock;
        private Mock<IMediaTaskReconciliationStore>? _reconciliationStoreMock;

        protected override string GetRequestId(ImageGenerationRequested request) => request.TaskId;
        protected override string? GetWebhookUrl(ImageGenerationRequested request) => request.WebhookUrl;

        public ImageGenerationOrchestratorTests()
        {
        }

        protected override ImageGenerationOrchestrator CreateOrchestrator() => CreateOrchestrator(null);

        private ImageGenerationOrchestrator CreateOrchestrator(IBatchSpendUpdateService? spend, TimeProvider? clock = null,
            IMediaTaskTerminalWriter? terminalWriter = null)
        {
            return new ImageGenerationOrchestrator(
                ClientFactoryMock.Object,
                TaskServiceMock.Object,
                StorageServiceMock.Object,
                EventBusMock.Object,
                ModelMappingServiceMock.Object,
                VirtualKeyServiceMock.Object,
                CostServiceMock.Object,
                TaskRegistryMock.Object,
                WebhookServiceMock.Object,
                HttpClientFactoryMock.Object,
                ParameterValidatorMock.Object,
                Metrics,
                ErrorTrackingServiceMock.Object,
                LoggerMock.Object as ILogger<ImageGenerationOrchestrator> ?? new Mock<ILogger<ImageGenerationOrchestrator>>().Object,
                batchSpendService: spend,
                terminalWriter: terminalWriter,
                reconciliationStore: _reconciliationStoreMock?.Object)
            {
                LeaseTimeProvider = clock ?? TimeProvider.System
            };
        }

        [Theory]
        [InlineData(TaskState.Cancelled, true, true)]
        [InlineData(TaskState.Indeterminate, true, false)]
        [InlineData(TaskState.Processing, false, false)]
        public async Task CancellationSignalRespectsCommittedOutcomeAndLaterRetriesAsync(
            TaskState state, bool signal, bool reportCancelled)
        {
            TaskServiceMock.Setup(t => t.GetPersistedStateAsync("job", It.IsAny<CancellationToken>()))
                .ReturnsAsync(state);
            await Orchestrator.HandleAsync(new ImageGenerationCancelled { TaskId = "job" }, CreateEventContext());
            TaskRegistryMock.Verify(r => r.TryCancel("job"), signal ? Times.Once() : Times.Never());
            EventBusMock.Verify(b => b.PublishAsync(It.Is<ImageGenerationProgress>(e => e.Status == "cancelled"),
                It.IsAny<CancellationToken>()), reportCancelled ? Times.Once() : Times.Never());
            TaskServiceMock.Verify(t => t.GetPersistedStateAsync("job", It.IsAny<CancellationToken>()), Times.Once);
            TaskServiceMock.VerifyNoOtherCalls();
        }

        protected override ImageGenerationRequested CreateTestEventRequest()
        {
            return new ImageGenerationRequested
            {
                TaskId = "test-task-id",
                VirtualKeyId = 1,
                Request = new ConduitLLM.Core.Models.ImageGenerationRequest
                {
                    Model = "test-model",
                    Prompt = "Generate a test image",
                    N = 2,
                    Size = "1024x1024",
                    Quality = "standard",
                    Style = "vivid",
                    ResponseFormat = "url"
                },
                WebhookUrl = "https://example.com/webhook",
                WebhookHeaders = new() { ["Authorization"] = "Bearer callback-test" },
                CorrelationId = "test-correlation-id"
            };
        }

        protected override ConduitLLM.Core.Models.ImageGenerationResponse CreateTestResponse()
        {
            return new ConduitLLM.Core.Models.ImageGenerationResponse
            {
                Created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                Data = new List<ConduitLLM.Core.Models.ImageData>
                {
                    new ConduitLLM.Core.Models.ImageData
                    {
                        Url = "https://example.com/image1.png"
                    },
                    new ConduitLLM.Core.Models.ImageData
                    {
                        Url = "https://example.com/image2.png"
                    }
                }
            };
        }

        protected override void SetupSuccessfulGeneration(ConduitLLM.Core.Models.ImageGenerationResponse response)
        {
            // Mock client for image generation
            _imageClientMock = new Mock<ILLMClient>();
            _imageClientMock.Setup(x => x.CreateImageAsync(
                It.IsAny<ConduitLLM.Core.Models.ImageGenerationRequest>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
                .ReturnsAsync(response);
            
            ClientFactoryMock.Setup(x => x.GetClientByProviderIdAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(_imageClientMock.Object);
            
            StorageServiceMock.Setup(x => x.StoreAsync(
                It.IsAny<Stream>(),
                It.IsAny<MediaMetadata>(),
                It.IsAny<IProgress<long>>()))
                .ReturnsAsync(new MediaStorageResult
                {
                    StorageKey = "image-key",
                    Url = "https://storage.example.com/image.png",
                    SizeBytes = 1024
                });
        }

        [Fact]
        public async Task HandleAsync_ProPartialBatch_DiscountsEstimateAndActualIndependently()
        {
            var request = CreateTestEventRequest();
            _reconciliationStoreMock = new();
            SetupPersistedSubscription(request, new("PRO", 10, 300));
            var response = CreateTestResponse();
            response.Data.RemoveAt(1);
            SetupSuccessfulGeneration(response);
            CostServiceMock.Setup(x => x.CalculateCostAsync("provider-model-id", It.IsAny<Usage>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync((string _, Usage usage, CancellationToken _) => usage.ImageCount == 2 ? 2m : 1m);
            var batch = new Mock<IBatchSpendUpdateService>();
            batch.Setup(x => x.TryReserveSpendAsync(1, 1.80m, request.TaskId, It.IsNotNull<string>())).ReturnsAsync(true);
            var writer = new Mock<IMediaTaskTerminalWriter>();
            writer.Setup(x => x.CommitAsync(It.IsAny<MediaTaskTerminalTransition>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            await CreateOrchestrator(batch.Object, terminalWriter: writer.Object).HandleAsync(request, CreateEventContext());

            batch.Verify(x => x.TryReserveSpendAsync(1, 1.80m, request.TaskId, It.IsNotNull<string>()), Times.Once);
            var events = EventBusMock.Invocations.Select(call => call.Arguments[0]).ToList();
            Assert.Empty(events.OfType<SpendUpdateRequested>()); // Only the transactional outbox may publish it.
            Assert.Equal(0.90m, Assert.Single(events.OfType<MediaRequestCostRequested>()).Cost);
            Assert.Equal(0.90m, Assert.Single(events.OfType<ImageGenerationCompleted>()).Cost);
            var transition = Assert.IsType<MediaTaskTerminalTransition>(Assert.Single(writer.Invocations).Arguments[0]);
            _reconciliationStoreMock.Verify(r => r.CommitSubscriptionSpendAsync(transition.ExpectedWorkerId!, 1m,
                It.Is<SpendUpdateRequested>(e => e.Amount == 0.90m && e.KeyId == 1 && e.RequestId == request.TaskId),
                CancellationToken.None), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_UnknownChargeCommit_RequiresReviewWithoutRedispatch()
        {
            var request = CreateTestEventRequest();
            SetupPersistedSubscription(request, new("PRO", 10, 300));
            SetupSuccessfulGeneration(CreateTestResponse());
            var batch = new Mock<IBatchSpendUpdateService>();
            batch.Setup(x => x.TryReserveSpendAsync(1, 0.009m, request.TaskId, It.IsNotNull<string>())).ReturnsAsync(true);
            _reconciliationStoreMock = new();
            _reconciliationStoreMock.Setup(r => r.CommitSubscriptionSpendAsync(It.IsAny<string>(), 0.01m,
                    It.IsAny<SpendUpdateRequested>(), CancellationToken.None))
                .ThrowsAsync(new IOException("Lost confirmation"));
            var writer = new Mock<IMediaTaskTerminalWriter>();
            writer.Setup(x => x.CommitAsync(It.IsAny<MediaTaskTerminalTransition>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            await CreateOrchestrator(batch.Object, terminalWriter: writer.Object).HandleAsync(request, CreateEventContext());

            var transition = Assert.IsType<MediaTaskTerminalTransition>(Assert.Single(writer.Invocations).Arguments[0]);
            Assert.Equal(TaskState.Indeterminate, transition.State);
            Assert.Contains("billing confirmation failed", transition.Error);
            batch.Verify(r => r.ReleaseSpendReservationAsync(1, request.TaskId, It.IsAny<string>()), Times.Never);
            Assert.DoesNotContain(EventBusMock.Invocations, i => i.Arguments[0] is SpendUpdateRequested or ImageGenerationCompleted);
        }

        [Fact]
        public async Task HandleAsync_UnpricedSubscription_FailsBeforeProviderDispatch()
        {
            var request = CreateTestEventRequest();
            _reconciliationStoreMock = new();
            SetupPersistedSubscription(request, new("FREE", 0, 60));
            CostServiceMock.Setup(x => x.CalculateCostAsync("provider-model-id", It.IsAny<Usage>(),
                    It.IsAny<CancellationToken>())).ReturnsAsync(0m);
            await CreateOrchestrator(Mock.Of<IBatchSpendUpdateService>()).HandleAsync(request, CreateEventContext());
            TaskServiceMock.Verify(x => x.MarkProviderInvocationStartedAsync(
                request.TaskId, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            TaskServiceMock.Verify(x => x.UpdateTaskStatusAsync(request.TaskId, TaskState.Failed,
                It.IsAny<int?>(), It.IsAny<object?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_ContextRecordingFailureCannotMarkAnUninvokedProviderIndeterminate()
        {
            var request = CreateTestEventRequest();
            SetupSuccessfulGeneration(CreateTestResponse());
            _reconciliationStoreMock = new Mock<IMediaTaskReconciliationStore>();
            _reconciliationStoreMock.Setup(x => x.RecordInvocationAsync(
                request.TaskId, It.IsAny<string>(), It.IsAny<MediaProviderOperation>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("Context persistence failed"));

            await Orchestrator.HandleAsync(request, CreateEventContext());

            TaskServiceMock.Verify(x => x.MarkProviderInvocationStartedAsync(
                request.TaskId, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            _imageClientMock!.Verify(x => x.CreateImageAsync(It.IsAny<ImageGenerationRequest>(),
                It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
            TaskServiceMock.Verify(x => x.UpdateTaskStatusAsync(request.TaskId, TaskState.Failed,
                It.IsAny<int?>(), It.IsAny<object?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
            TaskServiceMock.Verify(x => x.UpdateTaskStatusAsync(request.TaskId, TaskState.Indeterminate,
                It.IsAny<int?>(), It.IsAny<object?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        public static TheoryData<int?, decimal> StepCharges => new()
        {
            { 50, 50m * 0.00015m },
            { 51, 51m * 0.00013m },
            { 0, 0.00013m },
            { -1, 0.00013m },
            { null, 0.00013m }
        };

        [Theory]
        [MemberData(nameof(StepCharges))]
        public async Task HandleAsync_BillsReportedImageStepsOnlyAsync(int? steps, decimal expectedCost)
        {
            var request = CreateTestEventRequest();
            request.Request.ExtensionData = new()
            {
                ["num_inference_steps"] = JsonSerializer.SerializeToElement(5),
                ["inference_steps"] = JsonSerializer.SerializeToElement(1),
                ["pricing_parameters"] = JsonSerializer.SerializeToElement(new { inference_steps = 50 })
            };
            var response = CreateTestResponse();
            response.Usage = new Usage { InferenceSteps = steps, ImageCount = 99, PromptTokens = 300, IsBatch = true };
            SetupSuccessfulGeneration(response);
            var evaluator = new PricingRulesEvaluator(NullLogger<PricingRulesEvaluator>.Instance);
            var template = PricingRuleTemplates.Create("per_step");
            CostServiceMock.Setup(service => service.CalculateCostAsync(
                    "provider-model-id", It.IsAny<Usage>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string _, Usage usage, CancellationToken _) => evaluator.Evaluate(template, usage).Cost);

            await Orchestrator.HandleAsync(request, CreateEventContext());

            var billedSteps = steps > 0 ? steps : null;
            CostServiceMock.Verify(service => service.CalculateCostAsync("provider-model-id",
                It.Is<Usage>(usage => usage.InferenceSteps == billedSteps && usage.ImageCount == 2 &&
                    usage.PromptTokens == null && usage.IsBatch == null),
                It.IsAny<CancellationToken>()), Times.Once);
            EventBusMock.Verify(bus => bus.PublishAsync(
                It.Is<SpendUpdateRequested>(spend => spend.Amount == expectedCost),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_PreservesImageEditAndNewRequestFields()
        {
            var request = CreateTestEventRequest();
            request.Request.Image = "base64-image";
            request.Request.Mask = "base64-mask";
            request.Request.Operation = "edit";
            request.Request.Background = "transparent";
            request.Request.OutputFormat = "webp";
            var response = CreateTestResponse();
            SetupSuccessfulGeneration(response);

            await Orchestrator.HandleAsync(request, CreateEventContext());

            _imageClientMock!.Verify(client => client.CreateImageAsync(
                It.Is<ConduitLLM.Core.Models.ImageGenerationRequest>(providerRequest =>
                    providerRequest.Image == "base64-image" &&
                    providerRequest.Mask == "base64-mask" &&
                    providerRequest.Operation == "edit" &&
                    providerRequest.Background == "transparent" &&
                    providerRequest.OutputFormat == "webp"),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        protected override void SetupFailedGeneration(Exception exception)
        {
            // Setup to simulate failure during orchestration
            ClientFactoryMock.Setup(x => x.GetClientByProviderIdAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(exception);
        }

        [Fact]
        public async Task HandleAsync_WithMultipleImages_ShouldProcessAllInParallel()
        {
            // Arrange
            var request = CreateTestEventRequest();
            var context = CreateEventContext();
            var response = CreateTestResponse();

            SetupSuccessfulGeneration(response);

            // Act
            await Orchestrator.HandleAsync(request, context);

            // Assert - Should publish progress event with correct counts
            EventBusMock.Verify(x => x.PublishAsync(
                It.Is<ImageGenerationProgress>(e =>
                    e.TaskId == request.TaskId &&
                    e.TotalImages == 2),
                It.IsAny<CancellationToken>()), Times.AtLeastOnce);
        }

        [Fact]
        public async Task HandleAsync_WithBase64Response_ShouldProcessCorrectly()
        {
            // Arrange
            var request = CreateTestEventRequest();
            var context = CreateEventContext();
            
            var response = new ConduitLLM.Core.Models.ImageGenerationResponse
            {
                Created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                Data = new List<ConduitLLM.Core.Models.ImageData>
                {
                    new ConduitLLM.Core.Models.ImageData
                    {
                        B64Json = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg=="
                    }
                }
            };

            SetupSuccessfulGeneration(response);

            // Act
            await Orchestrator.HandleAsync(request, context);

            // Assert
            TaskServiceMock.Verify(x => x.UpdateTaskStatusAsync(
                request.TaskId,
                TaskState.Completed,
                It.IsAny<int?>(),
                It.IsAny<object?>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_WithUrlResponse_ShouldDownloadAndStore()
        {
            // Arrange
            var request = CreateTestEventRequest();
            var context = CreateEventContext();
            var response = CreateTestResponse();

            SetupSuccessfulGeneration(response);

            // Setup HTTP client for downloading
            var httpClient = new System.Net.Http.HttpClient(new MockHttpMessageHandler());
            HttpClientFactoryMock.Setup(x => x.CreateClient(It.IsAny<string>()))
                .Returns(httpClient);

            // Act
            await Orchestrator.HandleAsync(request, context);

            // Assert
            TaskServiceMock.Verify(x => x.UpdateTaskStatusAsync(
                request.TaskId,
                TaskState.Completed,
                It.IsAny<int?>(),
                It.IsAny<object?>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task PublishCompletedEvent_ShouldIncludeAllImageUrls()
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
                It.Is<ImageGenerationCompleted>(e =>
                    e.TaskId == request.TaskId &&
                    e.Images.Count == 2 &&
                    e.CorrelationId == request.CorrelationId),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task PublishProgressEvent_ShouldTrackImageCompletion()
        {
            // Arrange
            var request = CreateTestEventRequest();
            var context = CreateEventContext();
            var response = CreateTestResponse();

            SetupSuccessfulGeneration(response);

            // Act
            await Orchestrator.HandleAsync(request, context);

            // Assert - Should publish initial progress
            EventBusMock.Verify(x => x.PublishAsync(
                It.Is<ImageGenerationProgress>(e =>
                    e.TaskId == request.TaskId &&
                    e.Status == "processing" &&
                    e.ImagesCompleted == 0 &&
                    e.TotalImages == 2),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task CreateWebhookPayload_ShouldIncludeAllImageDetails()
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
                It.Is<WebhookDeliveryRequested>(w =>
                    w.TaskId == request.TaskId &&
                    w.WebhookUrl == request.WebhookUrl),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task HandleAsync_WithPartialImageFailure_ShouldProcessSuccessfulOnes()
        {
            // Arrange
            var request = CreateTestEventRequest();
            var context = CreateEventContext();
            
            // Create response with one valid URL and one invalid
            var response = new ConduitLLM.Core.Models.ImageGenerationResponse
            {
                Created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                Data = new List<ConduitLLM.Core.Models.ImageData>
                {
                    new ConduitLLM.Core.Models.ImageData
                    {
                        Url = "https://example.com/image1.png"
                    },
                    new ConduitLLM.Core.Models.ImageData
                    {
                        // Neither URL nor B64Json - should be skipped
                    }
                }
            };

            SetupSuccessfulGeneration(response);

            // Act
            await Orchestrator.HandleAsync(request, context);

            // Assert - Should complete successfully with partial results
            TaskServiceMock.Verify(x => x.UpdateTaskStatusAsync(
                request.TaskId,
                TaskState.Completed,
                It.IsAny<int?>(),
                It.IsAny<object?>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task MiniMaxDeliveryFailure_PreservesOneDebitAndOriginalOutputRecovery(bool rejectedUrl)
        {
            var request = CreateTestEventRequest();
            request.Request.ResponseFormat = "b64_json";
            var response = CreateTestResponse();
            ModelMappingServiceMock.Setup(x => x.GetMappingByModelAliasAsync("test-model"))
                .ReturnsAsync(new ConduitLLM.Configuration.Entities.ModelProviderMapping
                {
                    Id = 1, ModelAlias = "test-model", ProviderId = 1, ProviderModelId = "image-01", IsEnabled = true,
                    Provider = new() { Id = 1, ProviderType = ConduitLLM.Configuration.ProviderType.MiniMax }
                });
            if (rejectedUrl)
                response.Data[1] = new(); // Adapter preserved the count but removed the unsafe URL.
            else
                foreach (var item in response.Data)
                {
                    item.Url = null;
                    item.B64Json = "AQID";
                }

            _reconciliationStoreMock = new Mock<IMediaTaskReconciliationStore>();
            SetupSuccessfulGeneration(response);
            StorageServiceMock.Setup(s => s.StoreAsync(It.IsAny<Stream>(), It.IsAny<MediaMetadata>(),
                    It.IsAny<IProgress<long>>()))
                .ThrowsAsync(new IOException("Simulated outage"));

            await CreateOrchestrator(null).HandleAsync(request, CreateEventContext());

            _imageClientMock!.Verify(c => c.CreateImageAsync(It.Is<ImageGenerationRequest>(r => r.DeferImageDelivery),
                It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
            CostServiceMock.Verify(c => c.CalculateCostAsync("image-01", It.Is<Usage>(u => u.ImageCount == 2),
                It.IsAny<CancellationToken>()), Times.Once);
            EventBusMock.Verify(b => b.PublishAsync(It.Is<SpendUpdateRequested>(s =>
                s.RequestId == request.TaskId && s.Amount == 0.01m), It.IsAny<CancellationToken>()), Times.Once);
            TaskServiceMock.Verify(s => s.UpdateTaskStatusAsync(request.TaskId, TaskState.Indeterminate,
                It.IsAny<int?>(), It.IsAny<object?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
            EventBusMock.Verify(b => b.PublishAsync(It.IsAny<ImageGenerationCompleted>(),
                It.IsAny<CancellationToken>()), Times.Never);
            if (rejectedUrl)
                HttpClientFactoryMock.Verify(f => f.CreateClient(It.IsAny<string>()), Times.Never);
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, false)]
        [InlineData(true, true)]
        public async Task MiniMaxPartialBatch_ShutdownKeepsCompletedOperationAndActualCount(bool metadataFailure, bool lostLease)
        {
            using var shutdown = new CancellationTokenSource();
            var request = CreateTestEventRequest();
            request.Request.N = 3;
            request.Request.ResponseFormat = "b64_json";
            ModelMappingServiceMock.Setup(x => x.GetMappingByModelAliasAsync("test-model"))
                .ReturnsAsync(new ConduitLLM.Configuration.Entities.ModelProviderMapping
                {
                    Id = 1, ModelAlias = "test-model", ProviderId = 1, ProviderModelId = "image-01", IsEnabled = true,
                    Provider = new() { Id = 1, ProviderType = ConduitLLM.Configuration.ProviderType.MiniMax }
                });
            SetupSuccessfulGeneration(new ConduitLLM.Core.Models.ImageGenerationResponse
            {
                Created = 1,
                CompletedOperation = new MediaProviderOperation(1, 7, "image-01", "MiniMax", "original-operation"),
                Data = [new() { B64Json = "AQID" }]
            });
            _reconciliationStoreMock = new Mock<IMediaTaskReconciliationStore>();
            if (metadataFailure)
                _reconciliationStoreMock.Setup(s => s.RecordOperationAsync(request.TaskId, It.IsAny<string>(),
                        It.IsAny<MediaProviderOperation>(), It.IsAny<CancellationToken>()))
                    .ThrowsAsync(new IOException("Simulated metadata failure"));
            var writer = new Mock<IMediaTaskTerminalWriter>();
            writer.Setup(w => w.CommitAsync(It.IsAny<MediaTaskTerminalTransition>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);
            StorageServiceMock.Setup(s => s.StoreAsync(It.IsAny<Stream>(), It.IsAny<MediaMetadata>(),
                    It.IsAny<IProgress<long>>()))
                .Returns(() =>
                {
                    shutdown.Cancel();
                    return Task.FromCanceled<MediaStorageResult>(shutdown.Token);
                });
            TaskServiceMock.Setup(s => s.ExtendTaskLeaseAsync(request.TaskId, It.IsAny<string>(),
                    It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>())).ReturnsAsync(!lostLease);

            await CreateOrchestrator(null, terminalWriter: writer.Object).HandleAsync(request, CreateEventContext(shutdown.Token));

            TaskServiceMock.Verify(s => s.MarkProviderInvocationCompletedAsync(request.TaskId,
                It.IsAny<string>(), "original-operation", CancellationToken.None), Times.Once);
            _reconciliationStoreMock.Verify(s => s.RecordOperationAsync(request.TaskId, It.IsAny<string>(),
                It.Is<MediaProviderOperation>(p => p.CredentialId == 7 && p.GeneratedImageCount == 1 &&
                    p.OperationId == "original-operation"), It.IsAny<CancellationToken>()), Times.Once);
            CostServiceMock.Verify(c => c.CalculateCostAsync("image-01", It.Is<Usage>(u => u.ImageCount == 1),
                It.IsAny<CancellationToken>()), Times.Once);
            EventBusMock.Verify(b => b.PublishAsync(It.Is<SpendUpdateRequested>(s =>
                s.RequestId == request.TaskId && s.Amount == 0.01m), It.IsAny<CancellationToken>()), Times.Once);
            if (lostLease)
                Assert.Empty(writer.Invocations);
            else
            {
                var saved = Assert.IsType<MediaTaskTerminalTransition>(Assert.Single(writer.Invocations).Arguments[0]);
                Assert.Equal(TaskState.Indeterminate, saved.State);
                Assert.Equal(1, saved.GeneratedImageCount);
                Assert.False(string.IsNullOrEmpty(saved.ExpectedWorkerId));
                Assert.Null(saved.Webhook);
            }
        }

        [Fact]
        public async Task HandleAsync_WhenAllImageStorageFails_ShouldBillProviderGeneratedImages()
        {
            // Arrange
            var request = CreateTestEventRequest();
            var response = new ConduitLLM.Core.Models.ImageGenerationResponse
            {
                Created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                Data = Enumerable.Range(0, 2)
                    .Select(_ => new ConduitLLM.Core.Models.ImageData
                    {
                        B64Json = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg=="
                    })
                    .ToList()
            };
            SetupSuccessfulGeneration(response);

            StorageServiceMock.Setup(x => x.StoreAsync(
                    It.IsAny<Stream>(),
                    It.IsAny<MediaMetadata>(),
                    It.IsAny<IProgress<long>>()))
                .ThrowsAsync(new InvalidOperationException("Storage unavailable"));

            // Act
            await Orchestrator.HandleAsync(request, CreateEventContext());

            // Assert: storage failures do not change the provider-generated usage or spend.
            CostServiceMock.Verify(x => x.CalculateCostAsync(
                "provider-model-id",
                It.Is<Usage>(usage => usage.ImageCount == 2),
                It.IsAny<CancellationToken>()), Times.Once);
            EventBusMock.Verify(x => x.PublishAsync(
                It.Is<SpendUpdateRequested>(spend => spend.KeyId == 1 && spend.Amount == 0.01m),
                It.IsAny<CancellationToken>()), Times.Once);
            EventBusMock.Verify(x => x.PublishAsync(
                It.Is<ImageGenerationCompleted>(completed =>
                    completed.TaskId == request.TaskId &&
                    completed.Images.Count == 0 &&
                    completed.Cost == 0.01m),
                It.IsAny<CancellationToken>()), Times.Once);
            TaskServiceMock.Verify(x => x.UpdateTaskStatusAsync(
                request.TaskId,
                TaskState.Completed,
                It.IsAny<int?>(),
                It.IsAny<object?>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public async Task LeaseHeartbeat_AlwaysReleasesClaimAndUnregistersWorkerAsync(bool disposed, bool renewalFails)
        {
            var request = CreateTestEventRequest();
            var clock = new FakeTimeProvider();
            var renewal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var reservations = new Mock<IBatchSpendUpdateService>();
            reservations.Setup(r => r.TryReserveSpendAsync(1, 0.01m, request.TaskId, It.IsNotNull<string>()))
                .ReturnsAsync(true);
            CancellationTokenSource? source = null;
            TaskRegistryMock.Setup(r => r.RegisterClaimedTask(request.TaskId, It.IsAny<CancellationTokenSource>()))
                .Callback((string _, CancellationTokenSource owner) => source = owner);
            TaskServiceMock.Setup(t => t.MarkProviderInvocationStartedAsync(
                    request.TaskId, It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns(async () =>
                {
                    // Keep the reservation live while the first heartbeat runs.
                    clock.Advance(TimeSpan.FromMinutes(1));
                    await renewal.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    return false;
                });
            var failure = new IOException("Lease storage unavailable");
            TaskServiceMock.Setup(t => t.ExtendTaskLeaseAsync(
                    request.TaskId, It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
                .Returns(() =>
                {
                    if (disposed) source!.Dispose();
                    renewal.TrySetResult();
                    return renewalFails ? Task.FromException<bool>(failure) : Task.FromResult(false);
                });

            var execution = CreateOrchestrator(reservations.Object, clock).HandleAsync(request, CreateEventContext());
            if (renewalFails)
                Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => execution));
            else
                await execution;

            Assert.NotNull(source);
            Assert.Equal(!disposed && !renewalFails, source.IsCancellationRequested);
            reservations.Verify(r => r.ReleaseSpendReservationAsync(1, request.TaskId, It.IsNotNull<string>()), Times.Once);
            TaskRegistryMock.Verify(r => r.UnregisterTask(request.TaskId, source), Times.Once);
        }

        [Theory]
        [InlineData(0, true)]
        [InlineData(100, false)]
        public async Task HandleAsync_WhenGroupBalanceIsExhaustedOrReservationFails_ShouldNotCallProvider(
            int pendingSpend, bool expectReservation)
        {
            // Arrange
            var batchSpendService = new Mock<IBatchSpendUpdateService>();
            batchSpendService.Setup(x => x.GetPendingSpendForGroupAsync(7)).ReturnsAsync((decimal)pendingSpend);
            batchSpendService
                .Setup(x => x.TryReserveSpendAsync(1, 0.01m, "test-task-id", It.IsAny<string>()))
                .ReturnsAsync(false);

            var orchestrator = CreateOrchestrator(batchSpendService.Object);

            // Act
            await orchestrator.HandleAsync(CreateTestEventRequest(), CreateEventContext());

            // Assert
            batchSpendService.Verify(x => x.GetPendingSpendForGroupAsync(7), Times.Once);
            batchSpendService.Verify(
                x => x.TryReserveSpendAsync(1, 0.01m, "test-task-id", It.IsNotNull<string>()),
                expectReservation ? Times.Once() : Times.Never());
            ClientFactoryMock.Verify(
                x => x.GetClientByProviderIdAsync(
                    It.IsAny<int>(),
                    It.IsAny<string>(),
                    It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task HandleAsync_WhenCancelledAfterProviderCompletes_ShouldStillPublishSpend()
        {
            // Arrange: cancel as soon as billing is published, before media download/storage starts.
            using var cancellationSource = new CancellationTokenSource();
            var request = CreateTestEventRequest();
            var response = CreateTestResponse();
            SetupSuccessfulGeneration(response);

            HttpClientFactoryMock.Setup(x => x.CreateClient(It.IsAny<string>()))
                .Returns(new System.Net.Http.HttpClient(new MockHttpMessageHandler()));
            EventBusMock.Setup(x => x.PublishAsync(
                    It.IsAny<SpendUpdateRequested>(),
                    It.IsAny<CancellationToken>()))
                .Callback(() => cancellationSource.Cancel())
                .Returns(Task.CompletedTask);

            // Act
            await Orchestrator.HandleAsync(request, CreateEventContext(cancellationSource.Token));

            // Assert: provider output is billed even though subsequent processing is cancelled.
            CostServiceMock.Verify(x => x.CalculateCostAsync(
                "provider-model-id",
                It.Is<Usage>(usage => usage.ImageCount == 2),
                It.IsAny<CancellationToken>()), Times.Once);
            EventBusMock.Verify(x => x.PublishAsync(
                It.Is<SpendUpdateRequested>(spend => spend.KeyId == 1 && spend.Amount == 0.01m),
                It.IsAny<CancellationToken>()), Times.Once);
            TaskServiceMock.Verify(x => x.UpdateTaskStatusAsync(
                request.TaskId,
                TaskState.Cancelled,
                It.IsAny<int?>(),
                It.IsAny<object?>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        private class MockHttpMessageHandler : System.Net.Http.HttpMessageHandler
        {
            protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(
                System.Net.Http.HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return Task.FromCanceled<System.Net.Http.HttpResponseMessage>(cancellationToken);
                }

                var response = new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new System.Net.Http.ByteArrayContent(new byte[] { 0x89, 0x50, 0x4E, 0x47 })
                };
                return Task.FromResult(response);
            }
        }
    }
}
