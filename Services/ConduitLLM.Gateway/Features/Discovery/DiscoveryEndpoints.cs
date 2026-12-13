using ConduitLLM.Core.Caching;
using System.Text.Json;
using ConduitLLM.Gateway.Serialization;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Services;
using ConduitLLM.Core.OpenApi;
using ConduitLLM.Configuration.DTOs;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using ConduitLLM.Gateway.DTOs;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Functions.Utilities;
using ConduitLLM.Functions.DTOs;
using ConduitLLM.Functions.Enums;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;
#if !CONDUIT_NATIVE_AOT
using ConduitLLM.Configuration.Repositories;
#endif
using GatewayDiscoveredModelDto = ConduitLLM.Configuration.DTOs.DiscoveredModelDto;

namespace ConduitLLM.Gateway.Endpoints
{
    /// <summary>
    /// Endpoints for discovering model capabilities and provider features.
    /// Provides runtime discovery for virtual key holders to understand available models and their capabilities.
    /// </summary>
    public class DiscoveryEndpoints : GatewayEndpointHandlerBase
    {
        internal static void MapRoutes(IEndpointRouteBuilder app)
        {
            var discovery = app.MapGroup("/v1/conduit/discovery")
                .RequireAuthorization("VirtualKeyAuthentication")
                .AddEndpointFilter<OperationLoggingEndpointFilter>()
                .WithTags("Discovery");

#if CONDUIT_NATIVE_AOT
            discovery.MapGet("/models", (string? capability) => GatewayResults.OpenAIError(
                    StatusCodes.Status501NotImplemented,
                    "Model catalog discovery is not supported by the native-aot runtime profile.",
                    "not_implemented"))
#else
            discovery.MapGet("/models",
                ([FromServices] DiscoveryEndpoints endpoints, string? capability) =>
                    endpoints.GetModels(capability))
#endif
                .WithName("Discovery_GetModels")
                .WithSummary("Gets all discovered models and their capabilities for authenticated virtual keys.")
                .WithParameterDescription("capability", "Optional capability filter (e.g., \"video_generation\", \"vision\")")
                .Produces<DiscoveryModelsResponse>();

            discovery.MapGet("/capabilities",
                ([FromServices] DiscoveryEndpoints endpoints) =>
                    endpoints.GetCapabilities())
                .WithName("Discovery_GetCapabilities")
                .WithSummary("Gets all available capabilities in the system.")
                .Produces<DiscoveryCapabilitiesResponse>();

#if CONDUIT_NATIVE_AOT
            discovery.MapGet("/models/{model}/parameters", (string model) => GatewayResults.OpenAIError(
                    StatusCodes.Status501NotImplemented,
                    "Model catalog discovery is not supported by the native-aot runtime profile.",
                    "not_implemented"))
#else
            discovery.MapGet("/models/{model}/parameters",
                ([FromServices] DiscoveryEndpoints endpoints, string model) =>
                    endpoints.GetModelParameters(model))
#endif
                .WithName("Discovery_GetModelParameters")
                .WithSummary("Gets UI parameters for a specific model to enable dynamic UI generation.")
                .WithParameterDescription("model", "The model alias or identifier to get parameters for")
                .Produces<ModelParametersResponse>()
                .Produces<OpenAIErrorResponse>(404);

            discovery.MapGet("/functions",
                ([FromServices] DiscoveryEndpoints endpoints, string? purpose, string? providerType) =>
                    endpoints.GetFunctions(purpose, providerType))
                .WithName("Discovery_GetFunctions")
                .WithSummary("Gets all available function configurations for authenticated virtual keys.")
                .WithParameterDescription("purpose", "Optional purpose filter (e.g., \"Search\", \"Answer\", \"RAG\")")
                .WithParameterDescription("providerType", "Optional provider type filter (e.g., \"Exa\", \"Perplexity\")")
                .Produces<FunctionDiscoveryResponse>();

            discovery.MapGet("/functions/{functionConfigurationId}/parameters",
                ([FromServices] DiscoveryEndpoints endpoints, int functionConfigurationId) =>
                    endpoints.GetFunctionParameters(functionConfigurationId))
                .WithName("Discovery_GetFunctionParameters")
                .WithSummary("Get the parameter schema for a function configuration")
                .WithDescription("Use the schema to generate input controls for function execution.")
                .WithParameterDescription("functionConfigurationId", "The function configuration ID")
                .Produces<FunctionParametersResponseDto>()
                .Produces<OpenAIErrorResponse>(404);
        }

