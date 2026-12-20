using System.Text.Json;
using ConduitLLM.Core.Configuration;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Services;
using ConduitLLM.Core.Services.Strategies;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Models;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.Constants;
using ConduitLLM.Gateway.Options;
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
        private readonly JsonSerializerOptions _jsonOptions;
        private readonly IProviderErrorTranslator _providerErrorTranslator;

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
            LinkGenerator links,
            JsonSerializerOptions? jsonOptions = null,
            IProviderErrorTranslator? providerErrorTranslator = null)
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
            _jsonOptions = jsonOptions ?? GatewayJsonOptions.Create();
            _providerErrorTranslator = providerErrorTranslator ?? new ProviderErrorTranslator(new CustomerErrorOptions());
        }

        private async Task<(ModelProviderMapping? Mapping, bool SupportsStreaming)> ResolveImageMappingAsync(string alias)
        {
            var mapping = await _modelMappingService.GetMappingByModelAliasAsync(alias);
            if (mapping is null)
            {
                _logger.LogWarning("No mapping found for model {Model}. Model must be configured in model mappings.",
                    LoggingSanitizer.S(alias));
                return (null, false);
            }

            HttpContext.Items["ProviderId"] = mapping.ProviderId;
            HttpContext.Items["ProviderType"] = mapping.Provider?.ProviderType;
            if (mapping.ModelProviderTypeAssociation?.ModelCostId is int modelCostId)
                HttpContext.Items[HttpContextKeys.ModelCostId] = modelCostId;

            var association = mapping.ModelProviderTypeAssociation;
            var capabilities = association?.Model is { } model ? ModelCapabilityResolver.Resolve(model, association) : null;
            _logger.LogInformation("Model {Model} mapping found, supports image generation: {Supports}",
                LoggingSanitizer.S(alias), capabilities?.SupportsImageGeneration == true);
            return capabilities?.SupportsImageGeneration == true
                ? (mapping, capabilities.SupportsStreaming)
                : (null, false);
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
