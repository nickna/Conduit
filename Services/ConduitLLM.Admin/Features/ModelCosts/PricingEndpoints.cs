using ConduitLLM.Core.OpenApi;
using System.Text.Json;
using ConduitLLM.Admin.Auditing;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Core.Models.Pricing;
using ConduitLLM.Core.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Prometheus;
using ConduitLLM.Admin.DTOs;

namespace ConduitLLM.Admin.Endpoints
{
    /// <summary>
    /// Controller for managing pricing rules validation, simulation, and audit
    /// </summary>
    public partial class PricingEndpoints
    {
        private readonly IPricingRulesValidator _pricingValidator;
        private readonly IPricingRulesEvaluator _pricingEvaluator;
        private readonly IPricingAuditService _pricingAuditService;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly ILogger<PricingEndpoints> _logger;

        // Metrics for pricing API operations
        private static readonly Counter PricingValidations = Prometheus.Metrics
            .CreateCounter("conduit_admin_pricing_validations_total", "Total pricing validations",
                new CounterConfiguration
                {
                    LabelNames = new[] { "status" }
                });

        private static readonly Counter PricingSimulations = Prometheus.Metrics
            .CreateCounter("conduit_admin_pricing_simulations_total", "Total pricing simulations",
                new CounterConfiguration
                {
                    LabelNames = new[] { "status" }
                });

        private static readonly Histogram PricingOperationDuration = Prometheus.Metrics
            .CreateHistogram("conduit_admin_pricing_operation_duration_seconds", "Pricing operation duration",
                new HistogramConfiguration
                {
                    LabelNames = new[] { "operation" },
                    Buckets = Histogram.ExponentialBuckets(0.001, 2, 10) // 1ms to ~1s
                });

        private static readonly JsonSerializerOptions CaseInsensitiveJsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        /// <summary>
        /// Initializes the Pricing endpoint handler.
        /// </summary>
        public PricingEndpoints(
            IPricingRulesValidator pricingValidator,
            IPricingRulesEvaluator pricingEvaluator,
            IPricingAuditService pricingAuditService,
            IHttpContextAccessor httpContextAccessor,
            ILogger<PricingEndpoints> logger)
        {
            _pricingValidator = pricingValidator ?? throw new ArgumentNullException(nameof(pricingValidator));
            _pricingEvaluator = pricingEvaluator ?? throw new ArgumentNullException(nameof(pricingEvaluator));
            _pricingAuditService = pricingAuditService ?? throw new ArgumentNullException(nameof(pricingAuditService));
            _httpContextAccessor = httpContextAccessor;
            _logger = logger;
        }

