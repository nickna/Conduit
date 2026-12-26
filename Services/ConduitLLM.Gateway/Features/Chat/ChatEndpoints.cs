using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using ConduitLLM.Core;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Services;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Gateway.Metrics;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Gateway.UsageTracking;
using ConduitLLM.Gateway.Billing;
using ConduitLLM.Gateway.Models;
using ConduitLLM.Gateway.RateLimiting;
using GatewayOpsMetrics = ConduitLLM.Gateway.Services.GatewayOperationsMetricsService;

using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Mvc;

namespace ConduitLLM.Gateway.Endpoints
{
    /// <summary>The Conduit chat route accepts provider content and emits named SSE events.</summary>
    internal sealed class EnhancedChatMetadata
    {
        internal static bool IsEnabled(HttpContext context) =>
            context.GetEndpoint()?.Metadata.GetMetadata<EnhancedChatMetadata>() is not null;
    }

    /// <summary>
    /// Handles chat completion requests following OpenAI's API format.
    /// </summary>
    public partial class ChatEndpoints : GatewayEndpointHandlerBase
    {
        internal static void MapRoutes(IEndpointRouteBuilder app)
        {
            RouteHandlerBuilder MapCompletion(string path, string operationId) =>
                app.MapPost(path,
                    ([FromServices] ChatEndpoints endpoints, ChatCompletionRequest request, CancellationToken cancellationToken) =>
                        endpoints.CreateChatCompletion(request, cancellationToken))
                .RequireAuthorization("VirtualKeyAuthentication")
                .AddEndpointFilter<ChatContentValidationFilter>()
                .AddEndpointFilter<RequireBalanceEndpointFilter>()
                .AddEndpointFilter<TokenRateLimitFilter>()
                .AddEndpointFilter<OperationLoggingEndpointFilter>()
                .WithTags("Chat")
                .WithName(operationId)
                .WithMetadata(new UsageTrackingMetadata(RequestOperation.ChatCompletion, "chat"));

            MapCompletion("/v1/chat/completions", "Chat_CreateCompletion")
                .WithSummary("Creates a chat completion.")
                .WithDescription("Returns a chat completion as application/json. Set stream=true to receive OpenAI text/event-stream chunks and a [DONE] sentinel. Set stream_options.include_usage=true for a final usage chunk when the provider reports usage. Conduit progress and metrics events are available at /v1/conduit/chat/completions. Models and capabilities depend on the virtual key and configured provider.")
                .Produces<ChatCompletionResponse>(200, "application/json")
                .Produces<OpenAIErrorResponse>(400)
                .Produces<OpenAIErrorResponse>(404)
                .Produces<OpenAIErrorResponse>(500)
                .Produces<OpenAIErrorResponse>(402);

            MapCompletion("/v1/conduit/chat/completions", "Chat_CreateEnhancedCompletion")
                .WithMetadata(new EnhancedChatMetadata())
                .WithSummary("Creates a chat completion with Conduit streaming events.")
                .WithDescription("Uses the same chat execution and accounting as /v1/chat/completions. Supports video_url, additional input_audio formats, and provider-specific content parts with a nonempty type discriminator; the configured provider determines support. Known content parts retain their required fields and documented value restrictions. Set stream=true for chat chunks plus named Conduit metrics, reasoning, and tool progress events, followed by [DONE].")
                .Produces<ChatCompletionResponse>(200, "application/json")
                .Produces<OpenAIErrorResponse>(400)
                .Produces<OpenAIErrorResponse>(404)
                .Produces<OpenAIErrorResponse>(408)
                .Produces<OpenAIErrorResponse>(413)
                .Produces<OpenAIErrorResponse>(500)
                .Produces<OpenAIErrorResponse>(402);
        }

        private readonly Conduit _conduit;
        private readonly ILogger<ChatEndpoints> _logger;
        private readonly ConduitLLM.Configuration.Interfaces.IModelProviderMappingReader _modelMappingService;
        private readonly JsonSerializerOptions _jsonSerializerOptions;
        private readonly ConduitLLM.Core.Interfaces.IUsageEstimationService _usageEstimationService;
        private readonly ConduitLLM.Persistence.Interfaces.IFunctionConfigurationReader? _functionConfigurations;
        private readonly ConduitLLM.Configuration.Interfaces.IGlobalSettingsCacheService _globalSettingsCacheService;
        private readonly UsageTrackingOptions _usageTrackingOptions;
        private readonly ChatSpendAdmission _admission;
        private readonly ConduitLLM.Core.Interfaces.IProviderErrorTranslator _providerErrorTranslator;
        private readonly ConduitLLM.Core.Interfaces.ICostCalculationService? _costCalculationService;
        private readonly ConduitLLM.Gateway.Services.IToolCostCalculationService? _toolCostCalculationService;

