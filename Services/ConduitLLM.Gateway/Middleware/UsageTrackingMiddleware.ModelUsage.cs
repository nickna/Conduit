using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Gateway.UsageTracking;
using ConduitLLM.Gateway.Utilities;

namespace ConduitLLM.Gateway.Middleware;

public partial class UsageTrackingMiddleware
{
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
        var model = snapshot.ProviderUsage?.Model ?? snapshot.RequestedModel ?? "unknown";
        var providerType = (snapshot.ProviderRoute is { } route
            ? route.ProviderType?.ToString() : context.Items["ProviderType"]?.ToString()) ?? "unknown";
        var usage = snapshot.ProviderUsage?.Usage.CopyForBilling() ?? AggregateProviderCallTokens(snapshot.ProviderCalls);
        ProviderUsagePricing.ApplyProviderBillingPolicy(context, usage, route: snapshot.ProviderRoute);
        // A partial sum of provider reports cannot describe a bill that also used token rates.
        // Keep explicit trusted zeros for the configured-zero audit, including after failover.
        if (snapshot.ProviderCalls.Any(call => call.Usage.ProviderReportedCostUsd is not >= 0m ||
            snapshot.RouteFor(call.Iteration) is { } selected && selected.Policy?.TrustProviderReportedCost != true))
            usage.ProviderCostPolicy = null;

        async Task<ProviderToolPricingEvidence?> PriceToolsAsync()
        {
            if (snapshot.ProviderToolUsage is null)
                return null;

            var pricing = await ProviderUsagePricing.GetOrCalculateToolsAsync(context, toolCostCalculationService);
            if (pricing.Cost is null)
                RecordToolPricingFailure(context, model, usage, pricing, billingAuditService);
            return pricing;
        }

        // Keep the first failure reason and audit order stable when both prices are missing.
        var tools = streaming ? await PriceToolsAsync() : null;
        if (tools is not null)
            LogStreamingToolPricing(context, virtualKeyId, model, providerType, tools, billingAuditService);

        (decimal Cost, bool Failed) pricingResult;
        if (snapshot.ProviderUsage is null && snapshot.ProviderCalls.Count == 0)
        {
            // Typed responses can have an invocation but no token evidence, even after functions ran.
            var accounting = context.GetOrCreateRequestAccountingContext();
            accounting.MarkIndeterminate("Provider invocations ended without usage evidence");
            accounting.RecordProviderPricing(new ProviderPricingEvidence(null, FailureReason: "Provider usage is missing"));
            pricingResult = (0m, true);
            LogMissingUsageData(context, billingAuditService, "Provider invocations ended without usage evidence",
                "missing_typed_usage", model);
        }
        else
        {
            pricingResult = await CalculateTrackedCostAsync(context, model, usage,
                costCalculationService, billingAuditService);
        }

        if (!streaming)
            tools = await PriceToolsAsync();

        // Streaming function charges require chat execution results. Typed responses may
        // carry the aggregate function cost independently of individual execution records.
        var streamingChat = streamingRoute?.Operation == RequestOperation.ChatCompletion;
        var functionCost = !streaming || (streamingChat && snapshot.FunctionExecutions.Count > 0)
            ? snapshot.FunctionExecutionCost : 0m;
        var totalCost = pricingResult.Cost + (tools?.KnownCost ?? 0m) + functionCost;
        var metadata = !streaming || streamingChat
            ? BuildModelUsageMetadata(snapshot, context.TraceIdentifier, pricingResult, tools, totalCost)
            : tools?.UsageJson;
        if (streamingChat)
        {
            if (snapshot.FunctionExecutions.Count > 0)
                _logger.LogDebug("Streaming function executions detected: {Count} functions, total cost: {Cost:C}",
                    snapshot.FunctionExecutions.Count, functionCost);
            else if (snapshot.StreamingToolCalls.Count > 0)
                _logger.LogDebug("Streaming chat tool calls detected (basic): {ChatToolCallsJson}", metadata);
        }

        RecordModelUsageMetrics(context, model, providerType, endpointType, streaming, usage, totalCost);
        await RecordPromptCachingSavingsAsync(context, costCalculationService, model, usage, snapshot);

