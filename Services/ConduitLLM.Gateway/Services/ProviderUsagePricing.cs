using System.Text.Json;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Configuration;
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

    // Price hosted tools with the provider that executed them, even when the
    // final invocation used a different route.
    private static IEnumerable<(ProviderType? Provider, ToolUsageData Usage)> ToolCharges(
        HttpContext context, RequestAccountingSnapshot snapshot, ToolUsageData usage)
    {
        if (snapshot.HasMultipleRoutes)
        {
            if (snapshot.InvocationTools is not { Count: > 0 } tools)
            {
                // Aggregate tool evidence cannot be assigned to the final provider.
                yield return (null, usage);
                yield break;
            }
            foreach (var (invocation, hosted) in tools.OrderBy(entry => entry.Key))
                yield return (snapshot.RouteFor(invocation)?.ProviderType, ToToolUsageData(hosted));
            yield break;
        }

        if (snapshot.ProviderRoute is { } route)
            yield return (route.ProviderType, usage);
        else
            yield return (Enum.TryParse<ProviderType>(context.Items["ProviderType"]?.ToString(), true, out var parsed)
                ? parsed : ProviderType.OpenAI, usage);
    }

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
        var known = 0m;
        var failures = new List<string>();
        var missing = new List<string>();
        string? usageJson = null;
        try
        {
            usageJson = snapshot.ProviderRoute is { ProviderType: null }
                ? ToolCostCalculationService.SerializeToolUsageSnapshot(usage)
                : toolCostCalculationService.SerializeToolUsage(usage);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            failures.Add(ex.Message);
        }

        foreach (var (provider, group) in ToolCharges(context, snapshot, usage))
        {
            if (provider is null)
            {
                failures.Add(ChatProviderRouting.Unavailable);
                continue;
            }
            try
            {
                var cost = await toolCostCalculationService.CalculateToolCostsAsync(group, provider.Value);
                if (cost.Failed) failures.Add("Provider-hosted tool pricing failed");
                else known += cost.TotalCost;
                missing.AddRange(cost.UnconfiguredToolNames);
            }
            catch (ToolCostCalculationException ex)
            {
                known += ex.KnownCost;
                missing.AddRange(ex.UnconfiguredToolNames);
                failures.Add(ex.Message);
            }
            catch (Exception ex) when (ex is InvalidOperationException or OverflowException or TimeoutException)
            {
                // Preserve charges from the remaining invocations for reconciliation.
                failures.Add(ex.Message);
            }
        }

        var reason = failures.Count > 0 ? string.Join("; ", failures)
            : snapshot.HasIncompleteProviderToolUsage ? ProviderToolPricingEvidence.IncompleteStreamingUsageReason : null;
        var result = new ProviderToolPricingEvidence(reason is null ? known : null, usageJson, reason,
            missing.Count > 0 ? string.Join(", ", missing.Distinct(StringComparer.Ordinal)) : null, known);
        accounting.RecordProviderToolPricing(result);
        return result;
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
            async Task<decimal> CalculateCallAsync(int? iteration, Usage callUsage)
            {
                var label = iteration.HasValue ? $"iteration {iteration}: " : string.Empty;
                var route = iteration is int ordinal ? snapshot.RouteFor(ordinal) : snapshot.ProviderRoute;
                if ((route is null && snapshot.ProviderRoute is not null) ||
                    (!iteration.HasValue && snapshot.HasMultipleRoutes))
                {
                    failures.Add(label + ChatProviderRouting.Unavailable);
                    return 0m;
                }
                try
                {
                    var billingUsage = callUsage.CopyForBilling();
                    ApplyProviderBillingPolicy(context, billingUsage, !iteration.HasValue, route);
                    var modelCostId = route is null ? context.Items[HttpContextKeys.ModelCostId] as int? : route.ModelCostId;
                    decimal callCost;
                    if (modelCostId is int id)
                        callCost = await costCalculationService.CalculateCostByIdAsync(id, billingUsage);
                    else if (route is null)
                        callCost = await costCalculationService.CalculateCostAsync(model, billingUsage);
                    else if (route.Policy?.PriceReportedCost(billingUsage.ProviderReportedCostUsd) is decimal reported)
                        callCost = reported;
                    else
                    {
                        // Looking up the alias here could pick a different provider's rate.
                        failures.Add(label + (route.ProviderId is null ? ChatProviderRouting.Unavailable
                            : $"No price available for selected provider mapping {route.MappingId}"));
                        return 0m;
                    }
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
        HttpContext context, Usage usage, bool includeAggregateReportedCost = true, ProviderBillingRoute? route = null)
    {
        if (route is not null)
            usage.ProviderCostPolicy = route.Policy;
        else if (context.Items.TryGetValue(HttpContextKeys.ProviderBillingPolicy, out var policyValue) &&
            policyValue is ProviderCostBillingPolicy policy)
            usage.ProviderCostPolicy = policy;

        // Only aggregate-only accounting may read the aggregate reported-cost side channel.
        if (includeAggregateReportedCost && usage.ProviderReportedCostUsd is null &&
            context.Items.TryGetValue(HttpContextKeys.ProviderReportedCost, out var costValue) &&
            costValue is decimal reportedCost)
            usage.ProviderReportedCostUsd = reportedCost;
    }
}