        public ChatEndpoints(
            Conduit conduit,
            ILogger<ChatEndpoints> logger,
            ConduitLLM.Configuration.Interfaces.IModelProviderMappingReader modelMappingService,
            JsonSerializerOptions jsonSerializerOptions,
            IEventPublisher eventPublisher,
            ConduitLLM.Configuration.Interfaces.IGlobalSettingsCacheService globalSettingsCacheService,
            ConduitLLM.Core.Interfaces.IUsageEstimationService usageEstimationService,
            ConduitLLM.Functions.Interfaces.IFunctionConfigurationRepository? functionConfigRepository = null,
            IOptions<UsageTrackingOptions>? usageTrackingOptions = null,
            IChatSpendEstimator? chatSpendEstimator = null,
            ISpendReservationService? spendReservationService = null,
            IOptions<BillingAdmissionOptions>? billingAdmissionOptions = null,
            IHttpContextAccessor? httpContextAccessor = null,
            ConduitLLM.Core.Interfaces.IProviderErrorTranslator? providerErrorTranslator = null,
            ConduitLLM.Core.Interfaces.ICostCalculationService? costCalculationService = null,
            ConduitLLM.Gateway.Services.IToolCostCalculationService? toolCostCalculationService = null) : base(eventPublisher, httpContextAccessor ?? throw new ArgumentNullException(nameof(httpContextAccessor)), logger)
        {
            _conduit = conduit ?? throw new ArgumentNullException(nameof(conduit));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _modelMappingService = modelMappingService ?? throw new ArgumentNullException(nameof(modelMappingService));
            _jsonSerializerOptions = jsonSerializerOptions ?? throw new ArgumentNullException(nameof(jsonSerializerOptions));
            _globalSettingsCacheService = globalSettingsCacheService ?? throw new ArgumentNullException(nameof(globalSettingsCacheService));
            _usageEstimationService = usageEstimationService ?? throw new ArgumentNullException(nameof(usageEstimationService));
            _functionConfigurations = functionConfigRepository is null
                ? null
                : new ConduitLLM.Functions.Services.RepositoryFunctionConfigurationReader(functionConfigRepository);
            _usageTrackingOptions = usageTrackingOptions?.Value ?? new UsageTrackingOptions();
            _admission = new ChatSpendAdmission(
                chatSpendEstimator, spendReservationService, billingAdmissionOptions?.Value, logger);
            _costCalculationService = costCalculationService;
            _toolCostCalculationService = toolCostCalculationService;
            // Default to External so an unwired construction sanitizes rather than leaks.
            _providerErrorTranslator = providerErrorTranslator
                ?? new ProviderErrorTranslator(new ConduitLLM.Core.Configuration.CustomerErrorOptions());
        }

        /// <summary>
        /// Creates a chat handler over scalar function configuration reads while
        /// preserving the public repository constructor and its optional defaults.
        /// </summary>
        public static ChatEndpoints CreateWithRuntimePersistence(
            Conduit conduit,
            ILogger<ChatEndpoints> logger,
            ConduitLLM.Configuration.Interfaces.IModelProviderMappingReader modelMappingService,
            JsonSerializerOptions jsonSerializerOptions,
            IEventPublisher eventPublisher,
            ConduitLLM.Configuration.Interfaces.IGlobalSettingsCacheService globalSettingsCacheService,
            ConduitLLM.Core.Interfaces.IUsageEstimationService usageEstimationService,
            ConduitLLM.Persistence.Interfaces.IFunctionExecutionConfigurationStore configurationStore,
            IOptions<UsageTrackingOptions>? usageTrackingOptions = null,
            IChatSpendEstimator? chatSpendEstimator = null,
            ISpendReservationService? spendReservationService = null,
            IOptions<BillingAdmissionOptions>? billingAdmissionOptions = null,
            IHttpContextAccessor? httpContextAccessor = null,
            ConduitLLM.Core.Interfaces.IProviderErrorTranslator? providerErrorTranslator = null,
            ConduitLLM.Core.Interfaces.ICostCalculationService? costCalculationService = null,
            ConduitLLM.Gateway.Services.IToolCostCalculationService? toolCostCalculationService = null) =>
            new(conduit, logger, modelMappingService, jsonSerializerOptions, eventPublisher,
                globalSettingsCacheService, usageEstimationService, configurationStore, usageTrackingOptions,
                chatSpendEstimator, spendReservationService, billingAdmissionOptions, httpContextAccessor,
                providerErrorTranslator, costCalculationService, toolCostCalculationService);

