using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Gateway.UsageTracking;
using ConduitLLM.Gateway.Utilities;

namespace ConduitLLM.Gateway.Middleware;

public partial class UsageTrackingMiddleware
{
    /// <summary>
    /// Finalizes model usage for JSON and SSE after each transport has checked its evidence.
    /// Streams without token usage have a separate recovery path for known tool and function costs.
    /// </summary>
    private async Task FinalizeModelUsageAsync(
        HttpContext context,
        RequestAccountingSnapshot snapshot,
        int virtualKeyId,
        ICostCalculationService costCalculationService,
        IBatchSpendUpdateService batchSpendService,
        IRequestLogRuntimeWriter requestLogService,
        IVirtualKeyRuntimeService virtualKeyService,
        IBillingAuditService billingAuditService,
        IToolCostCalculationService toolCostCalculationService,
        UsageTrackingMetadata? streamingRoute = null)
    {
        var streaming = streamingRoute is not null;
        var endpointType = streamingRoute?.RequestType ?? UsageExtractor.DetermineRequestType(context);
        var providerType = snapshot.ProviderRoute is { } route
            ? route.ProviderType?.ToString() ?? "unknown" : GetProviderLabel(context);
        var model = snapshot.ProviderUsage?.Model ?? snapshot.RequestedModel ?? "unknown";
        var usage = snapshot.ProviderUsage?.Usage.CopyForBilling() ?? AggregateProviderCallTokens(snapshot.ProviderCalls);
        ProviderUsagePricing.ApplyProviderBillingPolicy(context, usage,
            includeAggregateReportedCost: snapshot.ProviderCalls.Count == 0, route: snapshot.ProviderRoute);
        // A partial sum cannot represent a bill that also includes token-priced calls.
        // Retain explicit trusted zeros, including those from different providers.
        if (snapshot.ProviderCalls.Any(call => call.Usage.ProviderReportedCostUsd is not >= 0m ||
            snapshot.ProviderRoute is not null && snapshot.RouteFor(call.Iteration)?.Policy?.TrustProviderReportedCost != true))
            usage.ProviderCostPolicy = null;

        // The first pricing failure becomes the durable reconciliation reason. Preserve the
        // existing order when both provider and hosted-tool pricing fail on one request.
        ProviderToolPricingEvidence? tools = null;
        if (streaming && snapshot.ProviderToolUsage is not null)
        {
            tools = await PriceModelToolsAsync(context, model, usage, toolCostCalculationService, billingAuditService);
            LogStreamingToolPricing(context, virtualKeyId, model, providerType, tools, billingAuditService);
        }

        ProviderPricingEvidence provider;
        if (snapshot.ProviderUsage is null && snapshot.ProviderCalls.Count == 0)
        {
            var accounting = context.GetOrCreateRequestAccountingContext();
            const string reason = "Provider invocations ended without usage evidence";
            accounting.MarkIndeterminate(reason);
            provider = new ProviderPricingEvidence(null, FailureReason: "Provider usage is missing");
            accounting.RecordProviderPricing(provider);
            LogMissingUsageData(context, billingAuditService, reason, "missing_typed_usage", model);
        }
        else
        {
            provider = await CalculateTrackedCostAsync(context, model, usage, costCalculationService, billingAuditService);
        }

        if (!streaming && snapshot.ProviderToolUsage is not null)
            tools = await PriceModelToolsAsync(context, model, usage, toolCostCalculationService, billingAuditService);

        // Streaming function charges require chat execution events. JSON may publish an
        // aggregate function cost alone, even when no individual events are available.
        var includeChatTools = streamingRoute is null || streamingRoute.Operation == RequestOperation.ChatCompletion;
        var functionCost = !streaming || (includeChatTools && snapshot.FunctionExecutions.Count > 0)
            ? snapshot.FunctionExecutionCost : 0m;
        // Keep raw provider/tool evidence intact. Discount the complete customer bill only once.
        var basePrice = provider.KnownCost + (tools?.KnownCost ?? 0m) + functionCost;
        var totalCost = context.Features.Get<SubscriptionTierPolicy>()?.Apply(basePrice) ?? basePrice;
        var metadata = includeChatTools
            ? SerializeModelToolMetadata(snapshot, context.TraceIdentifier, provider, tools, totalCost)
            : tools?.UsageJson;

        if (streamingRoute?.Operation == RequestOperation.ChatCompletion)
        {
            if (snapshot.FunctionExecutions.Count > 0)
                _logger.LogDebug("Streaming function executions detected: {Count} functions, total cost: {Cost:C}",
                    snapshot.FunctionExecutions.Count, functionCost);
            else if (snapshot.StreamingToolCalls.Count > 0)
                _logger.LogDebug("Streaming chat tool calls detected (basic): {ChatToolCallsJson}", metadata);
        }

        RecordModelMetrics(context, usage, model, providerType, endpointType, streaming, totalCost);
        await RecordPromptCachingSavingsAsync(context, costCalculationService, model, usage, snapshot);

        // Pricing may have added an indeterminate reason after the original snapshot.
        if (context.GetRequestAccountingSnapshot()!.IsIndeterminate)
        {
            await RecordKnownIndeterminateSpendAsync(context, virtualKeyId, totalCost, batchSpendService, virtualKeyService);
        }
        else if (totalCost > 0m)
        {
            if (await RecordSpendOrSettleReservationAsync(context, virtualKeyId, totalCost, batchSpendService, virtualKeyService))
            {
                if (streaming)
                    LogStreamingBilling(context, model, usage, totalCost, providerType,
                        snapshot.ProviderUsage?.Source == UsageEvidenceSource.Estimated,
                        billingAuditService, tools?.UsageJson, tools?.Cost);
                else
                    LogSuccessfulBilling(context, model, usage, totalCost, providerType,
                        billingAuditService, tools?.UsageJson, tools?.Cost);
            }
        }
        else if (provider.Cost is not null)
        {
            if (snapshot.Reservation is not null)
                await RecordSpendOrSettleReservationAsync(context, virtualKeyId, 0m, batchSpendService, virtualKeyService);

            UsageMetrics.ZeroCostEvents.WithLabels(model, streaming ? "streaming_zero" : "zero_cost").Inc();
            LogZeroCostBilling(context, model, usage, totalCost, providerType, billingAuditService, tools?.UsageJson, tools?.Cost);
        }

        await LogRequestAsync(context, virtualKeyId, model, usage, totalCost, requestLogService, metadata, snapshot, basePrice);
    }

