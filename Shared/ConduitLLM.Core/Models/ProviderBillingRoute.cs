using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Services;

namespace ConduitLLM.Core.Models;

/// <summary>Immutable billing inputs for one provider attempt. No provider entity or credentials are retained.</summary>
public sealed record ProviderBillingRoute(
    int MappingId, int? ProviderId, ProviderType? ProviderType, int? ModelCostId,
    ProviderCostBillingPolicy? Policy, bool PromptCachingEligible)
{
    public static ProviderBillingRoute From(ModelProviderMapping mapping)
    {
        var provider = mapping.Provider;
        return new(mapping.Id, mapping.ProviderId, provider?.ProviderType,
            mapping.ModelProviderTypeAssociation?.ModelCostId,
            provider?.TrustProviderReportedCosts == true
                ? new ProviderCostBillingPolicy
                {
                    TrustProviderReportedCost = true,
                    MarkupMultiplier = provider.ProviderCostMarkupMultiplier
                }
                : null,
            provider is not null && PromptCachingCapabilityCatalog.IsEligible(
                provider.ProviderType.ToString(), mapping.ProviderModelId));
    }
}