        private ChatEndpoints(
            Conduit conduit,
            ILogger<ChatEndpoints> logger,
            ConduitLLM.Configuration.Interfaces.IModelProviderMappingReader modelMappingService,
            JsonSerializerOptions jsonSerializerOptions,
            IEventPublisher eventPublisher,
            ConduitLLM.Configuration.Interfaces.IGlobalSettingsCacheService globalSettingsCacheService,
            ConduitLLM.Core.Interfaces.IUsageEstimationService usageEstimationService,
            ConduitLLM.Persistence.Interfaces.IFunctionExecutionConfigurationStore configurationStore,
            IOptions<UsageTrackingOptions>? usageTrackingOptions,
            IChatSpendEstimator? chatSpendEstimator,
            ISpendReservationService? spendReservationService,
            IOptions<BillingAdmissionOptions>? billingAdmissionOptions,
            IHttpContextAccessor? httpContextAccessor,
            ConduitLLM.Core.Interfaces.IProviderErrorTranslator? providerErrorTranslator,
            ConduitLLM.Core.Interfaces.ICostCalculationService? costCalculationService,
            ConduitLLM.Gateway.Services.IToolCostCalculationService? toolCostCalculationService)
            : this(conduit, logger, modelMappingService, jsonSerializerOptions, eventPublisher,
                globalSettingsCacheService, usageEstimationService, functionConfigRepository: null,
                usageTrackingOptions, chatSpendEstimator, spendReservationService, billingAdmissionOptions,
                httpContextAccessor, providerErrorTranslator, costCalculationService, toolCostCalculationService)
        {
            _functionConfigurations = configurationStore ?? throw new ArgumentNullException(nameof(configurationStore));
        }

