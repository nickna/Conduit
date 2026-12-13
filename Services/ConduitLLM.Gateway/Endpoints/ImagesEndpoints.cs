using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Services;
using ConduitLLM.Core.Services.Strategies;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.OpenApi;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Gateway.DTOs;
using ConduitLLM.Gateway.UsageTracking;
using Microsoft.AspNetCore.Mvc;

namespace ConduitLLM.Gateway.Endpoints
{
    /// <summary>
    /// Handles image generation requests following OpenAI's API format.
    /// </summary>
    public partial class ImagesEndpoints : GatewayEndpointHandlerBase
    {
        internal static void MapRoutes(IEndpointRouteBuilder app)
        {
            RouteGroupBuilder MapImageGroup(string prefix) => app.MapGroup(prefix)
                .RequireAuthorization("VirtualKeyAuthentication")
                .AddEndpointFilter<RequireBalanceEndpointFilter>()
                .AddEndpointFilter<OperationLoggingEndpointFilter>()
                .WithTags("Images");

            var images = MapImageGroup("/v1/images");
            images.MapPost("/generations",
                ([FromServices] ImagesEndpoints endpoints, ImageGenerationRequest request, CancellationToken cancellationToken) =>
                    endpoints.CreateImage(request, cancellationToken))
                .WithName("Images_Create")
                .WithMetadata(new UsageTrackingMetadata(RequestOperation.Image, "image"))
                .WithSummary("Creates one or more images given a prompt.")
                .Produces<ImageGenerationResponse>()
                .Produces<OpenAIErrorResponse>(402);

            var conduitImages = MapImageGroup("/v1/conduit/images");
            conduitImages.MapPost("/generations/async",
                ([FromServices] ImagesEndpoints endpoints, ImageGenerationRequest request) =>
                    endpoints.CreateImageAsync(request))
                .WithName("Images_CreateImageAsync")
                .WithMetadata(new UsageTrackingMetadata(RequestOperation.Image, "image"))
                .WithSummary("Creates an async image generation task.")
                .WithDescription("Accepts an image generation job and returns a task ID. Poll the task status endpoint for completion; acceptance is not the final generation result.")
                .Produces<AsyncTaskResponse>(StatusCodes.Status202Accepted)
                .Produces<OpenAIErrorResponse>(402);

            conduitImages.MapGet("/generations/{taskId}/status",
                ([FromServices] ImagesEndpoints endpoints, string taskId) =>
                    endpoints.GetGenerationStatus(taskId))
                .WithName("Images_GetStatus")
                .WithSummary("Gets the status of an async image generation task.")
                .WithParameterDescription("taskId", "The task ID.")
                .Produces<AsyncTaskStatusResponse>()
                .Produces<OpenAIErrorResponse>(402)
                .Produces<OpenAIErrorResponse>(404);

            conduitImages.MapDelete("/generations/{taskId}",
                ([FromServices] ImagesEndpoints endpoints, string taskId) =>
                    endpoints.CancelGeneration(taskId))
                .WithName("Images_Cancel")
                .WithSummary("Cancels an async image generation task.")
                .WithParameterDescription("taskId", "The task ID to cancel.")
                .Produces<TaskCancellationResponse>()
                .Produces<OpenAIErrorResponse>(402)
                .Produces<OpenAIErrorResponse>(404);
        }

        private readonly ILLMClientFactory _clientFactory;
        private readonly IMediaStorageService _storageService;
        private readonly ILogger<ImagesEndpoints> _logger;
        private readonly IModelProviderMappingService _modelMappingService;
        private readonly IAsyncTaskService _taskService;
        private readonly IMediaTaskSubmission _mediaTaskSubmission;
        private readonly ConduitLLM.Core.Interfaces.IVirtualKeyRuntimeService _virtualKeyService;
        private readonly IMediaLifecycleService _mediaLifecycleService;
        private readonly IProviderErrorTrackingService _errorTrackingService;
        private readonly Base64MediaProcessor _base64MediaProcessor;
        private readonly UrlMediaProcessor _urlMediaProcessor;

        public ImagesEndpoints(
            ILLMClientFactory clientFactory,
            IMediaStorageService storageService,
            ILogger<ImagesEndpoints> logger,
            IModelProviderMappingService modelMappingService,
            IAsyncTaskService taskService,
            IEventPublisher eventPublisher,
            ConduitLLM.Core.Interfaces.IVirtualKeyRuntimeService virtualKeyService,
            IMediaLifecycleService mediaLifecycleService,
            IProviderErrorTrackingService errorTrackingService,
            Base64MediaProcessor base64MediaProcessor,
            UrlMediaProcessor urlMediaProcessor,
            IHttpContextAccessor httpContextAccessor,
            IMediaTaskSubmission mediaTaskSubmission)
            : base(eventPublisher, httpContextAccessor, logger)
        {
            _clientFactory = clientFactory;
            _storageService = storageService;
            _logger = logger;
            _modelMappingService = modelMappingService;
            _taskService = taskService;
            _mediaTaskSubmission = mediaTaskSubmission;
            _virtualKeyService = virtualKeyService;
            _mediaLifecycleService = mediaLifecycleService;
            _errorTrackingService = errorTrackingService;
            _base64MediaProcessor = base64MediaProcessor;
            _urlMediaProcessor = urlMediaProcessor;
        }
    }
}
