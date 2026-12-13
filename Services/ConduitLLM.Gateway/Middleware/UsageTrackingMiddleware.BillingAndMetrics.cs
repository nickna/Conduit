using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Serialization;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Gateway.Billing;
using ConduitLLM.Gateway.Constants;
using ConduitLLM.Gateway.Metrics;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Gateway.Utilities;
using ConduitLLM.Gateway.UsageTracking;
using System.Text.Json;

namespace ConduitLLM.Gateway.Middleware
{
    public partial class UsageTrackingMiddleware
    {
        private static string? GetProviderType(HttpContext context) =>
            context.Features.Get<ChatBillingRoute>() is { } route
                ? route.ProviderType?.ToString()
                : context.Items["ProviderType"]?.ToString();

        private static string GetProviderLabel(HttpContext context) => GetProviderType(context) ?? "unknown";

        private async Task<ProviderPricingEvidence> CalculateTrackedCostAsync(
            HttpContext context,
            string model,
            Usage usage,
            ICostCalculationService costCalculationService,
            IBillingAuditService billingAuditService)
        {
            // The token window was charged an estimate before the provider was called; this is
            // the first point where the real figure is known for every response shape.
            await ReconcileTokenReservationAsync(context, usage);

            var pricing = await ProviderUsagePricing.GetOrCalculateAsync(
                context, model, usage, costCalculationService);
            if (pricing.Cost is not decimal cost)
            {
                context.GetOrCreateRequestAccountingContext().MarkIndeterminate(
                    pricing.FailureReason ?? "Provider pricing is unresolved");
                _logger.LogError(
                    "BILLING ALERT: Cost calculation failed for model {Model}; preserving request for reconciliation: {Reason}",
                    model, pricing.FailureReason);
                UsageMetrics.UsageTrackingFailures.WithLabels(
                    "pricing_calculation_error", UsageExtractor.DetermineRequestType(context)).Inc();
                LogPricingAuditEvent(context, model, usage, null, pricing.FailureReason ?? "Provider pricing is unresolved",
                    Configuration.Entities.BillingAuditEventType.PricingCalculationFailed, billingAuditService);
                return pricing;
            }

            if (!string.IsNullOrEmpty(pricing.FallbackReason))
                LogPricingAuditEvent(context, model, usage, cost, pricing.FallbackReason,
                    Configuration.Entities.BillingAuditEventType.UsageEstimated, billingAuditService);
            return pricing;
        }

        private static void RecordToolPricingFailure(HttpContext context, string model, Usage usage,
            ProviderToolPricingEvidence pricing, IBillingAuditService billingAuditService)
        {
            var reason = pricing.FailureReason ?? "Provider-hosted tool pricing is unresolved";
            context.GetOrCreateRequestAccountingContext().MarkIndeterminate(reason);
            LogPricingAuditEvent(context, model, usage, null, reason,
                Configuration.Entities.BillingAuditEventType.PricingCalculationFailed, billingAuditService);
        }

        private static void LogPricingAuditEvent(
            HttpContext context,
            string model,
            Usage usage,
            decimal? cost,
            string reason,
            Configuration.Entities.BillingAuditEventType eventType,
            IBillingAuditService billingAuditService)
        {
            var providerType = GetProviderLabel(context);

            billingAuditService.LogBillingEvent(new Configuration.Entities.BillingAuditEvent
            {
                EventType = eventType,
                VirtualKeyId = context.Items.TryGetValue("VirtualKeyId", out var keyIdObj) && keyIdObj is int keyId
                    ? keyId
                    : null,
                Model = model,
                RequestId = context.TraceIdentifier,
                RequestPath = context.Request.Path.ToString(),
                HttpStatusCode = context.Response.StatusCode,
                ProviderType = providerType,
                UsageJson = System.Text.Json.JsonSerializer.Serialize(
                    usage,
                    CoreHttpJsonContext.Default.Usage),
                CalculatedCost = cost,
                IsEstimated = eventType == Configuration.Entities.BillingAuditEventType.UsageEstimated,
                FailureReason = reason.Length <= 500 ? reason : reason[..500]
            });
            UsageMetrics.BillingAuditEvents.WithLabels(eventType.ToString(), providerType).Inc();
        }

