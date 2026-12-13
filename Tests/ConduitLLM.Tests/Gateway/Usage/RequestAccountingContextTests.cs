using System.Text.Json;
using ConduitLLM.Configuration;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Gateway.Middleware;
using ConduitLLM.Gateway.UsageTracking;
using Microsoft.AspNetCore.Http;
using Moq;

namespace ConduitLLM.Tests.Http.Accounting;

public class RequestAccountingContextTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HostedTools_PreserveChargesAcrossProviderChanges(bool firstPriceFails)
    {
        var http = new DefaultHttpContext();
        var accounting = http.GetOrCreateRequestAccountingContext();
        var pricing = new Mock<IToolCostCalculationService>();
        foreach (var (invocation, provider) in new[] { (1, ProviderType.OpenRouter), (2, ProviderType.Groq) })
        {
            accounting.RecordProviderInvocation(invocation);
            accounting.RecordProviderRoute(new ProviderBillingRoute(invocation, invocation, provider, null, null, false));
            accounting.RecordProviderToolCallUsage(invocation, new ProviderToolUsage
            {
                Tools = [new ProviderToolUsageItem { ToolName = "browser_search", Count = invocation }]
            });
            var price = pricing.Setup(service => service.CalculateToolCostsAsync(
                It.Is<ToolUsageData>(u => u.Tools.Single().Count == invocation), provider));
            if (firstPriceFails && invocation == 1)
                price.ThrowsAsync(new InvalidOperationException("first price unavailable"));
            else
                price.ReturnsAsync(new ToolCostResult { TotalCost = invocation == 1 ? 0.01m : 0.03m });
        }

        var result = await ProviderUsagePricing.GetOrCalculateToolsAsync(http, pricing.Object);

        Assert.Equal(firstPriceFails ? null : (decimal?)0.04m, result.Cost);
        Assert.Equal(firstPriceFails ? 0.03m : 0.04m, result.KnownCost);
        Assert.Equal(firstPriceFails ? "first price unavailable" : null, result.FailureReason);
        Assert.Same(result, await ProviderUsagePricing.GetOrCalculateToolsAsync(http, pricing.Object));
        pricing.Verify(service => service.CalculateToolCostsAsync(It.IsAny<ToolUsageData>(), ProviderType.OpenRouter), Times.Once);
        pricing.Verify(service => service.CalculateToolCostsAsync(It.IsAny<ToolUsageData>(), ProviderType.Groq), Times.Once);
    }

    [Fact]
    public async Task HostedTools_SerializationFailureRetainsKnownCostForReconciliation()
    {
        var http = new DefaultHttpContext();
        http.GetOrCreateRequestAccountingContext().RecordProviderToolUsage(new ProviderToolUsage
            { Tools = [new ProviderToolUsageItem { ToolName = "browser_search", Count = 1 }] });
        var pricing = new Mock<IToolCostCalculationService>();
        pricing.Setup(x => x.SerializeToolUsage(It.IsAny<ToolUsageData>())).Throws(new JsonException("Invalid tool data"));
        pricing.Setup(x => x.CalculateToolCostsAsync(It.IsAny<ToolUsageData>(), ProviderType.OpenAI))
            .ReturnsAsync(new ToolCostResult { TotalCost = 0.03m });

        var evidence = await ProviderUsagePricing.GetOrCalculateToolsAsync(http, pricing.Object);

        Assert.Null(evidence.Cost);
        Assert.Equal(0.03m, evidence.KnownCost);
        Assert.Equal("Invalid tool data", evidence.FailureReason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HostedTools_CancellationDoesNotCacheAPricingFailure(bool duringSerialization)
    {
        var http = new DefaultHttpContext();
        var accounting = http.GetOrCreateRequestAccountingContext();
        accounting.RecordProviderToolUsage(new ProviderToolUsage
            { Tools = [new ProviderToolUsageItem { ToolName = "browser_search", Count = 1 }] });
        var pricing = new Mock<IToolCostCalculationService>();
        if (duringSerialization)
            pricing.Setup(x => x.SerializeToolUsage(It.IsAny<ToolUsageData>())).Throws(new OperationCanceledException());
        else
            pricing.Setup(x => x.CalculateToolCostsAsync(It.IsAny<ToolUsageData>(), ProviderType.OpenAI))
                .ThrowsAsync(new OperationCanceledException());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ProviderUsagePricing.GetOrCalculateToolsAsync(http, pricing.Object));
        Assert.Null(accounting.Snapshot().ProviderToolPricing);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MultipleRoutes_DoNotAttributeUnmatchedEvidenceToTheLastProvider(bool aggregateOnly)
    {
        var http = new DefaultHttpContext();
        var accounting = http.GetOrCreateRequestAccountingContext();
        var policy = new ProviderCostBillingPolicy { TrustProviderReportedCost = true };
        for (var i = 1; i <= 2; i++)
        {
            accounting.RecordProviderInvocation(i);
            accounting.RecordProviderRoute(new ProviderBillingRoute(i, i, ProviderType.OpenRouter, i, policy, false));
        }
        var usage = new Usage { ProviderReportedCostUsd = 0.02m };
        if (!aggregateOnly)
            accounting.RecordProviderCall(new ProviderCallUsage { Iteration = 3, Usage = usage });
        accounting.RecordProviderToolUsage(new ProviderToolUsage
            { Tools = [new ProviderToolUsageItem { ToolName = "browser_search", Count = 1 }] });
        var models = new Mock<ICostCalculationService>();
        var tools = new Mock<IToolCostCalculationService>();

        var modelPrice = await ProviderUsagePricing.GetOrCalculateAsync(http, "test", usage, models.Object);
        var toolPrice = await ProviderUsagePricing.GetOrCalculateToolsAsync(http, tools.Object);

        Assert.Null(modelPrice.Cost);
        Assert.Equal(0m, modelPrice.KnownCost);
        Assert.Null(toolPrice.Cost);
        Assert.Equal(0m, toolPrice.KnownCost);
        models.VerifyNoOtherCalls();
        tools.Verify(service => service.CalculateToolCostsAsync(It.IsAny<ToolUsageData>(), It.IsAny<ProviderType>()),
            Times.Never);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompletedStream_PromotesKnownToolPriceWithoutRepricing(bool estimated)
    {
        var http = new DefaultHttpContext();
        var accounting = http.GetOrCreateRequestAccountingContext();
        accounting.RecordProviderInvocation(1, streaming: true);
        accounting.RecordProviderToolCallUsage(1, new ProviderToolUsage
            { Tools = [new ProviderToolUsageItem { ToolName = "browser_search", Count = 1 }] });
        var pricing = new Mock<IToolCostCalculationService>();
        pricing.Setup(service => service.CalculateToolCostsAsync(It.IsAny<ToolUsageData>(), It.IsAny<ConduitLLM.Configuration.ProviderType>()))
            .ReturnsAsync(new ToolCostResult { TotalCost = 0.03m });
        var partial = await ProviderUsagePricing.GetOrCalculateToolsAsync(http, pricing.Object);
        Assert.Null(partial.Cost);
        Assert.Equal(0.03m, partial.KnownCost);

        if (estimated)
            accounting.RecordProviderUsage(new Usage { TotalTokens = 10 }, "test", UsageEvidenceSource.Estimated);
        else accounting.RecordProviderStreamCompleted(1);

        var complete = await ProviderUsagePricing.GetOrCalculateToolsAsync(http, pricing.Object);
        Assert.Equal(0.03m, complete.Cost);
        Assert.Null(complete.FailureReason);
        Assert.Null(partial.Cost);
        pricing.Verify(service => service.CalculateToolCostsAsync(It.IsAny<ToolUsageData>(),
            It.IsAny<ConduitLLM.Configuration.ProviderType>()), Times.Once());
    }

    [Fact]
    public void SnapshotCarriesTypedUsageTransportAndIndeterminateState()
    {
        var context = new RequestAccountingContext();
        var usage = new Usage { PromptTokens = 3, CompletionTokens = 4, TotalTokens = 7 };
        context.SetOperation(RequestOperation.ChatCompletion, 42, "requested-model");
        context.RecordProviderUsage(usage, "resolved-model", UsageEvidenceSource.Provider);
        context.RecordTransport(new StreamTransportEvidence(
            StreamTransportOutcome.Completed,
            2,
            3,
            100,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow,
            false));
        context.MarkIndeterminate("settlement pending");

        var snapshot = context.Snapshot();

        Assert.Equal(RequestOperation.ChatCompletion, snapshot.Operation);
        Assert.Equal(42, snapshot.VirtualKeyId);
        Assert.Same(usage, snapshot.ProviderUsage!.Usage);
        Assert.Equal("resolved-model", snapshot.ProviderUsage.Model);
        Assert.Equal(StreamTransportOutcome.Completed, snapshot.Transport!.Outcome);
        Assert.True(snapshot.IsIndeterminate);
        Assert.Equal("settlement pending", snapshot.IndeterminateReason);
    }

    [Fact]
    public void BoundedAccumulatorNeverRetainsMoreThanConfiguredLimit()
    {
        var accumulator = new BoundedStringAccumulator(5);

        accumulator.Append("abc");
        accumulator.Append("defgh");

        Assert.Equal(5, accumulator.Length);
        Assert.Equal(8, accumulator.TotalCharactersObserved);
        Assert.True(accumulator.LimitExceeded);
        Assert.Equal("abcde", accumulator.ToString());
    }
}
