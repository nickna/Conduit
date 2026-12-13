using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Services;
using ConduitLLM.Core.Services.Strategies;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.Constants;
using ConduitLLM.Gateway.UsageTracking;

namespace ConduitLLM.Gateway.Endpoints
{
    /// <summary>
    /// Handles image generation requests following OpenAI's API format.
    /// </summary>
    public partial class ImagesEndpoints : GatewayEndpointHandlerBase
    {
        private readonly ImageGeneration _generation;
        private readonly AsyncTaskCancellation _cancellation;
        private readonly ILogger<ImagesEndpoints> _logger;
        private readonly IModelProviderMappingReader _modelMappingService;
        private readonly IAsyncTaskService _taskService;
        private readonly LinkGenerator _links;
        private readonly ConduitLLM.Core.Interfaces.IVirtualKeyRuntimeService _virtualKeyService;
        private readonly IProviderErrorTrackingService _errorTrackingService;

        public ImagesEndpoints(
            ILLMClientFactory clientFactory,
            IMediaStorageService storageService,
            ILogger<ImagesEndpoints> logger,
            IModelProviderMappingReader modelMappingService,
            IAsyncTaskService taskService,
            AsyncTaskCancellation cancellation,
            ConduitLLM.Core.Interfaces.IVirtualKeyRuntimeService virtualKeyService,
            IMediaLifecycleService mediaLifecycleService,
            IProviderErrorTrackingService errorTrackingService,
            Base64MediaProcessor base64MediaProcessor,
            UrlMediaProcessor urlMediaProcessor,
            IHttpContextAccessor httpContextAccessor,
            IMediaTaskSubmission mediaTaskSubmission,
            LinkGenerator links)
            : base(null, httpContextAccessor, logger)
        {
            _cancellation = cancellation;
            _generation = new ImageGeneration(clientFactory, storageService, mediaLifecycleService,
                base64MediaProcessor, urlMediaProcessor, mediaTaskSubmission, logger);
            _logger = logger;
            _modelMappingService = modelMappingService;
            _taskService = taskService;
            _links = links;
            _virtualKeyService = virtualKeyService;
            _errorTrackingService = errorTrackingService;
        }

        private async Task<ModelProviderMapping?> ResolveImageMappingAsync(string alias)
        {
            var mapping = await _modelMappingService.GetMappingByModelAliasAsync(alias);
            if (mapping is null)
            {
                _logger.LogWarning("No mapping found for model {Model}. Model must be configured in model mappings.",
                    LoggingSanitizer.S(alias));
                return null;
            }

            HttpContext.Items["ProviderId"] = mapping.ProviderId;
            HttpContext.Items["ProviderType"] = mapping.Provider?.ProviderType;
            if (mapping.ModelProviderTypeAssociation?.ModelCostId is int modelCostId)
                HttpContext.Items[HttpContextKeys.ModelCostId] = modelCostId;

            var supported = mapping.ModelProviderTypeAssociation?.Model?.SupportsImageGeneration == true;
            _logger.LogInformation("Model {Model} mapping found, supports image generation: {Supports}",
                LoggingSanitizer.S(alias), supported);
            return supported ? mapping : null;
        }

        private IRequestAccountingContext StartAccounting(ImageGenerationRequest request, int? virtualKeyId, string alias)
        {
            var accounting = HttpContext.GetOrCreateRequestAccountingContext();
            accounting.SetOperation(RequestOperation.Image, virtualKeyId, alias);
            HttpContext.SetUsageContext(ImageMappings.ToUsageContext(request, alias));
            return accounting;
        }

        private static IResult MissingPrompt() =>
            OpenAIError(400, "Prompt is required", "missing_parameter", "invalid_request_error", "prompt");

        private static IResult UnsupportedImageModel(string alias) =>
            OpenAIError(400, $"Model {alias} does not support image generation", "unsupported_model", "invalid_request_error", "model");
    }
}