        private readonly IDbContextFactory<ConduitDbContext> _dbContextFactory;
        private readonly IModelCapabilityService _modelCapabilityService;
        private readonly IVirtualKeyRuntimeService _virtualKeyService;
        private readonly IDiscoveryCacheService _discoveryCacheService;
        private readonly JsonSerializerOptions _wireJsonOptions;
        private readonly DiscoveryCacheOptions _discoveryOptions;
        private readonly TimeProvider _clock;
        private readonly IFunctionDiscoveryRuntimeStore? _functionDiscoveryStore;

        /// <summary>
        /// Initializes the Discovery endpoint handler.
        /// </summary>
        public DiscoveryEndpoints(
            IDbContextFactory<ConduitDbContext> dbContextFactory,
            IModelCapabilityService modelCapabilityService,
            IVirtualKeyRuntimeService virtualKeyService,
            IDiscoveryCacheService discoveryCacheService,
            JsonSerializerOptions wireJsonOptions,
            IOptions<DiscoveryCacheOptions> discoveryOptions,
            IHttpContextAccessor httpContextAccessor,
            ILogger<DiscoveryEndpoints> logger, TimeProvider? clock = null)
            : base(null, httpContextAccessor, logger)
        {
            _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
            _modelCapabilityService = modelCapabilityService ?? throw new ArgumentNullException(nameof(modelCapabilityService));
            _virtualKeyService = virtualKeyService ?? throw new ArgumentNullException(nameof(virtualKeyService));
            _discoveryCacheService = discoveryCacheService ?? throw new ArgumentNullException(nameof(discoveryCacheService));
            _clock = clock ?? TimeProvider.System;
            _wireJsonOptions = wireJsonOptions ?? throw new ArgumentNullException(nameof(wireJsonOptions));
            _discoveryOptions = (discoveryOptions ?? throw new ArgumentNullException(nameof(discoveryOptions))).Value;
#if !CONDUIT_NATIVE_AOT
            _functionDiscoveryStore = new EfFunctionDiscoveryRuntimeStore(_dbContextFactory);
#endif
        }

        /// <summary>Initializes discovery with the selected function persistence backend.</summary>
        public DiscoveryEndpoints(
            IFunctionDiscoveryRuntimeStore functionDiscoveryStore,
            IDbContextFactory<ConduitDbContext> dbContextFactory,
            IModelCapabilityService modelCapabilityService,
            IVirtualKeyRuntimeService virtualKeyService,
            IDiscoveryCacheService discoveryCacheService,
            JsonSerializerOptions wireJsonOptions,
            IOptions<DiscoveryCacheOptions> discoveryOptions,
            IHttpContextAccessor httpContextAccessor,
            ILogger<DiscoveryEndpoints> logger, TimeProvider? clock = null)
            : this(dbContextFactory, modelCapabilityService, virtualKeyService, discoveryCacheService,
                wireJsonOptions, discoveryOptions, httpContextAccessor, logger, clock)
        {
            _functionDiscoveryStore = functionDiscoveryStore ?? throw new ArgumentNullException(nameof(functionDiscoveryStore));
        }

        private IFunctionDiscoveryRuntimeStore FunctionDiscoveryStore => _functionDiscoveryStore
            ?? throw new InvalidOperationException("Native function discovery requires its runtime persistence store.");

        /// <summary>
        /// Discovery is authentication-protected but not balance-protected. A valid key may
        /// inspect capabilities even when its group has no remaining balance.
        /// </summary>
        private sealed record DiscoveryAccess(VirtualKey? Key, IResult? Failure);