        /// <summary>
        /// Creates a chat completion.
        /// </summary>
        public async Task<IResult> CreateChatCompletion(
            ChatCompletionRequest request,
            CancellationToken cancellationToken = default)
        {
            using var activity = GatewayRequestMetrics.StartChatCompletionActivity(
                request.Model, request.Stream == true);
            var operationStopwatch = Stopwatch.StartNew();

            _logger.LogInformation("Received /v1/chat/completions request");

            HttpContext.Items["IsStreamingRequest"] = request.Stream == true;

            ApplySessionAffinity(request);

            try
            {
                await ChatProviderRouting.PopulateAliasAsync(HttpContext, _modelMappingService, request.Model, activity);
            }
            catch (Exception ex) when (ex is ArgumentException || ChatProviderRouting.IsLookupFailure(ex))
            {
                // Both the alias and the lookup exception can contain request data.
                _logger.LogWarning("Provisional provider lookup failed ({FailureType})", ex.GetType().Name);
            }

            var modalitySummary = ConduitLLM.Core.Utilities.MultimodalContentInspector.Inspect(request.Messages);
            _logger.LogDebug(
                "Chat input modalities: text={TextParts}, images={ImageParts}, files={FileParts}, audio={AudioParts}, videos={VideoParts}, remote={RemoteParts}, inline={InlineParts}, provider_file_ids={ProviderFileIds}",
                modalitySummary.TextParts,
                modalitySummary.ImageParts,
                modalitySummary.FileParts,
                modalitySummary.AudioParts,
                modalitySummary.VideoParts,
                modalitySummary.RemoteParts,
                modalitySummary.InlineParts,
                modalitySummary.ProviderFileIdParts);

            if (request.FunctionConfigurationIds != null && request.FunctionConfigurationIds.Count > 0)
            {
                var validationError = await ValidateFunctionCallRequestAsync(request, cancellationToken);
                if (validationError != null)
                    return validationError;
            }

            await ApplyAgenticDefaultsAsync(request);
            var previousRouteObserver = request.ProviderRouteSelected;

            try
            {
                var virtualKeyId = CurrentVirtualKeyId;
                var accountingContext = HttpContext.GetOrCreateRequestAccountingContext();
                accountingContext.SetOperation(RequestOperation.ChatCompletion, virtualKeyId, request.Model);
                Response.Headers["x-request-id"] = accountingContext.BillingRequestId;

                var admissionError = await _admission.ReserveAsync(
                    request,
                    virtualKeyId,
                    accountingContext,
                    cancellationToken,
                    HttpContext.Features.Get<SubscriptionTierPolicy>());
                if (admissionError is { } failure)
                {
                    return GatewayResults.SpendAdmissionError(failure);
                }

                request.ProviderRouteSelected += accountingContext.RecordProviderRoute;
                if (request.Stream != true)
                {
                    return await HandleNonStreamingRequestAsync(request, virtualKeyId, operationStopwatch, cancellationToken);
                }
                else
                {
                    await HandleStreamingRequestAsync(request, virtualKeyId, operationStopwatch, cancellationToken);
                    return Results.Empty;
                }
            }
            catch (ChatInvocationAdmissionException ex)
            {
                return GatewayResults.SpendAdmissionError(ex.Failure);
            }
            catch (LLMCommunicationException ex)
            {
                var error = MapProviderCommunicationError(ex.StatusCode);
                activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                activity?.SetTag("error.type", ex.GetType().Name);
                activity?.SetTag("http.response.status_code", error.StatusCode);
                activity?.SetTag("provider.http_status_code", ex.StatusCode is null ? null : (int)ex.StatusCode.Value);

                var level = error.StatusCode >= StatusCodes.Status500InternalServerError ? LogLevel.Error : LogLevel.Warning;
                _logger.Log(level,
                    "Chat provider request failed with {ErrorCode}, upstream status {UpstreamStatus} mapped to HTTP {StatusCode}",
                    error.Code, ex.StatusCode, error.StatusCode);

                GatewayOpsMetrics.RecordLlmOperation(
                    "chat_completion",
                    request.Model,
                    error.MetricOutcome,
                    operationStopwatch.Elapsed.TotalSeconds);
                var customerError = _providerErrorTranslator.Translate(ex);
                return OpenAIError(
                    error.StatusCode,
                    customerError.Message,
                    error.Code,
                    error.Type,
                    metadata: BuildProviderErrorMetadata(
                        TryExtractFileAnnotationMetadata(ex.ResponseBody), customerError.Detail));
            }
            catch (Exception ex)
            {
                // Observe, then rethrow — OpenAIErrorMiddleware maps exceptions to proper HTTP responses
                // via ExceptionToResponseMapper. Returning a 500 here instead turned model-routing client
                // errors (unknown alias, disabled mapping/provider) into 500s and leaked ex.Message (#1191).
                activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                activity?.SetTag("error.type", ex.GetType().Name);
                GatewayOpsMetrics.RecordLlmOperation("chat_completion", request.Model, "error", operationStopwatch.Elapsed.TotalSeconds);
                throw;
            }
            finally
            {
                request.ProviderRouteSelected = previousRouteObserver;
            }
        }

        internal static ProviderCommunicationError MapProviderCommunicationError(HttpStatusCode? upstreamStatus)
        {
            // The status table is shared with OpenAIErrorMiddleware via ExceptionToResponseMapper,
            // so chat and non-chat routes report identical statuses for the same provider failure.
            var mapping = ConduitLLM.Core.Exceptions.ExceptionToResponseMapper
                .MapProviderCommunicationStatus(upstreamStatus, string.Empty);
            var metricOutcome = mapping.ErrorCode switch
            {
                "rate_limit_exceeded" => "rate_limited",
                "provider_timeout" or "provider_unavailable" or "provider_bad_gateway" => "provider_unavailable",
                "provider_request_error" => "provider_rejected",
                _ => "provider_error"
            };
            return new(mapping.StatusCode, mapping.ErrorCode, mapping.OpenAIErrorType, metricOutcome);
        }

