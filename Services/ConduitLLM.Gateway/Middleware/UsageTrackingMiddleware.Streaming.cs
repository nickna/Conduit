using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Gateway.Constants;
using ConduitLLM.Gateway.Metrics;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Gateway.UsageTracking;
using ConduitLLM.Gateway.Utilities;
using IVirtualKeyRuntimeService = ConduitLLM.Core.Interfaces.IVirtualKeyRuntimeService;

namespace ConduitLLM.Gateway.Middleware
{
    public partial class UsageTrackingMiddleware
    {
        private async Task TrackStreamingUsageAsync(
            HttpContext context,
            UsageTrackingMetadata route,
            ICostCalculationService costCalculationService,
            IBatchSpendUpdateService batchSpendService,
            IRequestLogRuntimeWriter requestLogService,
            IVirtualKeyRuntimeService virtualKeyService,
            IBillingAuditService billingAuditService,
            IToolCostCalculationService toolCostCalculationService)
        {
            var endpointType = route.RequestType;
            var accountingSnapshot = context.GetRequestAccountingSnapshot();
            var finalizationOutcome = accountingSnapshot?.Transport?.Outcome.ToString().ToLowerInvariant() ?? "unknown";
            using var finalizationTimer = SseTransportMetrics.MeasureAccountingFinalization(finalizationOutcome);
            SseTransportMetrics.UsageEvidence.Add(
                1,
                new KeyValuePair<string, object?>(
                    "source",
                    accountingSnapshot?.ProviderUsage?.Source.ToString().ToLowerInvariant() ?? "none"));

            if (accountingSnapshot?.ProviderUsage is not { } evidence)
            {
                if (accountingSnapshot?.ProviderInvocations?.Count == 0 &&
                    accountingSnapshot.Transport?.ProviderChunksObserved == 0 &&
                    accountingSnapshot.Reservation?.InvocationStarted != true &&
                    accountingSnapshot.FunctionExecutions.Count == 0 &&
                    accountingSnapshot.ProviderToolUsage?.Tools.Count is not > 0)
                    return;

                // Function execution cost is known independently of provider token usage. A provider
                // may omit its final usage chunk (or the client may disconnect after functions ran),
                // so preserve that charge before returning from the token-usage path.
                var functionCost = accountingSnapshot?.FunctionExecutionCost ?? 0m;
                var knownToolPricing = accountingSnapshot?.ProviderToolUsage is null
                    ? new ProviderToolPricingEvidence(0m)
                    : await ProviderUsagePricing.GetOrCalculateToolsAsync(context, toolCostCalculationService);
                var basePrice = functionCost + knownToolPricing.KnownCost;
                var knownCost = context.Features.Get<SubscriptionTierPolicy>()?.Apply(basePrice) ?? basePrice;
                var functionUsage = new Usage { PromptTokens = 0, CompletionTokens = 0, TotalTokens = 0 };
                var invocationEvident = accountingSnapshot?.Reservation?.InvocationStarted == true ||
                    knownCost > 0m || accountingSnapshot?.ProviderToolUsage?.Tools.Count > 0;
                if (invocationEvident)
                {
                    var accounting = context.GetOrCreateRequestAccountingContext();
                    accounting.MarkInvocationStarted();
                    accounting.MarkIndeterminate("Provider invocation ended without resolved streaming usage");
                    if (accounting.Snapshot().ProviderPricing is null)
                        accounting.RecordProviderPricing(new ProviderPricingEvidence(null,
                            FailureReason: "Provider invocation ended without resolved streaming usage"));
                    if (knownToolPricing.Cost is null)
                        RecordToolPricingFailure(context, accountingSnapshot?.RequestedModel ?? "unknown",
                            functionUsage, knownToolPricing, billingAuditService);
                }

                if (invocationEvident && (knownCost > 0m || accountingSnapshot?.Reservation is not null))
                {
                    var functionVirtualKeyId = (int)context.Items[HttpContextKeys.VirtualKeyId]!;
                    var accepted = await RecordKnownIndeterminateSpendAsync(
                        context,
                        functionVirtualKeyId,
                        knownCost,
                        batchSpendService,
                        virtualKeyService);

                    if (accepted)
                        _logger.LogInformation(
                            "Preserved known streaming cost for VirtualKey {VirtualKeyId} despite missing token usage: {Cost:C}",
                            functionVirtualKeyId, knownCost);

                    var functionMetadata = accountingSnapshot?.FunctionExecutions.Count > 0
                        ? FunctionExecutionSerializer.SerializeFunctionExecutionResults(
                            accountingSnapshot.FunctionExecutions,
                            accountingSnapshot.BillingRequestId,
                            context.TraceIdentifier,
                            new FunctionExecutionCostBreakdown(null, functionCost,
                                accountingSnapshot.ProviderToolUsage is null ? null : knownToolPricing.Cost, knownCost,
                                0m, knownToolPricing.Cost is null ? knownToolPricing.KnownCost : null))
                        : knownToolPricing.UsageJson;
                    await LogRequestAsync(
                        context,
                        functionVirtualKeyId,
                        accountingSnapshot?.RequestedModel ?? "unknown",
                        functionUsage,
                        knownCost,
                        requestLogService,
                        functionMetadata, basePrice: basePrice);
                }

                _logger.LogDebug("No streaming usage data found for {Path}", LoggingSanitizer.S(context.Request.Path.ToString()));
                UsageMetrics.UsageTrackingFailures.WithLabels("no_streaming_usage", endpointType).Inc();
                LogMissingStreamingUsage(context, billingAuditService);
                return;
            }

            if (string.IsNullOrWhiteSpace(evidence.Model))
            {
                _logger.LogWarning("No streaming model found for {Path}", LoggingSanitizer.S(context.Request.Path.ToString()));
                UsageMetrics.UsageTrackingFailures.WithLabels("no_streaming_model", endpointType).Inc();
                return;
            }

            await FinalizeModelUsageAsync(
                context, accountingSnapshot, (int)context.Items[HttpContextKeys.VirtualKeyId]!,
                costCalculationService, batchSpendService, requestLogService, virtualKeyService,
                billingAuditService, toolCostCalculationService, streamingRoute: route);
        }

        private void LogStreamingToolPricing(
            HttpContext context, int virtualKeyId, string model, string providerType,
            ProviderToolPricingEvidence tools, IBillingAuditService billingAuditService)
        {
            _logger.LogDebug("Streaming tool usage detected: {ToolUsageJson}, Cost: ${ToolCost}",
                tools.UsageJson, tools.Cost);

            // BillingPolicyHandler handles the zero-cost case.
            if (string.IsNullOrEmpty(tools.UnconfiguredToolNames) || tools.KnownCost <= 0m)
                return;

            billingAuditService.LogBillingEvent(new Configuration.Entities.BillingAuditEvent
            {
                EventType = Configuration.Entities.BillingAuditEventType.ToolUsageMissingCostConfig,
                VirtualKeyId = virtualKeyId,
                Model = model,
                RequestId = context.TraceIdentifier,
                RequestPath = context.Request.Path.ToString(),
                HttpStatusCode = context.Response.StatusCode,
                ProviderType = providerType,
                ToolUsageJson = tools.UsageJson,
                ToolUsageCost = tools.KnownCost,
                FailureReason = $"Unconfigured tools: {tools.UnconfiguredToolNames}"
            });
            UsageMetrics.BillingAuditEvents.WithLabels("ToolUsageMissingCostConfig", providerType).Inc();
        }
    }
}
