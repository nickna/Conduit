using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Serialization;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Interfaces;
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
        private static string GetProviderLabel(HttpContext context) =>
            context.Items["ProviderType"]?.ToString() ?? "unknown";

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
            string? metadata = null,
            RequestAccountingSnapshot? snapshot = null,
            decimal? basePrice = null)
        {
            try
            {
                var billedAtUtc = GetBillingTimestamp(context);
                var requestType = UsageExtractor.DetermineRequestType(context);

                var route = snapshot?.ProviderRoute;

                // Record how the request was billed so refunds can be calculated correctly. A trusted
                // provider-reported cost is billed via CostCalculationService's short-circuit; mirror
                // that condition here to tag the log.
                var billedFromProviderCost =
                    usage.ProviderCostPolicy is { TrustProviderReportedCost: true } &&
                    usage.ProviderReportedCostUsd is >= 0m;
                var markup = billedFromProviderCost ? usage.ProviderCostPolicy!.GetEffectiveMarkup() : (decimal?)null;
                if (markup.HasValue && snapshot?.InvocationRoutes?.Values.Any(r =>
                        r.Policy?.GetEffectiveMarkup() != markup) == true)
                    markup = null;

                var logRequest = new LogRequestDto
                {
                    VirtualKeyId = virtualKeyId,
                    ModelName = model,
                    ProviderId = route is null ? context.Items["ProviderId"] as int? : route.ProviderId,
                    ProviderType = route is null ? context.Items["ProviderType"]?.ToString() : route.ProviderType?.ToString(),
                    ModelProviderMappingId = route?.MappingId ?? context.Items[HttpContextKeys.ModelProviderMappingId] as int?,
                    PromptCachingEligible = context.Items.TryGetValue(HttpContextKeys.PromptCachingEligible, out var eligibleObj) && eligibleObj is true,
                    PromptCachingPolicyApplied = context.Items.TryGetValue(HttpContextKeys.PromptCachingPolicyApplied, out var appliedObj) && appliedObj is true,
                    CachedReadSavings = context.Items.TryGetValue(HttpContextKeys.CachedReadSavings, out var savingsObj) && savingsObj is decimal savings ? savings : 0m,
                    CacheWritePremium = context.Items.TryGetValue(HttpContextKeys.CacheWritePremium, out var premiumObj) && premiumObj is decimal premium ? premium : 0m,
                    RoutingAffinityUsed = context.Items.TryGetValue(HttpContextKeys.RoutingAffinityUsed, out var affinityObj) && affinityObj is true,
                    RoutingDecisionReason = context.Items.TryGetValue(HttpContextKeys.RoutingDecisionReason, out var reasonObj) ? reasonObj as string : null,
                    RoutingFailoverCount = context.Items.TryGetValue(HttpContextKeys.RoutingFailoverCount, out var failoverObj) && failoverObj is int failovers ? failovers : 0,
                    RequestType = requestType,
                    InputTokens = usage.PromptTokens ?? 0,
                    OutputTokens = usage.CompletionTokens ?? 0,
                    CachedInputTokens = usage.CachedInputTokens,
                    CachedWriteTokens = usage.CachedWriteTokens,
                    Cost = cost,
                    BillingMethod = billedFromProviderCost
                        ? ConduitLLM.Configuration.Enums.RequestBillingMethod.ProviderReportedCost
                        : ConduitLLM.Configuration.Enums.RequestBillingMethod.ModelCost,
                    ProviderReportedCostUsd = billedFromProviderCost ? usage.ProviderReportedCostUsd : null,
                    ProviderCostMarkupMultiplier = markup,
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

                if (basePrice.HasValue && context.Features.Get<SubscriptionTierPolicy>() is { } subscription)
                {
                    logRequest.Metadata ??= new();
                    logRequest.Metadata["subscriptionTier"] = JsonSerializer.SerializeToElement(
                        subscription.Tier, CoreHttpJsonContext.Default.String);
                    logRequest.Metadata["baseCustomerPrice"] = JsonElement.Parse(
                        basePrice.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    logRequest.Metadata["usageDiscountPct"] = JsonElement.Parse(
                        subscription.UsageDiscountPct.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }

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
            var eligible = context.Items.TryGetValue(HttpContextKeys.PromptCachingEligible, out var eligibleValue) && eligibleValue is true;
            var mapping = context.Items.TryGetValue(HttpContextKeys.ModelProviderMappingId, out var mappingValue)
                ? Convert.ToString(mappingValue, System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"
                : "unknown";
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
            Usage usage,
            RequestAccountingSnapshot snapshot)
        {
            if (usage.CachedInputTokens is not > 0 && usage.CachedWriteTokens is not > 0)
                return;

            try
            {
                var subscription = context.Features.Get<SubscriptionTierPolicy>();
                decimal savings = 0m, premium = 0m;
                if (snapshot.HasMultipleRoutes)
                {
                    foreach (var call in snapshot.ProviderCalls)
                        await AddSavingsAsync(call.Usage, snapshot.RouteFor(call.Iteration));
                }
                else
                {
                    await AddSavingsAsync(usage, snapshot.ProviderRoute);
                }

                // The logged deltas use the same customer rate as the debit, rounded once per request.
                context.Items[HttpContextKeys.CachedReadSavings] = subscription?.Apply(savings) ?? savings;
                context.Items[HttpContextKeys.CacheWritePremium] = subscription?.Apply(premium) ?? premium;

                async Task AddSavingsAsync(Usage part, ProviderBillingRoute? route)
                {
                    // With a selected route, an absent rate cannot be looked up by alias.
                    if (snapshot.ProviderRoute is not null && route?.ModelCostId is null) return;
                    var costId = route?.ModelCostId ?? context.Items[HttpContextKeys.ModelCostId] as int?;
                    var provider = route is null ? GetProviderLabel(context) : route.ProviderType?.ToString() ?? "unknown";
                    if (part.CachedInputTokens is > 0)
                    {
                        var amount = costId is int id
                            ? await costCalculationService.CalculateCacheSavingsByIdAsync(id, part)
                            : await costCalculationService.CalculateCacheSavingsAsync(model, part);
                        savings += amount;
                        PromptCachingMetrics.RecordSavings(model, provider, Convert.ToDouble(subscription?.ApplyUnrounded(amount) ?? amount));
                    }
                    if (part.CachedWriteTokens is > 0)
                    {
                        var amount = costId is int id
                            ? await costCalculationService.CalculateCacheWritePremiumByIdAsync(id, part)
                            : await costCalculationService.CalculateCacheWritePremiumAsync(model, part);
                        premium += amount;
                        PromptCachingMetrics.RecordWritePremium(model, provider, Convert.ToDouble(subscription?.ApplyUnrounded(amount) ?? amount));
                    }
                }
            }
            catch
            {
                // Non-critical — don't fail the request pipeline for savings calculation
            }
        }

        #endregion
    }
}