        public static IEndpointRouteBuilder MapPricingEndpoints(IEndpointRouteBuilder app)
        {
            var group = app.MapGroup("/v1/admin/pricing-tools").RequireAuthorization("MasterKeyPolicy").AddEndpointFilter<OperationLoggingEndpointFilter>().WithTags("Pricing");
            group.MapGet("/types", ([FromServices] PricingEndpoints e) => e.GetPricingTypes()).WithName("Pricing_GetTypes")
                .WithSummary("Get available pricing types").ProducesInMemoryPage<PricingTypeInfo>();
            group.MapGet("/operators", ([FromServices] PricingEndpoints e) => e.GetConditionOperators()).WithName("Pricing_GetOperators")
                .WithSummary("Get available condition operators").ProducesInMemoryPage<OperatorInfo>();
            group.MapGet("/template", ([FromServices] PricingEndpoints e, string? pricingType = "per_second") => e.GetPricingTemplate(pricingType)).WithName("Pricing_GetTemplate")
                .WithParameterDescription("pricingType", "Filter audit records by pricing type.")
                .WithSummary("Get pricing configuration template")
                .WithParameterDescription("pricingType", "The pricing type to get template for").Produces<PricingRulesConfig>();
            group.MapPost("/validate", ([FromServices] PricingEndpoints e, PricingValidationRequest request) => e.ValidatePricingConfiguration(request)).WithName("Pricing_Validate")
                .WithSummary("Validate pricing configuration JSON").Produces<PricingValidationResponse>().Produces(StatusCodes.Status400BadRequest);
            group.MapPost("/simulate", ([FromServices] PricingEndpoints e, PricingSimulationRequest request) => e.SimulatePricing(request)).WithName("Pricing_Simulate")
                .WithSummary("Simulate pricing calculation with test parameters").Produces<PricingSimulationResponse>().Produces(StatusCodes.Status400BadRequest);
            group.MapGet("/audit/events", ([FromServices] PricingEndpoints e, DateTime from, DateTime to, int? virtualKeyId = null, string? modelId = null, string? pricingType = null, int page = 1, int pageSize = 50) =>
                e.QueryPricingAuditEvents(new PricingAuditQueryRequest
                {
                    From = from,
                    To = to,
                    VirtualKeyId = virtualKeyId,
                    ModelId = modelId,
                    PricingType = pricingType,
                    PageNumber = page,
                    PageSize = pageSize
                })).WithName("Pricing_QueryAudit")
                    .WithParameterDescription("pricingType", "Filter audit records by pricing type.")
                    .WithSummary("Query pricing audit events")
                    .WithParameterDescription("from", "Start of the reporting interval in UTC.")
                    .WithParameterDescription("to", "End of the reporting interval in UTC.")
                    .WithParameterDescription("virtualKeyId", "Identifier of the virtual key.")
                    .WithParameterDescription("modelId", "Identifier of the model.")
                    .WithParameterDescription("page", "Page number, starting at 1.")
                    .WithParameterDescription("pageSize", "Number of records per page; values are normalized to the supported pagination range.").Produces<PagedResult<PricingAuditEventDto>>().Produces(StatusCodes.Status400BadRequest);
            group.MapGet("/audit/summary", ([FromServices] PricingEndpoints e, DateTime? from = null, DateTime? to = null) => e.GetPricingAuditSummary(from ?? default, to ?? default)).WithName("Pricing_GetAuditSummary")
                .WithSummary("Get pricing audit summary")
                .WithParameterDescription("from", "Start of the reporting interval in UTC.")
                .WithParameterDescription("to", "End of the reporting interval in UTC.").Produces<PricingAuditSummary>().Produces(StatusCodes.Status400BadRequest);
            group.MapGet("/audit/request/{requestId}", ([FromServices] PricingEndpoints e, string requestId) => e.GetPricingAuditByRequestId(requestId)).WithName("Pricing_GetAuditByRequestId")
                .WithParameterDescription("requestId", "Request identifier used to correlate pricing audit records.")
                .WithSummary("Get pricing audit events by request ID").ProducesInMemoryPage<PricingAuditEventDto>().Produces(StatusCodes.Status404NotFound);
            return app;
        }

        /// <summary>
        /// Attempts to deserialize a JSON string into a pricing configuration object.
        /// Returns true if successful, false if the JSON is invalid or null.
        /// </summary>
        /// <typeparam name="T">The type to deserialize to</typeparam>
        /// <param name="json">The JSON string to deserialize</param>
        /// <param name="config">The deserialized configuration, or null on failure</param>
        /// <param name="errorMessage">The error message if deserialization fails, or null on success</param>
        /// <returns>True if deserialization succeeded and result is non-null</returns>
        private static bool TryDeserializePricingConfig<T>(string json, out T? config, out string? errorMessage) where T : class
        {
            config = null;
            errorMessage = null;

            try
            {
                config = AdminJson.Deserialize<T>(json, CaseInsensitiveJsonOptions);
            }
            catch (JsonException ex)
            {
                errorMessage = $"Invalid JSON format: {ex.Message}";
                return false;
            }

            if (config == null)
            {
                errorMessage = "Configuration could not be parsed";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Get available pricing types
        /// </summary>
        /// <returns>List of pricing types with descriptions</returns>
        public IResult GetPricingTypes() =>
            Results.Ok(PricingRuleTemplates.SupportedTypes.Select(type => new PricingTypeInfo
            {
                Type = type.Type,
                Description = type.Description,
                Example = type.Example
            }).ToArray());

        // PricingRulesEvaluator matches every condition by equality. Keys are literal parameter names.
        public IResult GetConditionOperators() => Results.Ok(new[]
        {
            new OperatorInfo { Operator = "eq", Description = "Equals", Example = """{"resolution":"1080p"}""" }
        });

        /// <summary>
        /// Get pricing configuration template
        /// </summary>
        /// <param name="pricingType">The pricing type to get template for</param>
        /// <returns>JSON template for the pricing configuration</returns>
        public IResult GetPricingTemplate(string? pricingType = "per_second")
        {
            return Results.Ok(PricingRuleTemplates.Create(pricingType));
        }

        private void LogAdminAudit(string operation, string entityType, object? entityId = null, string? detail = null) => AdminAudit.Log(_httpContextAccessor.HttpContext!, _logger, operation, entityType, entityId, detail);
    }
}
