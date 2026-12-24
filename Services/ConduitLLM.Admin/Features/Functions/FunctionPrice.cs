using System.Text.Json;

using ConduitLLM.Functions.Entities;
using ConduitLLM.Functions.Enums;
using ConduitLLM.Functions.Interfaces;
using ConduitLLM.Functions.Serialization;

namespace ConduitLLM.Admin.Endpoints;

/// <summary>Validate the complete price before saving the price and its mappings in one EF write.</summary>
internal static class FunctionPrice
{
    internal static async Task<string?> ValidateAndAssignAsync(
        FunctionCost price, int[]? assignments, IFunctionConfigurationRepository configurations)
    {
        if (string.IsNullOrWhiteSpace(price.CostName))
            return "Enter a price name.";
        if (price.ExpiryDate <= price.EffectiveDate)
            return "The expiry date must be after the effective date.";

        var selected = assignments?.ToHashSet() ?? price.FunctionMappings
            .Where(mapping => mapping.IsActive).Select(mapping => mapping.FunctionConfigurationId).ToHashSet();
        if (selected.Count > 0)
        {
            var matches = await configurations.GetByIdsAsync([.. selected]);
            if (matches.Count != selected.Count || matches.Any(item =>
                item.ProviderType != price.ProviderType || (price.Purpose.HasValue && item.Purpose != price.Purpose)))
                return "Select existing configurations with the same provider and a matching purpose.";
        }

        if (price.IsActive && !HasValidRate(price))
            return "Enter a non-negative rate in the selected model's units or a valid pricing configuration for the provider.";

        if (assignments is not null)
        {
            // Reuse inactive rows to preserve the unique (configuration, price) pair.
            foreach (var mapping in price.FunctionMappings)
                mapping.IsActive = selected.Remove(mapping.FunctionConfigurationId);
            foreach (var id in selected)
                price.FunctionMappings.Add(new FunctionCostMapping { FunctionConfigurationId = id });
        }
        return null;
    }

    private static bool HasValidRate(FunctionCost price)
    {
        try
        {
            return price.PricingModel switch
            {
                FunctionPricingModel.FlatRate => ValidAmount(price.CostPerExecution),
                FunctionPricingModel.PerResult => ValidAmount(price.CostPerResult),
                FunctionPricingModel.PerToken => ValidAmount(price.CostPerToken),
                FunctionPricingModel.TimeBased => ValidAmount(price.CostPerMinute),
                FunctionPricingModel.Tiered => price.TieredPricing is { } tiers && ValidTiers(tiers),
                FunctionPricingModel.Hybrid => price.PricingConfiguration is { } json && ValidHybrid(price, json),
                _ => false
            };
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // The four scalar unit prices are decimal(18,8). Never silently round a positive price to zero.
    private static bool ValidAmount(decimal? value) =>
        value is >= 0m and < 10_000_000_000m && decimal.Round(value.Value, 8) == value;

    private static bool ValidTiers(string json)
    {
        var config = JsonSerializer.Deserialize(json, FunctionsJsonContext.Default.TieredPricingConfig);
        if (config?.Tiers is not { Count: > 0 } || config.BillingUnit != "result")
            return false;
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("tiers", out var tiers) || tiers.ValueKind != JsonValueKind.Array ||
            tiers.EnumerateArray().Any(tier => tier.ValueKind != JsonValueKind.Object ||
                !tier.TryGetProperty("costPerUnit", out _)))
            return false;

        var previousMax = 0;
        foreach (var tier in config.Tiers)
        {
            if (previousMax == int.MaxValue)
                return false;
            var min = tier.MinThreshold ?? previousMax + 1;
            if (tier.CostPerUnit < 0m || min < 0 || Math.Max(1, min) <= previousMax || tier.MaxThreshold < Math.Max(1, min))
                return false;
            previousMax = tier.MaxThreshold ?? int.MaxValue;
        }
        return true;
    }

    private static bool ValidHybrid(FunctionCost price, string json)
    {
        var context = FunctionsJsonContext.Default;
        switch (price.ProviderType)
        {
            case FunctionProviderType.Exa:
                // Exa's runtime model defaults omitted decimals to zero. Require an explicit rate,
                // including for any zero-priced dimension, when accepting new configurations.
                _ = JsonSerializer.Deserialize(json, context.ExaHybridPricingConfig);
                using (var document = JsonDocument.Parse(json))
                {
                    var root = document.RootElement;
                    var hasExtractionRates = HasRate(root, "contentExtractionCosts", "text")
                        && HasRate(root, "contentExtractionCosts", "highlights")
                        && HasRate(root, "contentExtractionCosts", "summary");
                    var hasSearchRates = HasRate(root, "searchCosts", "neural", "tier1", "cost")
                        && HasRate(root, "searchCosts", "neural", "tier2", "cost")
                        && HasRate(root, "searchCosts", "keyword", "cost");
                    var hasRetrievalRate = HasRate(root, "contentRetrievalCosts", "costPer1000Pages");
                    return hasExtractionRates
                        && (price.Purpose == FunctionPurpose.ContentRetrieval || hasSearchRates)
                        && (price.Purpose == FunctionPurpose.Search || hasRetrievalRate);
                }
            case FunctionProviderType.Tavily:
                return JsonSerializer.Deserialize(json, context.TavilySearchPricingConfig) is
                    { CostPerCredit: >= 0, BasicSearchCredits: >= 0, AdvancedSearchCredits: >= 0,
                      AutoParametersCredits: not < 0, AnswerGenerationCost: not < 0, CostPerImage: not < 0 };
            case FunctionProviderType.Perplexity:
                return JsonSerializer.Deserialize(json, context.PerplexityHybridPricingConfig) is
                    { BaseRequestCost: >= 0, InputTokenCostPerMillion: >= 0, OutputTokenCostPerMillion: >= 0 };
            default:
                return false;
        }
    }

    private static bool HasRate(JsonElement current, params string[] path)
    {
        foreach (var name in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(name, out current))
                return false;
        }
        return current.ValueKind == JsonValueKind.Number && current.TryGetDecimal(out var value) && value >= 0;
    }
}
