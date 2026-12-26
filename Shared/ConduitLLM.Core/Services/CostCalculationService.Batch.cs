using ConduitLLM.Core.Models;
using ConduitLLM.Persistence;

namespace ConduitLLM.Core.Services;

public partial class CostCalculationService
{
    /// <summary>
    /// Price one normalized item without consulting mutable routing or price records.
    /// The caller rounds this amount once at ledger precision, then sums the logged amounts.
    /// </summary>
    public static decimal CalculateBatchCost(BatchPricingSnapshot prices, BatchItemUsage evidence) =>
        // RequestLogs.Cost stores the final customer charge. Raw provider evidence has its own limit.
        CheckLogRange(BatchCustomerPrice(prices, PriceBatchUsage(prices, evidence, standardComparison: false)));

    // Keep the original reported amount and cache / batch multipliers independently auditable.
    private static decimal BatchCustomerPrice(BatchPricingSnapshot prices, decimal amount) =>
        prices.SubscriptionDiscountPctV1 is int discount
            ? SubscriptionTierPolicy.DiscountV1(amount, discount)
            : amount;

    /// <summary>What the same item would cost at the frozen standard token rates. Returns null when the counterfactual is unknown.</summary>
    public static decimal? CompareStandardBatchCost(BatchPricingSnapshot prices, BatchItemUsage evidence, bool uniformBatchCache)
    {
        // A provider's authoritative batch quote does not establish its synchronous quote.
        if (prices.TrustProviderCost && evidence.ProviderReportedCost.HasValue) return null;
        if (uniformBatchCache && (evidence.CachedInputTokens > 0 || evidence.CacheWriteTokens > 0))
        {
            // Older Groq snapshots only saved the flat batch input rate.
            if (prices.StandardCacheRates is not { } cache) return null;
            prices = prices with { CachedInputPerMillion = cache.ReadPerMillion, CacheWritePerMillion = cache.WritePerMillion };
        }
        var standard = PriceBatchUsage(prices, evidence, standardComparison: true);
        return decimal.Round(BatchCustomerPrice(prices, standard), 8, MidpointRounding.AwayFromZero);
    }

    private static decimal PriceBatchUsage(BatchPricingSnapshot prices, BatchItemUsage evidence, bool standardComparison)
    {
        ValidateBatchRates(prices);
        if (evidence.InputTokens < 0 || evidence.OutputTokens < 0 || evidence.CachedInputTokens < 0 ||
            evidence.CacheWriteTokens < 0 || (long)evidence.CachedInputTokens + evidence.CacheWriteTokens > evidence.InputTokens ||
            evidence.ReasoningTokens is < 0 || evidence.ReasoningTokens > evidence.OutputTokens ||
            evidence.ProviderReportedCost < 0)
            throw new InvalidDataException("Invalid batch usage evidence.");

        var usage = new Usage
        {
            IsBatch = true,
            PromptTokens = evidence.InputTokens,
            CompletionTokens = evidence.OutputTokens,
            CachedInputTokens = evidence.CachedInputTokens,
            CachedWriteTokens = evidence.CacheWriteTokens,
            ReasoningTokens = evidence.ReasoningTokens,
            ProviderReportedCostUsd = evidence.ProviderReportedCost,
            ProviderCostPolicy = new()
            {
                TrustProviderReportedCost = prices.TrustProviderCost,
                MarkupMultiplier = prices.ProviderCostMarkup
            }
        };
        try
        {
            // An authoritative amount already includes the provider's batch and cache treatment.
            // Zero is a valid report. An estimate never reaches ProviderReportedCostUsd.
            if (TryBillProviderReportedCost(usage, "batch", null, out var reported)) return reported;
            if (prices.ReasoningPerMillion is decimal reasoning && reasoning != prices.OutputPerMillion &&
                evidence.OutputTokens > 0 && evidence.ReasoningTokens == null)
                throw new InvalidDataException("Separately priced reasoning requires a reported reasoning token count.");

            var rates = new TokenPricingRates
            {
                InputCostPerMillion = prices.InputPerMillion,
                OutputCostPerMillion = prices.OutputPerMillion,
                CachedInputCostPerMillion = prices.CachedInputPerMillion,
                CachedWriteCostPerMillion = prices.CacheWritePerMillion,
                ReasoningCostPerMillion = prices.ReasoningPerMillion
            };
            var amount = ApplyTokenPricing("batch", usage, rates, null).Total;
            return !standardComparison && usage.BatchDiscountEligible ? amount * prices.Multiplier : amount;
        }
        catch (OverflowException ex)
        {
            throw new InvalidDataException("The batch charge exceeds the supported monetary range.", ex);
        }
    }

    private static decimal CheckLogRange(decimal amount)
    {
        // Preserve the original amount for the caller's single rounding step. Never truncate
        // upstream evidence or clamp a charge to make it fit the request log.
        if (decimal.Round(amount, 8, MidpointRounding.AwayFromZero) > BatchAmountLimits.MaxItem)
            throw new InvalidDataException("The batch charge exceeds request log precision.");
        return amount;
    }

    /// <summary>
    /// Reserve for the most expensive input and output categories. With trusted provider billing,
    /// also cover the undiscounted configured rate times markup. A larger actual report requires
    /// reconciliation. The caller rounds each item's reservation upward before summing.
    /// </summary>
    public static decimal EstimateBatchChargeBound(BatchPricingSnapshot prices, int promptTokens, int outputTokens)
    {
        ValidateBatchRates(prices);
        if (promptTokens <= 0 || outputTokens <= 0)
            throw new InvalidDataException("Positive batch token bounds are required.");

        var input = Math.Max(prices.InputPerMillion,
            Math.Max(prices.CachedInputPerMillion ?? 0, prices.CacheWritePerMillion ?? 0));
        var output = Math.Max(prices.OutputPerMillion, prices.ReasoningPerMillion ?? 0);
        var multiplier = prices.TrustProviderCost
            ? Math.Max(prices.Multiplier, prices.ProviderCostMarkup) : prices.Multiplier;
        return BatchCustomerPrice(prices, (input * promptTokens + output * outputTokens) * multiplier / 1_000_000m);
    }

    private static void ValidateBatchRates(BatchPricingSnapshot prices)
    {
        if (prices.InputPerMillion <= 0 || prices.OutputPerMillion <= 0 || prices.Multiplier is <= 0 or >= 1 ||
            prices.CachedInputPerMillion < 0 || prices.CacheWritePerMillion < 0 || prices.ReasoningPerMillion < 0 ||
            prices.MaximumInputTokens is <= 0 || (prices.TrustProviderCost && prices.ProviderCostMarkup <= 0))
            throw new InvalidDataException("Invalid frozen batch pricing.");
    }
}