        private async Task LogRequestAsync(
            HttpContext context,
            int virtualKeyId,
            string model,
            Usage usage,
            decimal cost,
            IRequestLogRuntimeWriter requestLogService,
            string? metadata = null)
        {
            try
            {
                var billedAtUtc = GetBillingTimestamp(context);
                var requestType = UsageExtractor.DetermineRequestType(context);

                var route = context.Features.Get<ChatBillingRoute>();
                var billedFromProviderCost = usage.TryGetTrustedProviderCost(out var providerCost, out var markup);

                var logRequest = new LogRequestDto
                {
                    VirtualKeyId = virtualKeyId,
                    ModelName = model,
                    ProviderId = route is null ? context.Items["ProviderId"] as int? : route.ProviderId,
                    ProviderType = GetProviderType(context),
                    ModelProviderMappingId = route?.SelectedMappingId,
                    PromptCachingEligible = route?.PromptCachingEligible ?? false,
                    PromptCachingPolicyApplied = route?.PromptCachingPolicyApplied ?? false,
                    CachedReadSavings = context.Items.TryGetValue(HttpContextKeys.CachedReadSavings, out var savingsObj) && savingsObj is decimal savings ? savings : 0m,
                    CacheWritePremium = context.Items.TryGetValue(HttpContextKeys.CacheWritePremium, out var premiumObj) && premiumObj is decimal premium ? premium : 0m,
                    RoutingAffinityUsed = route?.AffinityUsed ?? false,
                    RoutingDecisionReason = route?.DecisionReason,
                    RoutingFailoverCount = route?.FailoverCount ?? 0,
                    RequestType = requestType,
                    InputTokens = usage.PromptTokens ?? 0,
                    OutputTokens = usage.CompletionTokens ?? 0,
                    CachedInputTokens = usage.CachedInputTokens,
                    CachedWriteTokens = usage.CachedWriteTokens,
                    Cost = cost,
                    BillingMethod = billedFromProviderCost
                        ? ConduitLLM.Configuration.Enums.RequestBillingMethod.ProviderReportedCost
                        : ConduitLLM.Configuration.Enums.RequestBillingMethod.ModelCost,
                    ProviderReportedCostUsd = billedFromProviderCost ? providerCost : null,
                    ProviderCostMarkupMultiplier = billedFromProviderCost ? markup : null,
                    BilledAtUtc = cost > 0 ? billedAtUtc : null,
                    Timestamp = billedAtUtc,
                    ResponseTimeMs = UsageExtractor.GetResponseTime(context),
                    UserId = context.User?.Identity?.Name,
                    ClientIp = context.Connection.RemoteIpAddress?.ToString(),
                    RequestPath = context.Request.Path.ToString(),
                    StatusCode = context.Response.StatusCode,
                    Metadata = string.IsNullOrWhiteSpace(metadata)
                        ? null
                        : JsonSerializer.Deserialize(
                            metadata,
                            CoreHttpJsonContext.Default.DictionaryStringJsonElement)
                };

                await requestLogService.LogRequestAsync(logRequest);

                _logger.LogInformation(
                    "Tracked usage for VirtualKey {VirtualKeyId}: Model={Model}, PromptTokens={PromptTokens}, CompletionTokens={CompletionTokens}, CachedInput={CachedInput}, CachedWrite={CachedWrite}, Cost={Cost:C}",
                    virtualKeyId, model, usage.PromptTokens, usage.CompletionTokens, usage.CachedInputTokens, usage.CachedWriteTokens, cost);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to log request for VirtualKey {VirtualKeyId}", virtualKeyId);
                // Don't throw - logging failure shouldn't break the request
            }
        }

        private static DateTime GetBillingTimestamp(HttpContext context)
        {
            const string key = "Conduit.BillingOccurredAtUtc";
            if (context.Items.TryGetValue(key, out var existing) && existing is DateTime timestamp)
                return timestamp;

            var now = DateTime.UtcNow;
            context.Items[key] = now;
            return now;
        }

        #region Billing Audit Logging

        private async Task LogBillingDecisionAsync(HttpContext context, IBillingAuditService billingAuditService)
        {
            await BillingPolicyHandler.LogBillingDecisionAsync(context, billingAuditService, _logger);
        }

        private void LogSuccessfulBilling(HttpContext context, string model, Usage usage, decimal cost,
            string providerType, IBillingAuditService billingAuditService, string? toolUsageJson = null, decimal? toolCost = null)
        {
            BillingPolicyHandler.LogSuccessfulBilling(context, model, usage, cost, providerType, billingAuditService, _logger, toolUsageJson, toolCost);
        }

        private void LogZeroCostBilling(HttpContext context, string model, Usage usage, decimal cost,
            string providerType, IBillingAuditService billingAuditService, string? toolUsageJson = null, decimal? toolCost = null)
        {
            BillingPolicyHandler.LogZeroCostBilling(context, model, usage, cost, providerType, billingAuditService, toolUsageJson, toolCost, _logger);
        }