        internal readonly record struct ProviderCommunicationError(
            int StatusCode,
            string Code,
            string Type,
            string MetricOutcome);

        /// <summary>
        /// Merges file-annotation metadata mined from the provider body with the
        /// customer-mode <c>provider_error</c> detail (Internal mode only) into one
        /// <c>error.metadata</c> element.
        /// </summary>
        internal static JsonElement? BuildProviderErrorMetadata(
            JsonElement? fileAnnotationMetadata,
            ConduitLLM.Core.Interfaces.ProviderErrorDetail? providerErrorDetail)
        {
            if (providerErrorDetail is null)
            {
                return fileAnnotationMetadata;
            }

            var combined = new Dictionary<string, JsonElement>
            {
                ["provider_error"] = JsonSerializer.SerializeToElement(
                    providerErrorDetail,
                    ConduitLLM.Core.Serialization.CoreHttpJsonContext.Default.ProviderErrorDetail)
            };

            if (fileAnnotationMetadata is { } annotations &&
                annotations.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in annotations.EnumerateObject())
                {
                    combined[property.Name] = property.Value.Clone();
                }
            }

            return JsonSerializer.SerializeToElement(
                combined,
                ConduitLLM.Core.Serialization.CoreHttpJsonContext.Default.DictionaryStringJsonElement);
        }

        internal static JsonElement? TryExtractFileAnnotationMetadata(string? responseBody)
        {
            if (string.IsNullOrWhiteSpace(responseBody))
                return null;

            try
            {
                using var document = JsonDocument.Parse(responseBody);
                if (!document.RootElement.TryGetProperty("error", out var error) ||
                    !error.TryGetProperty("metadata", out var metadata) ||
                    !metadata.TryGetProperty("file_annotations", out var annotations) ||
                    annotations.ValueKind != JsonValueKind.Array)
                {
                    return null;
                }

                return JsonSerializer.SerializeToElement(
                    new Dictionary<string, JsonElement>
                    {
                        ["file_annotations"] = annotations.Clone()
                    },
                    ConduitLLM.Core.Serialization.CoreHttpJsonContext.Default.DictionaryStringJsonElement);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private void ApplySessionAffinity(ChatCompletionRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.SessionId) &&
                Request.Headers.TryGetValue("X-Conduit-Session-Id", out var headerSession))
            {
                request.SessionId = headerSession.FirstOrDefault();
            }

            if (request.SessionId?.Length > 256)
                throw new ArgumentException("session_id must not exceed 256 characters.", nameof(request.SessionId));

            var virtualKeyHash = HttpContext.Features.Get<HttpRateLimitContext>()?.KeyHash;
            if (string.IsNullOrWhiteSpace(virtualKeyHash)) return;

            var affinitySource = request.SessionId;
            if (string.IsNullOrWhiteSpace(affinitySource))
            {
                var firstSystem = request.Messages.FirstOrDefault(message =>
                    message.Role.Equals("system", StringComparison.OrdinalIgnoreCase) ||
                    message.Role.Equals("developer", StringComparison.OrdinalIgnoreCase));
                var firstUser = request.Messages.FirstOrDefault(message =>
                    message.Role.Equals("user", StringComparison.OrdinalIgnoreCase));
                affinitySource = JsonSerializer.Serialize(
                    new[] { firstSystem?.Content, firstUser?.Content },
                    ConduitLLM.Core.Serialization.CoreHttpJsonContext.Default.ObjectArray);
            }

            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(virtualKeyHash));
            request.RoutingAffinityKey = Convert.ToHexString(
                hmac.ComputeHash(Encoding.UTF8.GetBytes(affinitySource ?? string.Empty))).ToLowerInvariant();
        }

        private async Task ApplyAgenticDefaultsAsync(ChatCompletionRequest request)
        {
            if (!request.MaxAgenticIterations.HasValue)
            {
                request.MaxAgenticIterations = await _globalSettingsCacheService.GetMaxAgenticIterationsAsync();
            }
            if (!request.EnableAgenticMode.HasValue)
            {
                request.EnableAgenticMode = await _globalSettingsCacheService.GetDefaultAgenticModeEnabledAsync();
            }
        }

        private sealed class ChatInvocationAdmissionException(SpendAdmissionFailure failure) : Exception
        {
            public SpendAdmissionFailure Failure { get; } = failure;
        }
    }
}
