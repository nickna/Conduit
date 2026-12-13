using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

using Moq;

namespace ConduitLLM.Tests.Configuration.Services;

public class ModelCostServiceTests
{
    [Fact]
    public async Task EarlierExpiryCreatesAGapUntilTheNextEligiblePrice()
    {
        var clock = new FakeTimeProvider();
        var now = clock.GetUtcNow().UtcDateTime;
        ModelCost Price(int id, int priority, int start, int? end = null) => new()
        {
            Id = id, Priority = priority, EffectiveDate = now.AddSeconds(start),
            ExpiryDate = end.HasValue ? now.AddSeconds(end.Value) : null,
            ModelProviderTypeAssociations = [new() { Identifier = "model", IsEnabled = true }]
        };
        var active = Price(1, 1, -1, 5);
        var next = Price(2, 2, 10);
        var disabled = Price(3, 3, 1);
        disabled.IsActive = false;
        var invalid = Price(4, 4, 2, 2);
        var repository = new Mock<IReadOnlyRepository<ModelCost, int>>(MockBehavior.Strict);
        repository.Setup(store => store.GetPaginatedAsync(1, It.IsAny<int>(), CancellationToken.None))
            .ReturnsAsync((new List<ModelCost> { active, next, disabled, invalid }, 4));
        var reader = new ModelCostReader(repository.Object, Mock.Of<ILogger<ModelCostReader>>());

        var selected = await reader.SelectForModelAsync("model", clock, CancellationToken.None);
        Assert.Same(active, selected.Price);
        Assert.Equal(active.ExpiryDate, selected.RefreshAt);
        clock.Advance(TimeSpan.FromSeconds(5));
        selected = await reader.SelectForModelAsync("model", clock, CancellationToken.None);
        Assert.Null(selected.Price);
        Assert.Equal(next.EffectiveDate, selected.RefreshAt);
        clock.Advance(TimeSpan.FromSeconds(5));
        selected = await reader.SelectForModelAsync("model", clock, CancellationToken.None);
        Assert.Same(next, selected.Price);
        Assert.Null(selected.RefreshAt);
    }

    [Fact]
    public async Task ManagedReaderUsesOnlyRepositoryQueriesForIdentifierAndIdPrices()
    {
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var now = DateTime.UtcNow;
        ModelCost Price(int id, int priority, DateTime effective) => new()
        {
            Id = id, Priority = priority, EffectiveDate = effective, IsActive = true,
            ModelProviderTypeAssociations = [new() { Identifier = "provider/model", IsEnabled = true }]
        };
        var active = Price(42, 2, now.AddDays(-2));
        var future = Price(43, 3, now.AddDays(1));
        var lowerPriority = Price(44, 1, now.AddDays(-1));
        var repository = new Mock<IReadOnlyRepository<ModelCost, int>>(MockBehavior.Strict);
        repository.Setup(source => source.GetPaginatedAsync(1, It.IsAny<int>(), token))
            .ReturnsAsync((new List<ModelCost> { lowerPriority, future, active }, 3));
        repository.Setup(source => source.GetByIdAsync(43, token)).ReturnsAsync(future);
        IModelCostReader reader = new ModelCostReader(repository.Object, Mock.Of<ILogger<ModelCostReader>>());

        Assert.False(reader is IModelCostService);
        Assert.Equal(42, (await reader.GetCostForModelAsync("provider/model", token))!.Id);
        Assert.Null(await reader.GetCostByIdAsync(43, token));
    }

    [Fact]
    public async Task UpdateModelCostAsync_CopiesAllMutableFields()
    {
        var originalCreatedAt = DateTime.UtcNow.AddYears(-1);
        var existing = new ModelCost
        {
            Id = 42,
            CostName = "Old pricing",
            CreatedAt = originalCreatedAt
        };
        var update = new ModelCost
        {
            Id = 42,
            CostName = "New pricing",
            PricingModel = PricingModel.PerSecondVideo,
            PricingConfiguration = "{\"baseRate\":0.09}",
            InputCostPerMillionTokens = 1.1m,
            OutputCostPerMillionTokens = 2.2m,
            EmbeddingCostPerMillionTokens = 3.3m,
            ModelType = "video",
            IsActive = false,
            EffectiveDate = DateTime.UtcNow.AddDays(1),
            ExpiryDate = DateTime.UtcNow.AddDays(30),
            Description = "Updated description",
            Priority = 7,
            BatchProcessingMultiplier = 0.5m,
            SupportsBatchProcessing = true,
            CachedInputCostPerMillionTokens = 0.11m,
            CachedInputWriteCostPerMillionTokens = 0.22m,
            CostPerSearchUnit = 0.33m,
            AudioCostPerMinute = 0.44m,
            AudioCostPerThousandCharacters = 0.55m,
            ReasoningCostPerMillionTokens = 0.66m
        };

        var repository = new Mock<IModelCostRepository>();
        repository
            .Setup(x => x.GetByIdAsync(update.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        repository
            .Setup(x => x.UpdateAsync(existing, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var service = new ModelCostService(
            repository.Object,
            Mock.Of<IModelProviderMappingRepository>(),
            Mock.Of<ILogger<ModelCostService>>());

        var beforeUpdate = DateTime.UtcNow;
        var result = await service.UpdateModelCostAsync(update);

        Assert.True(result);
        Assert.Equal(update.CostName, existing.CostName);
        Assert.Equal(update.PricingModel, existing.PricingModel);
        Assert.Equal(update.PricingConfiguration, existing.PricingConfiguration);
        Assert.Equal(update.InputCostPerMillionTokens, existing.InputCostPerMillionTokens);
        Assert.Equal(update.OutputCostPerMillionTokens, existing.OutputCostPerMillionTokens);
        Assert.Equal(update.EmbeddingCostPerMillionTokens, existing.EmbeddingCostPerMillionTokens);
        Assert.Equal(update.ModelType, existing.ModelType);
        Assert.Equal(update.IsActive, existing.IsActive);
        Assert.Equal(update.EffectiveDate, existing.EffectiveDate);
        Assert.Equal(update.ExpiryDate, existing.ExpiryDate);
        Assert.Equal(update.Description, existing.Description);
        Assert.Equal(update.Priority, existing.Priority);
        Assert.Equal(update.BatchProcessingMultiplier, existing.BatchProcessingMultiplier);
        Assert.Equal(update.SupportsBatchProcessing, existing.SupportsBatchProcessing);
        Assert.Equal(update.CachedInputCostPerMillionTokens, existing.CachedInputCostPerMillionTokens);
        Assert.Equal(update.CachedInputWriteCostPerMillionTokens, existing.CachedInputWriteCostPerMillionTokens);
        Assert.Equal(update.CostPerSearchUnit, existing.CostPerSearchUnit);
        Assert.Equal(update.AudioCostPerMinute, existing.AudioCostPerMinute);
        Assert.Equal(update.AudioCostPerThousandCharacters, existing.AudioCostPerThousandCharacters);
        Assert.Equal(update.ReasoningCostPerMillionTokens, existing.ReasoningCostPerMillionTokens);
        Assert.Equal(originalCreatedAt, existing.CreatedAt);
        Assert.InRange(existing.UpdatedAt, beforeUpdate, DateTime.UtcNow);
        repository.Verify(x => x.UpdateAsync(existing, It.IsAny<CancellationToken>()), Times.Once);
    }
}