    private static async Task<ProviderToolPricingEvidence> PriceModelToolsAsync(
        HttpContext context, string model, Usage usage,
        IToolCostCalculationService toolCostCalculationService, IBillingAuditService billingAuditService)
    {
        var pricing = await ProviderUsagePricing.GetOrCalculateToolsAsync(context, toolCostCalculationService);
        if (pricing.Cost is null)
            RecordToolPricingFailure(context, model, usage, pricing, billingAuditService);
        return pricing;
    }

    private static string? SerializeModelToolMetadata(
        RequestAccountingSnapshot snapshot, string traceId,
        ProviderPricingEvidence provider, ProviderToolPricingEvidence? tools, decimal totalCost)
    {
        if (snapshot.FunctionExecutions.Count > 0)
        {
            var breakdown = new FunctionExecutionCostBreakdown(
                provider.Cost, snapshot.FunctionExecutionCost, tools is null ? 0m : tools.Cost, totalCost,
                provider.Cost is null ? provider.KnownCost : null,
                tools is { Cost: null } ? tools.KnownCost : null);
            return FunctionExecutionSerializer.SerializeFunctionExecutionResults(
                snapshot.FunctionExecutions, snapshot.BillingRequestId, traceId, breakdown,
                snapshot.ProviderToolUsage is { } hosted ? ProviderUsagePricing.ToToolUsageData(hosted) : null);
        }

        if (snapshot.StreamingToolCalls.Count == 0)
            return tools?.UsageJson;

        // Request log metadata is an object. Keep tool arguments out of the log for both transports.
        return UsageExtractor.SerializeChatToolCalls(new ChatToolCallData
        {
            ToolCalls = snapshot.StreamingToolCalls.Select(call => new ChatToolCallItem
            {
                Id = call.Id,
                Type = call.Type,
                FunctionName = call.Function?.Name,
                HasArguments = !string.IsNullOrEmpty(call.Function?.Arguments)
            }).ToList()
        });
    }