        private async Task<DiscoveryAccess> ValidateDiscoveryAccessAsync()
        {
            var virtualKeyValue = HttpContext.User.FindFirst("VirtualKey")?.Value;
            if (string.IsNullOrEmpty(virtualKeyValue))
            {
                return new DiscoveryAccess(null, OpenAIError(
                    StatusCodes.Status401Unauthorized,
                    "Virtual key not found",
                    VirtualKeyValidationFailureCodes.MissingKey,
                    "authentication_error"));
            }

            var validation = await _virtualKeyService.ValidateVirtualKeyForAuthenticationAsync(virtualKeyValue);
            if (validation.IsValid && validation.Key is not null)
            {
                return new DiscoveryAccess(validation.Key, null);
            }

            return new DiscoveryAccess(null, OpenAIError(
                validation.HttpStatusCode,
                validation.Reason ?? "Virtual key validation failed.",
                validation.FailureCode ?? VirtualKeyValidationFailureCodes.ValidationError,
                GatewayResults.OpenAIErrorTypeFor(validation.HttpStatusCode)));
        }

        /// <summary>
        /// Gets all discovered models and their capabilities for authenticated virtual keys.
        /// </summary>
        /// <param name="capability">Optional capability filter (e.g., "video_generation", "vision")</param>
        /// <returns>List of models with their capabilities.</returns>
        public async Task<IResult> GetModels(string? capability = null)
        {
            var access = await ValidateDiscoveryAccessAsync();
            if (access.Failure is { } accessFailure)
            {
                return accessFailure;
            }

            // Build cache key based on capability filter; pricing-bearing payloads are
            // cached under a distinct key so toggling ExposePricing never serves the
            // wrong shape from a stale entry.
            var exposePricing = _discoveryOptions.ExposePricing;
            var cacheKey = DiscoveryCacheKeys.Build(capability, includePricing: exposePricing);

            var result = await _discoveryCacheService.GetOrLoadAsync(cacheKey, token =>
                DiscoveryCacheLoader.LoadAsync(_dbContextFactory, capability, exposePricing, _wireJsonOptions, Logger, token, _clock),
                HttpContext.RequestAborted);
            var models = result.Data.Select(element => element.Deserialize(
                    GatewayJsonTypeInfo.Require<GatewayDiscoveredModelDto>(_wireJsonOptions)))
                .Where(model => model is not null).Cast<GatewayDiscoveredModelDto>().ToList();
            return Ok(new DiscoveryModelsResponse(models, models.Count));
        }

        /// <summary>
        /// Gets all available capabilities in the system.
        /// </summary>
        /// <returns>List of all available capabilities.</returns>
        public async Task<IResult> GetCapabilities()
        {
            await Task.CompletedTask;

            // Return all known capabilities
            var capabilities = new[]
            {
                "chat",
                "chat_stream",
                "vision",
                "video_generation",
                "image_generation",
                "embeddings",
                "speech_to_text",
                "text_to_speech",
                "rerank",
                "function_calling",
                "tool_use"
                // "json_mode" is intentionally not advertised: per-model JSON-mode
                // support is not tracked, so filtering by it could never match
            };

            return Ok(new DiscoveryCapabilitiesResponse(capabilities));
        }

