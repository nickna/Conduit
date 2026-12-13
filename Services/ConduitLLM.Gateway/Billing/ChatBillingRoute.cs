using System.Diagnostics;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Services;
using ConduitLLM.Gateway.Constants;
using ConduitLLM.Gateway.Metrics;
using ConduitLLM.Gateway.UsageTracking;

namespace ConduitLLM.Gateway.Billing;

/// <summary>
/// A request starts with provisional alias metadata. After routing, the selected mapping
/// replaces it as a unit, including nulls. Never retain the provider entity or credentials.
/// </summary>
internal sealed record ChatBillingRoute(
    int? SelectedMappingId,
    int? ProviderId,
    ProviderType? ProviderType,
    int? ModelCostId,
    ProviderCostBillingPolicy? BillingPolicy,
    bool PromptCachingEligible,
    bool PromptCachingPolicyApplied,
    bool AffinityUsed,
    string? DecisionReason,
    int FailoverCount)
{
    internal const string Unavailable = "Selected provider route metadata is unavailable for billing";
    private IReadOnlyDictionary<int, ChatBillingRoute>? EarlierRoutes { get; init; }
    internal bool HasMultipleMappings => EarlierRoutes is not null;
    internal bool MissingSelectedPrice => SelectedMappingId.HasValue && !ModelCostId.HasValue;
    internal ChatBillingRoute ForInvocation(int invocation) =>
        EarlierRoutes?.GetValueOrDefault(invocation) ?? this;

    public static async Task CaptureAliasAsync(HttpContext context, ChatCompletionRequest request,
        IModelProviderMappingService mappings, Activity? activity = null)
    {
        var mapping = await mappings.GetMappingByModelAliasAsync(request.Model);
        if (mapping is null) return;

        var route = FromMapping(mapping, null, request);
        route.Publish(context);
        activity?.SetTag("gateway.provider_id", route.ProviderId);
        activity?.SetTag("gateway.provider_type", route.ProviderType?.ToString());
    }

    public static async Task CaptureSelectedAsync(HttpContext context, ChatCompletionRequest request,
        IModelProviderMappingService mappings, ILogger logger)
    {
        if (request.SelectedMappingId is not int selected)
        {
            if (request.PromptCachingIntent is not null)
            {
                var provisional = context.Features.Get<ChatBillingRoute>() ?? FromMapping(null, null, request);
                context.Features.Set(provisional with { PromptCachingEligible = true, PromptCachingPolicyApplied = true });
            }
            return;
        }

        var route = await ResolveAsync(selected);
        if (request.ProviderCallMappings is { Count: > 0 } calls)
        {
            Dictionary<int, ChatBillingRoute>? earlier = null;
            foreach (var group in calls.Where(call => call.Value != selected).GroupBy(call => call.Value))
            {
                var previous = await ResolveAsync(group.Key);
                earlier ??= new();
                foreach (var call in group)
                    earlier[call.Key] = previous;
            }
            if (earlier is not null)
                route = route with { EarlierRoutes = earlier };
        }

        route.Publish(context);
        if (route.ProviderId is not null)
            PromptCachingMetrics.RecordRouting(request.Model, route.ProviderType?.ToString() ?? "unknown",
                selected, route.DecisionReason ?? "unknown", route.FailoverCount);

        async Task<ChatBillingRoute> ResolveAsync(int mappingId)
        {
            ModelProviderMapping? mapping = null;
            try
            {
                mapping = await mappings.GetMappingByIdAsync(mappingId);
            }
            catch (Exception ex)
            {
                // Preserve metered usage and the original provider/transport exception during finalization.
                logger.LogError(ex, "Could not read selected provider mapping {MappingId} for accounting", mappingId);
            }

            if (mapping is null)
                context.GetOrCreateRequestAccountingContext().MarkIndeterminate(Unavailable);
            return FromMapping(mapping, mappingId, request);
        }
    }

    private static ChatBillingRoute FromMapping(ModelProviderMapping? mapping, int? selected,
        ChatCompletionRequest request)
    {
        var provider = mapping?.Provider;
        return new ChatBillingRoute(
            selected, mapping?.ProviderId, provider?.ProviderType, mapping?.ModelProviderTypeAssociation?.ModelCostId,
            provider?.TrustProviderReportedCosts == true
                ? new ProviderCostBillingPolicy
                {
                    TrustProviderReportedCost = true,
                    MarkupMultiplier = provider.ProviderCostMarkupMultiplier
                }
                : null,
            provider is not null && PromptCachingCapabilityCatalog.IsEligible(
                provider.ProviderType.ToString(), mapping!.ProviderModelId),
            request.PromptCachingIntent is not null,
            request.RoutingAffinityUsed, request.RoutingDecisionReason, request.RoutingFailoverCount);
    }

    private void Publish(HttpContext context)
    {
        context.Features.Set(this);
        // Non-chat operations and preflight diagnostics still consume these common fields.
        Set("ProviderId", ProviderId);
        Set("ProviderType", ProviderType);
        Set(HttpContextKeys.ModelCostId, ModelCostId);
        Set(HttpContextKeys.ProviderBillingPolicy, BillingPolicy);

        void Set(string key, object? value)
        {
            if (value is null) context.Items.Remove(key);
            else context.Items[key] = value;
        }
    }
}
