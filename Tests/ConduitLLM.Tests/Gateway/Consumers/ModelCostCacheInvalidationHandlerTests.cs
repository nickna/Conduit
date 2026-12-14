using System.Text.Json;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Serialization;
using ConduitLLM.Gateway.Consumers;
using ConduitLLM.Tests.Messaging;

using Microsoft.Extensions.Logging;

using Moq;

namespace ConduitLLM.Tests.Gateway.Consumers;

[Trait("Category", "Unit")]
public class ModelCostCacheInvalidationHandlerTests
{
    [Fact]
    public void ModelCostChanged_RoundTripsBatchAndPreservesSinglePriceWireFormat()
    {
        var type = CoreMessagingJsonContext.Default.ModelCostChanged;
        var single = JsonSerializer.Serialize(CreateEvent(), type);
        Assert.DoesNotContain("AdditionalModelCostIds", single);
        Assert.Null(JsonSerializer.Deserialize(single, type)!.AdditionalModelCostIds);

        var batch = CreateEvent() with { AdditionalModelCostIds = [7, 9] };
        var restored = JsonSerializer.Deserialize(JsonSerializer.Serialize(batch, type), type)!;
        Assert.Equal(42, restored.ModelCostId);
        Assert.Equal(new[] { 7, 9 }, restored.AdditionalModelCostIds);
    }

    [Fact]
    public async Task HandleAsync_BatchExpiresRegionsOnceAndQueuesDistinctPositiveIds()
    {
        var prices = new Mock<IModelCostCacheInvalidator>();
        var rules = new Mock<ICachedPricingRulesService>();
        var mappings = new Mock<IModelMappingCacheInvalidator>();
        var discovery = new Mock<IDiscoveryCacheService>();
        var legacy = new Mock<ILegacyModelCostInvalidationQueue>();
        var handler = new ModelCostCacheInvalidationHandler(
            prices.Object, rules.Object, discovery.Object, Mock.Of<ILogger<ModelCostCacheInvalidationHandler>>(),
            mappings.Object, legacy.Object);
        var context = new TestEventContext();
        var batch = CreateEvent() with { AdditionalModelCostIds = [7, 0, 42, -1, 7, 9] };

        await handler.HandleAsync(batch, context);

        prices.Verify(service => service.ClearCacheAsync(context.CancellationToken), Times.Once);
        mappings.Verify(service => service.InvalidateAsync(context.CancellationToken), Times.Once);
        discovery.Verify(service => service.InvalidateAllDiscoveryAsync(context.CancellationToken), Times.Once);
        rules.Verify(service => service.InvalidateAllAsync(context.CancellationToken), Times.Once);
        rules.VerifyNoOtherCalls();
        foreach (var id in new[] { 42, 7, 9 })
        {
            var single = batch with { ModelCostId = id, AdditionalModelCostIds = null };
            legacy.Verify(queue => queue.QueueLegacyModelCostAsync(single), Times.Once);
        }
        legacy.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task HandleAsync_ClearsBillingCacheAndPricingRulesCache()
    {
        var modelCostService = new Mock<IModelCostCacheInvalidator>();
        var pricingRulesCache = new Mock<ICachedPricingRulesService>();
        var discoveryCache = new Mock<IDiscoveryCacheService>();
        var handler = new ModelCostCacheInvalidationHandler(
            modelCostService.Object,
            pricingRulesCache.Object,
            discoveryCache.Object,
            Mock.Of<ILogger<ModelCostCacheInvalidationHandler>>());
        var context = new TestEventContext();

        await handler.HandleAsync(CreateEvent(), context);

        modelCostService.Verify(
            service => service.ClearCacheAsync(context.CancellationToken),
            Times.Once);
        pricingRulesCache.Verify(
            service => service.InvalidateCacheAsync(42, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task HandleAsync_InvalidatesDiscoveryCacheHoldingPricedModelPayloads()
    {
        var discoveryCache = new Mock<IDiscoveryCacheService>();
        var handler = new ModelCostCacheInvalidationHandler(
            Mock.Of<IModelCostCacheInvalidator>(),
            null,
            discoveryCache.Object,
            Mock.Of<ILogger<ModelCostCacheInvalidationHandler>>());
        var context = new TestEventContext();

        await handler.HandleAsync(CreateEvent(), context);

        discoveryCache.Verify(
            service => service.InvalidateAllDiscoveryAsync(context.CancellationToken),
            Times.Once);
    }

    [Fact]
    public async Task HandleAsync_BillingCacheFailure_PropagatesForTransportRetry()
    {
        var modelCostService = new Mock<IModelCostCacheInvalidator>();
        var legacy = new Mock<ILegacyModelCostInvalidationQueue>();
        modelCostService
            .Setup(service => service.ClearCacheAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("cache unavailable"));
        var handler = new ModelCostCacheInvalidationHandler(
            modelCostService.Object,
            null,
            Mock.Of<IDiscoveryCacheService>(),
            Mock.Of<ILogger<ModelCostCacheInvalidationHandler>>(), legacyCosts: legacy.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.HandleAsync(CreateEvent(), new TestEventContext()));
        legacy.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(42)]
    [InlineData(0)]
    public async Task HandleAsync_OnlyQueuesKnownIdsAfterRequiredExpirationAsync(int id)
    {
        var rules = new Mock<ICachedPricingRulesService>();
        var legacy = new Mock<ILegacyModelCostInvalidationQueue>();
        var change = CreateEvent() with { ModelCostId = id };
        var handler = new ModelCostCacheInvalidationHandler(
            Mock.Of<IModelCostCacheInvalidator>(), rules.Object, Mock.Of<IDiscoveryCacheService>(),
            Mock.Of<ILogger<ModelCostCacheInvalidationHandler>>(), legacyCosts: legacy.Object);
        var context = new TestEventContext();
        var expiration = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rules.Setup(cache => cache.InvalidateCacheAsync(id, context.CancellationToken)).Returns(expiration.Task);

        var delivery = handler.HandleAsync(change, context);
        legacy.VerifyNoOtherCalls();
        expiration.SetResult();
        await delivery;

        legacy.Verify(queue => queue.QueueLegacyModelCostAsync(change), id > 0 ? Times.Once() : Times.Never());
    }

    private static ModelCostChanged CreateEvent() => new()
    {
        ModelCostId = 42,
        CostName = "Billing model pricing",
        ChangeType = "Updated",
        ChangedProperties = ["InputCost"]
    };
}
