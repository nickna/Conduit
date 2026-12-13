using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Configuration;
using ConduitLLM.Gateway.Billing;
using ConduitLLM.Gateway.Constants;
using ConduitLLM.Gateway.Middleware;
using ConduitLLM.Gateway.UsageTracking;

namespace ConduitLLM.Gateway.Services;

/// <summary>Prices provider usage once, preserving the call boundaries and original evidence.</summary>
public static class ProviderUsagePricing
{
    internal static ToolUsageData ToToolUsageData(ProviderToolUsage usage) => new()
    {
        Tools = usage.Tools.Select(tool => new ToolUsageItem
        {
            ToolName = tool.ToolName, Count = tool.Count, DurationSeconds = tool.DurationSeconds
        }).ToList()
    };

    public static async Task<ProviderToolPricingEvidence> GetOrCalculateToolsAsync(
        HttpContext context, IToolCostCalculationService toolCostCalculationService)
    {
        var accounting = context.GetOrCreateRequestAccountingContext();
        var snapshot = accounting.Snapshot();
        if (snapshot.ProviderToolPricing is { } cached)
            return cached;
        if (snapshot.ProviderToolUsage is null)
            return new ProviderToolPricingEvidence(0m);

        var usage = ToToolUsageData(snapshot.ProviderToolUsage);
        var route = context.Features.Get<ChatBillingRoute>();
        var knownCost = 0m;
        var unconfigured = new HashSet<string>(StringComparer.Ordinal);
        string? failure = null;
        string? usageJson = null;
        try
        {
            if (route is { HasMultipleMappings: true } && snapshot.ProviderToolCalls is { Count: > 0 } calls)
            {
                usageJson = ToolCostCalculationService.SerializeToolUsageSnapshot(usage);
                foreach (var call in calls.OrderBy(call => call.Key))
                    await PriceAsync(ToToolUsageData(call.Value), route.ForInvocation(call.Key).ProviderType);
            }
            else if (route is { SelectedMappingId: not null, ProviderType: null })
            {
                usageJson = ToolCostCalculationService.SerializeToolUsageSnapshot(usage);
                failure = ChatBillingRoute.Unavailable;
            }
            else
            {
                usageJson = toolCostCalculationService.SerializeToolUsage(usage);
                var provider = route?.ProviderType ?? (Enum.TryParse<ProviderType>(
                    context.Items["ProviderType"]?.ToString(), true, out var parsed) ? parsed : ProviderType.OpenAI);
                await PriceAsync(usage, provider);
            }
        }
        catch (Exception exception)
        {
            failure = exception.Message;
        }

        if (snapshot.HasIncompleteProviderToolUsage)
            failure ??= ProviderToolPricingEvidence.IncompleteStreamingUsageReason;
        var result = new ProviderToolPricingEvidence(failure is null ? knownCost : null, usageJson, failure,
            unconfigured.Count > 0 ? string.Join(", ", unconfigured) : null, knownCost);
        accounting.RecordProviderToolPricing(result);
        return result;

        async Task PriceAsync(ToolUsageData tools, ProviderType? provider)
        {
            if (provider is null)
            {
                failure ??= ChatBillingRoute.Unavailable;
                return;
            }

            try
            {
                var cost = await toolCostCalculationService.CalculateToolCostsAsync(tools, provider.Value);
                if (cost.Failed) failure ??= "Provider-hosted tool pricing failed";
                else knownCost += cost.TotalCost;
                unconfigured.UnionWith(cost.UnconfiguredToolNames);
            }
            catch (Exception exception)
            {
                failure ??= exception.Message;
                if (exception is ToolCostCalculationException partial)
                {
                    knownCost += partial.KnownCost;
                    unconfigured.UnionWith(partial.UnconfiguredToolNames);
                }
            }
        }
    }