        /// <summary>
        /// Gets UI parameters for a specific model to enable dynamic UI generation.
        /// </summary>
        /// <param name="model">The model alias or identifier to get parameters for</param>
        /// <returns>JSON object containing UI parameter definitions for the model.</returns>
        public async Task<IResult> GetModelParameters(string model)
        {
            var access = await ValidateDiscoveryAccessAsync();
            if (access.Failure is { } accessFailure)
            {
                return accessFailure;
            }

            using var context = await _dbContextFactory.CreateDbContextAsync();

            // Find the model mapping by alias
            var modelMapping = await context.ModelProviderMappings
                .Include(m => m.ModelProviderTypeAssociation)
                    .ThenInclude(mpta => mpta.Model)
                        .ThenInclude(m => m!.Series)
                .AsNoTracking()
                .Where(m => m.ModelAlias == model && m.IsEnabled)
                .FirstOrDefaultAsync();

            if (modelMapping == null)
            {
                // Try to find by Model.Id if the input is numeric
                if (int.TryParse(model, out var modelId))
                {
                    modelMapping = await context.ModelProviderMappings
                        .Include(m => m.ModelProviderTypeAssociation)
                            .ThenInclude(mpta => mpta.Model)
                                .ThenInclude(m => m!.Series)
                        .AsNoTracking()
                        .Where(m => m.ModelProviderTypeAssociation != null && m.ModelProviderTypeAssociation.ModelId == modelId && m.IsEnabled)
                        .FirstOrDefaultAsync();
                }
            }

            if (modelMapping?.ModelProviderTypeAssociation?.Model == null)
            {
                return OpenAIError(404, $"Model '{model}' not found or has no parameter information", "model_not_found");
            }

            // Parse the Parameters JSON - check model-specific parameters first, then fall back to series
            JsonElement? parameters = null;
            var parametersJson = modelMapping.ModelProviderTypeAssociation.Model.ModelParameters
                ?? modelMapping.ModelProviderTypeAssociation.Model.Series?.Parameters;

            if (!string.IsNullOrEmpty(parametersJson))
            {
                try
                {
                    parameters = JsonDocument.Parse(parametersJson).RootElement.Clone();
                }
                catch (Exception ex)
                {
                    Logger.LogWarning(ex, "Failed to parse parameters for model {Model}", LoggingSanitizer.S(model));
                    parameters = EmptyJsonObject();
                }
            }

            return Ok(new ModelParametersResponse(
                modelMapping.ModelProviderTypeAssociation.ModelId,
                modelMapping.ModelAlias,
                modelMapping.ModelProviderTypeAssociation.Model.Series?.Name ?? string.Empty,
                parameters ?? EmptyJsonObject()));
        }

        /// <summary>
        /// Gets all available function configurations for authenticated virtual keys.
        /// </summary>
        /// <param name="purpose">Optional purpose filter (e.g., "Search", "Answer", "RAG")</param>
        /// <param name="providerType">Optional provider type filter (e.g., "Exa", "Perplexity")</param>
        /// <returns>List of available function configurations</returns>
        public async Task<IResult> GetFunctions(
            string? purpose = null,
            string? providerType = null)
        {
            var access = await ValidateDiscoveryAccessAsync();
            if (access.Failure is { } accessFailure)
            {
                return accessFailure;
            }

            var key = access.Key!;
            if (!VirtualKeyFunctionAccess.TryParse(
                    key.AllowedFunctionConfigurationIds,
                    out var allowedFunctionIds))
            {
                Logger.LogWarning(
                    "Virtual key {VirtualKeyId} has a malformed function entitlement; discovery is denied",
                    key.Id);
                allowedFunctionIds.Clear();
            }

            // Entitlements are part of the cache identity so adding or revoking access cannot serve
            // another allowlist's catalog.
            var entitlementKey = allowedFunctionIds.Count == 0
                ? "none"
                : string.Join('-', allowedFunctionIds.Order());
            var cacheKey = $"functions_discovery_v5_{entitlementKey}_{purpose ?? "all"}_{providerType ?? "all"}";

            var value = await _discoveryCacheService.GetOrLoadAsync(cacheKey,
                token => LoadFunctionCatalogAsync(purpose, providerType, allowedFunctionIds, token),
                HttpContext.RequestAborted);
            return Ok(value.Data[0]);
        }

        private async Task<DiscoveryModelsResult> LoadFunctionCatalogAsync(string? purpose, string? providerType,
            IReadOnlySet<int> allowedFunctionIds,
            CancellationToken token)
        {
            FunctionPurpose? purposeFilter = Enum.TryParse<FunctionPurpose>(purpose, true, out var parsedPurpose)
                ? parsedPurpose : null;
            FunctionProviderType? providerFilter = Enum.TryParse<FunctionProviderType>(providerType, true, out var parsedProvider)
                ? parsedProvider : null;
            var configurations = await FunctionDiscoveryStore.ListEnabledAsync(purposeFilter, providerFilter, token);
            configurations = configurations.Where(configuration =>
                allowedFunctionIds.Contains(configuration.Id)).ToList();

            var result = new ConduitLLM.Functions.DTOs.FunctionDiscoveryResponse
            {
                Functions = configurations.Select(fc => new ConduitLLM.Functions.DTOs.FunctionDiscoveryDto
                {
                    Id = fc.Id,
                    ConfigurationName = fc.ConfigurationName,
                    ProviderType = fc.ProviderType.ToString(),
                    Purpose = fc.Purpose.ToString(),
                    Description = fc.Description,
                    DefaultExecutionMode = fc.DefaultExecutionMode.ToString(),
                    IsEnabled = fc.IsEnabled,
                    TimeoutSeconds = fc.TimeoutSeconds,
                    ParameterSchema = StructuredJson.ParseObject(fc.ParameterSchema) ?? new()
                }).ToList(),
                Count = configurations.Count
            };

            // Cache the results
            var discoveryResult = new DiscoveryModelsResult
            {
                Data = new List<JsonElement>
                {
                    JsonSerializer.SerializeToElement(
                        result,
                        GatewayJsonTypeInfo.Require<FunctionDiscoveryResponse>(_wireJsonOptions))
                },
                Count = result.Count,
                CapabilityFilter = purpose
            };

            return discoveryResult;
        }

