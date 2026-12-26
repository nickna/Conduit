using ConduitLLM.Core.Services;
using ConduitLLM.Persistence;

namespace ConduitLLM.Tests.Core.Services;

[Trait("Category", "Unit")]
public sealed class FrozenBatchPricingTests
{
    private static readonly BatchPricingSnapshot Prices = new(4, 10, .5m, 1, 6, ReasoningPerMillion: 15);

    [Fact]
    public void CacheAndReasoningAreDisjointSubsetsOfTheReportedTotals()
    {
        var evidence = new BatchItemUsage(1000, 500, 200, 100, ReasoningTokens: 300);
        var expected = (700 * 4 + 200 * 1 + 100 * 6 + 200 * 10 + 300 * 15) * .5m / 1_000_000m;
        Assert.Equal(expected, CostCalculationService.CalculateBatchCost(Prices, evidence));
        Assert.Equal((1000 * 6 + 500 * 15) * .5m / 1_000_000m,
            CostCalculationService.EstimateBatchChargeBound(Prices, 1000, 500));
    }

    [Fact]
    public void FrozenPlanSurvivesSerializationAndDiscountsBothTheHoldAndTheSettlement()
    {
        var original = new BatchPricingSnapshot(4m, 4m, .5m, SubscriptionDiscountPctV1: 25);
        var contract = BatchAccountingJsonContext.Default.BatchPricingSnapshot;
        var frozen = System.Text.Json.JsonSerializer.Deserialize(
            System.Text.Json.JsonSerializer.Serialize(original, contract), contract)!;
        Assert.Equal(original, frozen);
        var usage = new BatchItemUsage(400000, 100000);
        Assert.Equal(.75m, CostCalculationService.EstimateBatchChargeBound(frozen, 400000, 100000));
        Assert.Equal(.75m, CostCalculationService.CalculateBatchCost(frozen, usage));
        Assert.Equal(1.50m, CostCalculationService.CompareStandardBatchCost(frozen, usage, false));
        Assert.Equal(1m, CostCalculationService.CalculateBatchCost(
            frozen with { SubscriptionDiscountPctV1 = null }, usage));
        Assert.Throws<InvalidDataException>(() => CostCalculationService.CalculateBatchCost(
            frozen with { SubscriptionDiscountPctV1 = 100 }, usage));
    }

    [Fact]
    public void TrustedFinalChargesIncludeMarkupOnceAndNeverReceiveASecondDiscount()
    {
        var trusted = Prices with { TrustProviderCost = true, ProviderCostMarkup = 1.25m };
        var evidence = new BatchItemUsage(500, 100, ProviderReportedCost: .00123456789m);
        Assert.Equal(.00123456789m * 1.25m, CostCalculationService.CalculateBatchCost(trusted, evidence));
        Assert.Equal(0m, CostCalculationService.CalculateBatchCost(trusted, evidence with { ProviderReportedCost = 0 }));
        Assert.Equal((500 * 6 + 100 * 15) * 1.25m / 1_000_000m,
            CostCalculationService.EstimateBatchChargeBound(trusted, 500, 100));
        var regular = evidence with { ReasoningTokens = 0 };
        Assert.Equal(.0015m, CostCalculationService.CalculateBatchCost(Prices, regular));
        Assert.Equal(.0015m, CostCalculationService.CalculateBatchCost(trusted, regular with { ProviderReportedCost = null }));
        Assert.Equal((500 * 6 + 100 * 15) * .5m / 1_000_000m,
            CostCalculationService.EstimateBatchChargeBound(trusted with { ProviderCostMarkup = .2m }, 500, 100));
    }

    [Fact]
    public void MissingDifferentialEvidenceRequiresReconciliationAndZeroIsExplicit()
    {
        Assert.Throws<InvalidDataException>(() => CostCalculationService.CalculateBatchCost(Prices, new(5, 2)));
        Assert.Equal(0m, CostCalculationService.CalculateBatchCost(Prices, new(0, 0)));
        Assert.Equal(.00002m, CostCalculationService.CalculateBatchCost(Prices with { ReasoningPerMillion = null }, new(5, 2)));
        foreach (var invalid in new BatchItemUsage[]
        {
            new(-1, 0), new(3, 0, 2, 2), new(5, 1, ReasoningTokens: 2),
            new(5, 0, ProviderReportedCost: -1), new(1, 0, int.MaxValue, int.MaxValue)
        })
            Assert.Throws<InvalidDataException>(() => CostCalculationService.CalculateBatchCost(Prices, invalid));
    }

    [Fact]
    public void ActualProviderAmountIsPreservedUntilRoundingAndCannotOverflowTheLog()
    {
        var trusted = Prices with { TrustProviderCost = true };
        var fits = BatchAmountLimits.MaxItem + .000000004m;
        Assert.Equal(fits, CostCalculationService.CalculateBatchCost(trusted, new(1, 1, ProviderReportedCost: fits)));
        Assert.Throws<InvalidDataException>(() => CostCalculationService.CalculateBatchCost(trusted,
            new(1, 1, ProviderReportedCost: BatchAmountLimits.MaxItem + .000000005m)));
    }

    [Fact]
    public void UniformInputPricesDoNotStackCacheDiscounts()
    {
        var uniform = new BatchPricingSnapshot(4, 8, .5m, 4, 4);
        Assert.Equal(.002m, CostCalculationService.CalculateBatchCost(uniform, new(1000, 0, 900, 100)));
        Assert.Equal(.002m, CostCalculationService.CalculateBatchCost(new(4, 8, .5m), new(1000, 0, 900, 100)));
    }

    [Fact]
    public void StandardComparisonRequiresFrozenOrdinaryRatesAndFullUsage()
    {
        var flat = new BatchPricingSnapshot(4, 8, .5m, 4, 4);
        var tokens = new BatchItemUsage(1000, 0, 900, 100);
        Assert.Null(CostCalculationService.CompareStandardBatchCost(flat, tokens, true));
        Assert.Equal(.0018m, CostCalculationService.CompareStandardBatchCost(flat with
            { StandardCacheRates = new(1m, 9m) }, tokens, true));
        Assert.Equal(.004m, CostCalculationService.CompareStandardBatchCost(flat with
            { StandardCacheRates = new(null, null) }, tokens, true));
        Assert.Equal(.004m, CostCalculationService.CompareStandardBatchCost(flat, new(1000, 0), true));
        Assert.Null(CostCalculationService.CompareStandardBatchCost(flat with { TrustProviderCost = true },
            new(1000, 0, ProviderReportedCost: .001m), false));
    }
}