    public static async Task<ProviderPricingEvidence> GetOrCalculateAsync(
        HttpContext context, string model, Usage usage, ICostCalculationService costCalculationService)
    {
        var accounting = context.GetOrCreateRequestAccountingContext();
        var snapshot = accounting.Snapshot();
        if (snapshot.ProviderPricing is { } cached)
            return cached;

        try
        {
            var fallbackReasons = new List<string>();
            var failures = new List<string>();
            if (snapshot.HasIncompleteProviderUsage)
                failures.Add("One or more provider invocations ended without complete usage evidence");
            var finalRoute = context.Features.Get<ChatBillingRoute>();

            async Task<decimal> CalculateCallAsync(int? iteration, Usage callUsage)
            {
                var label = iteration.HasValue ? $"iteration {iteration}: " : string.Empty;
                var route = iteration.HasValue ? finalRoute?.ForInvocation(iteration.Value) : finalRoute;
                var modelCostId = route is null ? context.Items[HttpContextKeys.ModelCostId] as int? : route.ModelCostId;
                try
                {
                    var billingUsage = callUsage.CopyForBilling();
                    if (iteration.HasValue && route is not null)
                        billingUsage.ProviderCostPolicy = route.BillingPolicy;
                    else
                        ApplyProviderBillingPolicy(context, billingUsage, includeAggregateReportedCost: !iteration.HasValue);
                    // The calculator accepts trusted quotes before consulting the catalog.
                    // Otherwise a name lookup would silently price the original alias again.
                    if (route is { MissingSelectedPrice: true } && !billingUsage.TryGetTrustedProviderCost(out _, out _))
                    {
                        failures.Add(label + (route.ProviderId is null ? ChatBillingRoute.Unavailable :
                            $"Selected provider mapping {route.SelectedMappingId} has no model cost or trusted quote"));
                        return 0m;
                    }
                    var callCost = modelCostId is int id
                        ? await costCalculationService.CalculateCostByIdAsync(id, billingUsage)
                        : await costCalculationService.CalculateCostAsync(model, billingUsage);
                    if (!string.IsNullOrEmpty(billingUsage.PricingFallbackReason))
                        fallbackReasons.Add(label + billingUsage.PricingFallbackReason);
                    return callCost;
                }
                catch (Exception exception)
                {
                    failures.Add(label + exception.Message);
                    return 0m;
                }
            }

            var cost = await BillingCostComposition.CalculateProviderCostAsync(snapshot.ProviderCalls, usage, CalculateCallAsync);
            var result = new ProviderPricingEvidence(failures.Count == 0 ? cost : null,
                string.Join("; ", fallbackReasons), failures.Count == 0 ? null : string.Join("; ", failures), cost);
            accounting.RecordProviderPricing(result);
            return result;
        }
        catch (Exception exception)
        {
            var result = new ProviderPricingEvidence(null, FailureReason: exception.Message);
            accounting.RecordProviderPricing(result);
            return result;
        }
    }

    public static void ApplyProviderBillingPolicy(
        HttpContext context, Usage usage, bool includeAggregateReportedCost = true,
        IReadOnlyList<ProviderCallUsage>? providerCalls = null)
    {
        if (context.Features.Get<ChatBillingRoute>() is { } route)
            usage.ProviderCostPolicy = route.HasMultipleMappings ? null : route.BillingPolicy;
        else if (context.Items.TryGetValue(HttpContextKeys.ProviderBillingPolicy, out var policyValue) &&
            policyValue is ProviderCostBillingPolicy policy)
            usage.ProviderCostPolicy = policy;

        // AggregateUsage sums the quotes it has. A partial sum cannot explain a bill
        // that also includes calls priced from the catalog.
        if (providerCalls is { Count: > 0 })
        {
            if (providerCalls.Any(call => call.Usage.ProviderReportedCostUsd is null or < 0m))
                usage.ProviderCostPolicy = null;
            return;
        }

        // Only aggregate-only accounting may read the aggregate reported-cost side channel.
        if (includeAggregateReportedCost && usage.ProviderReportedCostUsd is null &&
            context.Items.TryGetValue(HttpContextKeys.ProviderReportedCost, out var costValue) &&
            costValue is decimal reportedCost)
            usage.ProviderReportedCostUsd = reportedCost;
    }
}