        private void LogMissingUsageData(HttpContext context, IBillingAuditService billingAuditService,
            string? failureReason = null, string metricReason = "no_usage_in_response", string? model = null)
        {
            BillingPolicyHandler.LogMissingUsageData(context, billingAuditService, failureReason, metricReason, model);
        }

        private void LogStreamingBilling(HttpContext context, string model, Usage usage, decimal cost,
            string providerType, bool isEstimated, IBillingAuditService billingAuditService, string? toolUsageJson = null, decimal? toolCost = null)
        {
            BillingPolicyHandler.LogStreamingBilling(context, model, usage, cost, providerType, isEstimated, billingAuditService, _logger, toolUsageJson, toolCost);
        }

        private void LogMissingStreamingUsage(HttpContext context, IBillingAuditService billingAuditService)
        {
            BillingPolicyHandler.LogMissingStreamingUsage(context, billingAuditService);
        }

        private void LogJsonParseError(HttpContext context, Exception ex, IBillingAuditService billingAuditService)
        {
            BillingPolicyHandler.LogJsonParseError(context, ex, billingAuditService);
        }

        private void LogUnexpectedError(HttpContext context, Exception ex, IBillingAuditService billingAuditService)
        {
            BillingPolicyHandler.LogUnexpectedError(context, ex, billingAuditService);
        }

        #endregion

        #region Prompt Caching Metrics

        /// <summary>
        /// Records prompt caching request-level metrics (hit/miss/disabled).
        /// </summary>
        private static void RecordPromptCachingMetrics(HttpContext context, Usage usage, string model, string provider)
        {
            var read = usage.CachedInputTokens is > 0;
            var write = usage.CachedWriteTokens is > 0;
            var route = context.Features.Get<ChatBillingRoute>();
            var eligible = route?.PromptCachingEligible ?? false;
            var mapping = route?.SelectedMappingId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown";
            if (read) PromptCachingMetrics.RecordCacheHit(model, provider, mapping);
            if (write) PromptCachingMetrics.RecordCacheWrite(model, provider, mapping);
            if (eligible && !read) PromptCachingMetrics.RecordCacheMiss(model, provider, mapping);
            if (!eligible && provider is "Replicate" or "MiniMax") PromptCachingMetrics.RecordCacheUnsupported(model, provider, mapping);
            else if (!eligible && !usage.CachedInputTokens.HasValue && !usage.CachedWriteTokens.HasValue)
                PromptCachingMetrics.RecordCacheUnknown(model, provider, mapping);
        }

        /// <summary>
        /// Calculates and records prompt caching cost savings.
        /// </summary>
        private static async Task RecordPromptCachingSavingsAsync(
            HttpContext context,
            ICostCalculationService costCalculationService,
            string model,
            Usage usage)
        {
            if (usage.CachedInputTokens is not > 0 && usage.CachedWriteTokens is not > 0)
                return;

            // An aggregate has no single catalog price after a provider switch.
            var route = context.Features.Get<ChatBillingRoute>();
            if (route is { MissingSelectedPrice: true } or { HasMultipleMappings: true })
                return;

            try
            {
                decimal savings = 0m;
                var providerType = GetProviderLabel(context);

                var modelCostId = route is null ? context.Items[HttpContextKeys.ModelCostId] as int? : route.ModelCostId;
                if (usage.CachedInputTokens is > 0 && modelCostId is int mcId)
                {
                    savings = await costCalculationService.CalculateCacheSavingsByIdAsync(mcId, usage);
                }
                else if (usage.CachedInputTokens is > 0)
                {
                    savings = await costCalculationService.CalculateCacheSavingsAsync(model, usage);
                }

                PromptCachingMetrics.RecordSavings(model, providerType, Convert.ToDouble(savings));
                context.Items[HttpContextKeys.CachedReadSavings] = savings;

                decimal writePremium;
                if (modelCostId is int writeMcId)
                    writePremium = await costCalculationService.CalculateCacheWritePremiumByIdAsync(writeMcId, usage);
                else
                    writePremium = await costCalculationService.CalculateCacheWritePremiumAsync(model, usage);
                PromptCachingMetrics.RecordWritePremium(model, providerType, Convert.ToDouble(writePremium));
                context.Items[HttpContextKeys.CacheWritePremium] = writePremium;
            }
            catch
            {
                // Non-critical — don't fail the request pipeline for savings calculation
            }
        }

        #endregion
    }
}
