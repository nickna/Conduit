using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.Constants;
using ConduitLLM.Gateway.Metrics;
using Microsoft.EntityFrameworkCore.Storage;
using StackExchange.Redis;

namespace ConduitLLM.Gateway.UsageTracking;

internal static class ChatProviderRouting
{
    internal const string Unavailable = "Selected provider route metadata is unavailable for billing";

    internal static bool IsLookupFailure(Exception error) => error is DbException or RetryLimitExceededException
        or RedisException or TimeoutException or InvalidOperationException or JsonException;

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

    public static async Task PopulateAliasAsync(HttpContext context, IModelProviderMappingReader mappings,
        string alias, Activity? activity = null)
    {
        var mapping = await mappings.GetMappingByModelAliasAsync(alias);
        if (mapping is not null)
            Publish(context, ProviderBillingRoute.From(mapping), activity);
    }

    public static async Task CaptureSelectedAsync(HttpContext context, ChatCompletionRequest request,
        IModelProviderMappingReader mappings, ILogger logger)
    {
        if (request.SelectedMappingId is not int id)
        {
            if (request.PromptCachingIntent is not null)
            {
                context.Items[HttpContextKeys.PromptCachingEligible] = true;
                context.Items[HttpContextKeys.PromptCachingPolicyApplied] = true;
            }
            return;
        }

        var accounting = context.GetOrCreateRequestAccountingContext();
        var snapshot = accounting.Snapshot();
        if (snapshot.ProviderRoute is { } current && current.MappingId == id)
        {
            PublishSelected(context, request, current);
            return;
        }

        // A client factory can choose an ID before admission rejects the invocation.
        if (snapshot.ProviderInvocations?.Count is not > 0 && snapshot.Reservation?.InvocationStarted != true &&
            snapshot.ProviderUsage is null && snapshot.ProviderToolUsage is null && snapshot.ProviderCalls.Count == 0)
            return;

        // Alternate client factories can supply IDs without a dispatch snapshot.
        // Resolve each distinct ID once, including earlier agentic calls after a switch.
        var calls = request.ProviderCallMappings;
        var switched = calls?.Values.Any(mappingId => mappingId != id) == true;
        Dictionary<int, ProviderBillingRoute>? previous = switched ? new() : null;
        ProviderBillingRoute? route = null;
        try
        {
            route = await ResolveAsync(id);
            if (previous is not null)
            {
                foreach (var mappingId in calls!.Values)
                    if (mappingId != id && !previous.ContainsKey(mappingId))
                        previous.Add(mappingId, await ResolveAsync(mappingId));
            }
        }
        finally
        {
            // Even when cancellation or an unexpected error propagates, settlement
            // must never use the provisional alias for a dispatched request.
            route ??= Missing(id);
            if (previous is not null)
            {
                foreach (var (invocation, mappingId) in calls!)
                    accounting.RecordProviderRoute(mappingId == id ? route
                        : previous.GetValueOrDefault(mappingId) ?? Missing(mappingId), invocation);
            }
            accounting.RecordProviderRoute(route);
            PublishSelected(context, request, route);
        }

        async Task<ProviderBillingRoute> ResolveAsync(int mappingId)
        {
            try
            {
                var mapping = await mappings.GetMappingByIdAsync(mappingId);
                if (mapping?.Id == mappingId)
                    return ProviderBillingRoute.From(mapping);
                logger.LogError("Selected provider mapping {MappingId} was unavailable after invocation", mappingId);
            }
            catch (Exception ex) when (IsLookupFailure(ex))
            {
                logger.LogError(ex, "Failed to capture selected provider mapping {MappingId} after invocation", mappingId);
            }
            return Missing(mappingId);
        }

        ProviderBillingRoute Missing(int mappingId)
        {
            accounting.MarkIndeterminate(Unavailable);
            return new ProviderBillingRoute(mappingId, null, null, null, null, false);
        }
    }

    private static void PublishSelected(HttpContext context, ChatCompletionRequest request, ProviderBillingRoute route)
    {
        Publish(context, route, Activity.Current);
        context.Items[HttpContextKeys.ModelProviderMappingId] = route.MappingId;
        context.Items[HttpContextKeys.RoutingAffinityUsed] = request.RoutingAffinityUsed;
        context.Items[HttpContextKeys.RoutingDecisionReason] = request.RoutingDecisionReason;
        context.Items[HttpContextKeys.RoutingFailoverCount] = request.RoutingFailoverCount;
        context.Items[HttpContextKeys.PromptCachingPolicyApplied] = request.PromptCachingIntent is not null;
        PromptCachingMetrics.RecordRouting(request.Model, route.ProviderType?.ToString() ?? "unknown",
            route.MappingId, request.RoutingDecisionReason ?? "unknown", request.RoutingFailoverCount);
    }
}