    private static void RecordModelMetrics(
        HttpContext context, Usage usage, string model, string providerType, string endpointType, bool streaming, decimal totalCost)
    {
        var usageLabel = streaming ? endpointType + "_stream" : endpointType;
        UsageMetrics.UsageTrackingRequests.WithLabels(usageLabel, "success").Inc();
        if (usage.PromptTokens is int promptTokens)
            UsageMetrics.UsageTrackingTokens.WithLabels(model, providerType, "prompt").Inc(promptTokens);
        if (usage.CompletionTokens is int completionTokens)
            UsageMetrics.UsageTrackingTokens.WithLabels(model, providerType, "completion").Inc(completionTokens);
        if (usage.CachedInputTokens is > 0)
            UsageMetrics.UsageTrackingTokens.WithLabels(model, providerType, "cached_input").Inc(usage.CachedInputTokens.Value);
        if (usage.CachedWriteTokens is > 0)
            UsageMetrics.UsageTrackingTokens.WithLabels(model, providerType, "cached_write").Inc(usage.CachedWriteTokens.Value);
        UsageMetrics.UsageTrackingCosts.WithLabels(model, providerType, usageLabel).Inc(Convert.ToDouble(totalCost));

        var requestStatus = context.Response.StatusCode is >= 200 and < 300 ? "success" : "error";
        BusinessMetricsService.RecordModelRequest(model, providerType, requestStatus);
        BusinessMetricsService.RecordTokens(model, providerType, usage.PromptTokens ?? 0,
            usage.CompletionTokens ?? 0, usage.CachedInputTokens, usage.CachedWriteTokens);
        BusinessMetricsService.RecordResponseTime(model, providerType, UsageExtractor.GetResponseTime(context) / 1000.0);
        if (totalCost > 0m)
            BusinessMetricsService.RecordCost(providerType, model, endpointType, Convert.ToDouble(totalCost));

        RecordPromptCachingMetrics(context, usage, model, providerType);
    }

    private static Usage AggregateProviderCallTokens(IReadOnlyList<ProviderCallUsage> calls)
    {
        // These totals describe known completed calls in logs and metrics. Pricing
        // continues to use each original ProviderCallUsage, including its own policy.
        int? Sum(Func<Usage, int?> select)
        {
            long total = 0;
            var hasValue = false;
            foreach (var call in calls)
            {
                if (select(call.Usage) is not int value) continue;
                hasValue = true;
                total += value;
            }

            // The nullable Int32 reporting schema cannot represent every sum of
            // valid per-call counts. Leave that field unknown instead of allowing
            // informational aggregation to abort pricing or reservation settlement.
            return hasValue && total is >= int.MinValue and <= int.MaxValue ? (int)total : null;
        }

        return new Usage
        {
            PromptTokens = Sum(usage => usage.PromptTokens),
            CompletionTokens = Sum(usage => usage.CompletionTokens),
            TotalTokens = Sum(usage => usage.TotalTokens),
            CachedInputTokens = Sum(usage => usage.CachedInputTokens),
            CachedWriteTokens = Sum(usage => usage.CachedWriteTokens),
            ReasoningTokens = Sum(usage => usage.ReasoningTokens)
        };
    }
}
