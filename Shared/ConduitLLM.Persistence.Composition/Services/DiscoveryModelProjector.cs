using ConduitLLM.Configuration;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Models;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ConduitLLM.Core.Services;

/// <summary>
/// Owns the database query, capability filtering, and service-neutral projection shared by live
/// discovery, cache warming, and administrative previews. Each HTTP service owns its wire dialect.
/// </summary>
public static class DiscoveryModelProjector
{
    public static async Task<IReadOnlyList<DiscoveredModelDto>> ProjectAsync(
        ConduitDbContext context,
        string? capability,
        bool includePricing,
        ILogger logger,
        CancellationToken cancellationToken = default, TimeProvider? clock = null)
    {
        var modelMappings = await context.ModelProviderMappings
            .Include(mapping => mapping.Provider)
            .Include(mapping => mapping.ModelProviderTypeAssociation)
                .ThenInclude(association => association.Model)
                    .ThenInclude(model => model.Series)
            .Include(mapping => mapping.ModelProviderTypeAssociation)
                .ThenInclude(association => association.ModelCost)
            .AsNoTracking()
            .Where(mapping =>
                mapping.IsEnabled &&
                mapping.Provider != null &&
                mapping.Provider.IsEnabled)
            .ToListAsync(cancellationToken);

        logger.LogDebug(
            "Found {Count} enabled model mappings for discovery (capability filter: {Capability})",
            modelMappings.Count,
            DiscoveryCapabilities.CanonicalName(capability) ?? "all");

        var models = new List<DiscoveredModelDto>();
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var matches = DiscoveryCapabilities.Predicate(capability);
        foreach (var mapping in modelMappings)
        {
            var association = mapping.ModelProviderTypeAssociation;
            var model = association?.Model;
            if (association is null || model is null)
            {
                logger.LogWarning("Model mapping {ModelAlias} has no model data", mapping.ModelAlias);
                continue;
            }

            var capabilities = ModelCapabilityResolver.Resolve(model, association);
            var maxInputTokens = capabilities.MaxInputTokens ?? 0;
            var maxOutputTokens = capabilities.MaxOutputTokens ?? 0;
            var projection = DiscoveryCapabilities.Project(capabilities, mapping.Provider?.ProviderType,
                toolUse: capabilities.SupportsFunctionCalling,
                maxTokens: maxInputTokens + maxOutputTokens, maxOutputTokens: maxOutputTokens);
            if (!matches(projection)) continue;

            models.Add(new DiscoveredModelDto(
                mapping.ModelAlias,
                mapping.Provider?.ProviderType.ToString().ToLowerInvariant(),
                mapping.ModelAlias,
                model.Description ?? string.Empty,
                model.ModelCardUrl ?? string.Empty,
                maxInputTokens + maxOutputTokens,
                maxInputTokens,
                maxOutputTokens,
                model.TokenizerType.ToString().ToLowerInvariant(),
                capabilities.InputModalities ?? [],
                capabilities.OutputModalities ?? [],
                capabilities.CapabilitySource.ToString().ToLowerInvariant(),
                capabilities.CapabilitiesLastVerifiedAt,
                model.ModelParameters ?? model.Series?.Parameters ?? "{}",
                projection,
                includePricing ? BuildPricing(association.ModelCost, now) : null)
                { PricingRefreshAt = includePricing ? association.ModelCost?.NextTransitionAfter(now) : null });
        }

        return models;
    }

    private static DiscoveryModelPricingDto? BuildPricing(ModelCost? cost, DateTime now)
    {
        if (cost?.IsEffectiveAt(now) != true) return null;

        return new DiscoveryModelPricingDto(
            cost.PricingModel.ToString().ToLowerInvariant(),
            cost.InputCostPerMillionTokens,
            cost.OutputCostPerMillionTokens,
            cost.CachedInputCostPerMillionTokens,
            cost.EmbeddingCostPerMillionTokens,
            "USD");
    }
}
