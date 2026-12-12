using System.Diagnostics;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.Constants;
using ConduitLLM.Gateway.Metrics;

namespace ConduitLLM.Gateway.UsageTracking;

internal static class ChatProviderRouting
{
    internal const string Unavailable = "Selected provider route metadata is unavailable for billing";

    // Existing diagnostics and non-chat middleware consume these keys. Replace the
    // entire projection, including nulls, so no field survives a provider switch.
    private static void Publish(HttpContext context, ProviderBillingRoute route, Activity? activity)
    {
        Set("ProviderId", route.ProviderId);
        Set("ProviderType", route.ProviderType);
        Set(HttpContextKeys.ModelCostId, route.ModelCostId);
        Set(HttpContextKeys.ProviderBillingPolicy, route.Policy);
        context.Items[HttpContextKeys.PromptCachingEligible] = route.PromptCachingEligible;
        activity?.SetTag("gateway.provider_id", route.ProviderId);
        activity?.SetTag("gateway.provider_type", route.ProviderType?.ToString());

        void Set(string key, object? value)
        {
            if (value is null) context.Items.Remove(key);
            else context.Items[key] = value;
        }
    }

    public static async Task PopulateAliasAsync(HttpContext context, IModelProviderMappingService mappings,
        string alias, Activity? activity = null)
    {
        var mapping = await mappings.GetMappingByModelAliasAsync(alias);
        if (mapping is not null)
            Publish(context, ProviderBillingRoute.From(mapping), activity);
    }

    public static async Task CaptureSelectedAsync(HttpContext context, ChatCompletionRequest request,
        IModelProviderMappingService mappings, ILogger logger)
    {
        if (request.SelectedMappingId is not int id) return;

        var accounting = context.GetOrCreateRequestAccountingContext();
        var snapshot = accounting.Snapshot();
        var route = snapshot.ProviderRoute;
        if (route?.MappingId != id)
        {
            // A client factory can choose an ID before admission rejects the invocation.
            if (snapshot.ProviderInvocations?.Count is not > 0 && snapshot.Reservation?.InvocationStarted != true &&
                snapshot.ProviderUsage is null && snapshot.ProviderToolUsage is null && snapshot.ProviderCalls.Count == 0)
                return;

            // Alternate client factories can supply just the selected ID. A failed
            // lookup after dispatch must never fall back to the provisional alias.
            try
            {
                var mapping = await mappings.GetMappingByIdAsync(id);
                if (mapping is null || mapping.Id != id)
                    throw new InvalidOperationException(Unavailable);
                route = ProviderBillingRoute.From(mapping);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to capture selected provider mapping {MappingId} after invocation", id);
                route = new ProviderBillingRoute(id, null, null, null, null, false);
                accounting.MarkIndeterminate(Unavailable);
            }
            accounting.RecordProviderRoute(route);
        }

        Publish(context, route, Activity.Current);
        context.Items[HttpContextKeys.ModelProviderMappingId] = id;
        context.Items[HttpContextKeys.RoutingAffinityUsed] = request.RoutingAffinityUsed;
        context.Items[HttpContextKeys.RoutingDecisionReason] = request.RoutingDecisionReason;
        context.Items[HttpContextKeys.RoutingFailoverCount] = request.RoutingFailoverCount;
        context.Items[HttpContextKeys.PromptCachingPolicyApplied] = request.PromptCachingIntent is not null;
        PromptCachingMetrics.RecordRouting(request.Model, route.ProviderType?.ToString() ?? "unknown",
            id, request.RoutingDecisionReason ?? "unknown", request.RoutingFailoverCount);
    }
}