        /// <summary>
        /// Gets parameter schema for a specific function configuration.
        /// Enables dynamic UI generation for function execution.
        /// </summary>
        /// <param name="functionConfigurationId">The function configuration ID</param>
        /// <returns>JSON schema defining required and optional parameters</returns>
        public async Task<IResult> GetFunctionParameters(int functionConfigurationId)
        {
            var access = await ValidateDiscoveryAccessAsync();
            if (access.Failure is { } accessFailure)
            {
                return accessFailure;
            }

            if (!VirtualKeyFunctionAccess.TryParse(
                    access.Key!.AllowedFunctionConfigurationIds,
                    out var allowedFunctionIds) ||
                !allowedFunctionIds.Contains(functionConfigurationId))
            {
                return OpenAIError(404,
                    $"Function configuration {functionConfigurationId} not found or is disabled",
                    "not_found");
            }

            // "v4" entries use function_id and structured parameter/example objects.
            var cacheKey = $"function_parameters_v4_{functionConfigurationId}";

            try
            {
                var value = await _discoveryCacheService.GetOrLoadAsync(cacheKey,
                    token => LoadFunctionParametersAsync(functionConfigurationId, token), HttpContext.RequestAborted);
                return Ok(value.Data[0]);
            }
            catch (FunctionConfigurationNotFoundException)
            {
                return OpenAIError(404, $"Function configuration {functionConfigurationId} not found or is disabled", "not_found");
            }
        }

        private sealed class FunctionConfigurationNotFoundException : Exception;
        private async Task<DiscoveryModelsResult> LoadFunctionParametersAsync(int functionConfigurationId, CancellationToken token)
        {
            var configuration = await FunctionDiscoveryStore.GetEnabledByIdAsync(functionConfigurationId, token);

            if (configuration == null)
            {
                throw new FunctionConfigurationNotFoundException();
            }

            // Parse the parameter schema
            Dictionary<string, JsonElement> parameterSchema = new();
            Dictionary<string, JsonElement>? exampleRequest = null;

            if (!string.IsNullOrEmpty(configuration.ParameterSchema))
            {
                parameterSchema = StructuredJson.ParseObject(configuration.ParameterSchema) ?? new();
                if (parameterSchema.TryGetValue("example", out var exampleElement))
                {
                    exampleRequest = StructuredJson.ParseObject(exampleElement.GetRawText());
                }
            }

            var result = new ConduitLLM.Functions.DTOs.FunctionParametersResponseDto
            {
                FunctionId = configuration.Id,
                ConfigurationName = configuration.ConfigurationName,
                ProviderType = configuration.ProviderType.ToString(),
                Purpose = configuration.Purpose.ToString(),
                ParameterSchema = parameterSchema,
                ExampleRequest = exampleRequest
            };

            // Cache the results
            var discoveryResult = new DiscoveryModelsResult
            {
                Data = new List<JsonElement>
                {
                    JsonSerializer.SerializeToElement(
                        result,
                        GatewayJsonTypeInfo.Require<FunctionParametersResponseDto>(_wireJsonOptions))
                },
                Count = 1
            };

            return discoveryResult;
        }

        private static JsonElement EmptyJsonObject()
        {
            using var document = JsonDocument.Parse("{}");
            return document.RootElement.Clone();
        }
    }
}