        // Pricing can mark the request indeterminate after the initial snapshot.
        if (context.GetRequestAccountingSnapshot()!.IsIndeterminate)
        {
            await RecordKnownIndeterminateSpendAsync(context, virtualKeyId, totalCost,
                batchSpendService, virtualKeyService);
        }
        else if (totalCost > 0m)
        {
            if (await RecordSpendOrSettleReservationAsync(context, virtualKeyId, totalCost,
                    batchSpendService, virtualKeyService))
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
        else if (!pricingResult.Failed)
        {
            if (snapshot.Reservation is not null)
                await RecordSpendOrSettleReservationAsync(context, virtualKeyId, 0m,
                    batchSpendService, virtualKeyService);

            UsageMetrics.ZeroCostEvents.WithLabels(model, streaming ? "streaming_zero" : "zero_cost").Inc();
            LogZeroCostBilling(context, model, usage, totalCost, providerType,
                billingAuditService, tools?.UsageJson, tools?.Cost);
        }

        await LogRequestAsync(context, virtualKeyId, model, usage, totalCost, requestLogService, metadata, snapshot);
    }

    private static string? BuildModelUsageMetadata(
        RequestAccountingSnapshot snapshot, string traceId, (decimal Cost, bool Failed) pricing,
        ProviderToolPricingEvidence? tools, decimal totalCost)
    {
        if (snapshot.FunctionExecutions.Count > 0)
        {
            return FunctionExecutionSerializer.SerializeFunctionExecutionResults(
                snapshot.FunctionExecutions, snapshot.BillingRequestId, traceId,
                new FunctionExecutionCostBreakdown(
                    pricing.Failed ? null : pricing.Cost,
                    snapshot.FunctionExecutionCost,
                    tools is null ? 0m : tools.Cost,
                    totalCost,
                    pricing.Failed ? pricing.Cost : null,
                    tools is { Cost: null } ? tools.KnownCost : null),
                snapshot.ProviderToolUsage is { } usage ? ProviderUsagePricing.ToToolUsageData(usage) : null);
        }

        if (snapshot.StreamingToolCalls.Count == 0)
            return tools?.UsageJson;

        // The request log expects a JSON object. Never store raw tool arguments.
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

    private static void RecordModelUsageMetrics(
        HttpContext context, string model, string providerType, string endpointType,
        bool streaming, Usage usage, decimal totalCost)
    {
        var metricType = streaming ? endpointType + "_stream" : endpointType;
        UsageMetrics.UsageTrackingRequests.WithLabels(metricType, "success").Inc();
        if (usage.PromptTokens is int promptTokens)
            UsageMetrics.UsageTrackingTokens.WithLabels(model, providerType, "prompt").Inc(promptTokens);
        if (usage.CompletionTokens is int completionTokens)
            UsageMetrics.UsageTrackingTokens.WithLabels(model, providerType, "completion").Inc(completionTokens);
        if (usage.CachedInputTokens is > 0)
            UsageMetrics.UsageTrackingTokens.WithLabels(model, providerType, "cached_input").Inc(usage.CachedInputTokens.Value);
        if (usage.CachedWriteTokens is > 0)
            UsageMetrics.UsageTrackingTokens.WithLabels(model, providerType, "cached_write").Inc(usage.CachedWriteTokens.Value);
        UsageMetrics.UsageTrackingCosts.WithLabels(model, providerType, metricType)
            .Inc(Convert.ToDouble(totalCost));

        var requestStatus = context.Response.StatusCode is >= 200 and < 300 ? "success" : "error";
        BusinessMetricsService.RecordModelRequest(model, providerType, requestStatus);
        BusinessMetricsService.RecordTokens(
            model,
            providerType,
            usage.PromptTokens ?? 0,
            usage.CompletionTokens ?? 0,
            usage.CachedInputTokens,
            usage.CachedWriteTokens);
        BusinessMetricsService.RecordResponseTime(
            model,
            providerType,
            UsageExtractor.GetResponseTime(context) / 1000.0);
        if (totalCost > 0m)
            BusinessMetricsService.RecordCost(providerType, model, endpointType, Convert.ToDouble(totalCost));

        RecordPromptCachingMetrics(context, usage, model, providerType);
    }
}
