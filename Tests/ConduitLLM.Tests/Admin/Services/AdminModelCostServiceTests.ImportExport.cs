using System.Globalization;
using System.Text.Json;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Events;
using AwesomeAssertions;
using Moq;

namespace ConduitLLM.Tests.Admin.Services;

public partial class AdminModelCostServiceTests
{
    [Fact]
    public async Task ImportModelCostsAsync_LegacyAliasRow_CannotReplaceAnExistingVideoFormula()
    {
        var price = new ModelCost
        {
            Id = 12, CostName = "video", PricingModel = PricingModel.PerSecondVideo,
            PricingConfiguration = """{"baseRate":0.09}"""
        };
        _mockModelCostRepository.Setup(x => x.GetByCostNameAsync(price.CostName, It.IsAny<CancellationToken>()))
            .ReturnsAsync(price);
        var row = new CreateModelCostDto { CostName = price.CostName, ModelProviderTypeAssociationIds = [1] };

        var result = await _service.ImportModelCostsAsync([row]);

        Assert.Equal(1, result.FailureCount);
        Assert.Equal(PricingModel.PerSecondVideo, price.PricingModel);
        VerifyPriceWrites(Times.Never());
    }

    [Fact]
    public async Task ImportModelCostsAsync_CompleteSnapshot_PreservesHighPrecisionRatesAndSchedule()
    {
        var price = new ModelCost { Id = 12, CostName = "audio", ExpiryDate = DateTime.UtcNow.AddDays(30) };
        _mockModelCostRepository.Setup(x => x.GetByCostNameAsync(price.CostName, It.IsAny<CancellationToken>()))
            .ReturnsAsync(price);
        ModelCost? saved = null;
        SetupPriceWrite(price.Id, replacement => saved = replacement);
        var row = new CreateModelCostDto
        {
            CostName = price.CostName, ModelProviderTypeAssociationIds = [1], ModelType = "audio",
            InputCostPerMillionTokens = 12345678.1234567891m,
            AudioCostPerMinute = 1234567890.12345678m,
            AudioCostPerThousandCharacters = 0.00000001m
        };

        var result = await _service.ImportModelCostsAsync([row], snapshot: true);

        Assert.Equal(1, result.SuccessCount);
        Assert.NotNull(saved);
        Assert.Equal(row.InputCostPerMillionTokens, saved.InputCostPerMillionTokens);
        Assert.Equal(row.AudioCostPerMinute, saved.AudioCostPerMinute);
        Assert.Equal(row.AudioCostPerThousandCharacters, saved.AudioCostPerThousandCharacters);
        Assert.Equal(price.EffectiveDate, saved.EffectiveDate);
        Assert.Equal(price.ExpiryDate, saved.ExpiryDate);
    }

    [Fact]
    public async Task CsvExportImport_RoundTripsQuotedJsonNewlinesAndInvariantDecimals()
    {
        const string pricingConfiguration = """
            {
              "baseRate": 0.09,
              "resolutionMultipliers": { "720p": 1.0, "1080p": 1.5 }
            }
            """;
        var source = new ModelCost
        {
            CostName = "Video, Premium \"Tier\"",
            PricingModel = PricingModel.PerSecondVideo,
            PricingConfiguration = pricingConfiguration,
            InputCostPerMillionTokens = 1.25m,
            OutputCostPerMillionTokens = 2.5m,
            EmbeddingCostPerMillionTokens = 0.125m,
            BatchProcessingMultiplier = 0.75m,
            SupportsBatchProcessing = true,
            CostPerSearchUnit = 0.0125m,
            CachedInputCostPerMillionTokens = 0.625m,
            CachedInputWriteCostPerMillionTokens = 0.875m
        };
        _mockModelCostRepository
            .Setup(x => x.GetPaginatedAsync(
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<ModelCost> { source }, 1));

        ModelCost? imported = null;
        _mockModelCostRepository
            .Setup(x => x.GetByCostNameAsync(source.CostName, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ModelCost?)null);
        SetupPriceWrite(123, price => imported = price);

        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");

            var csv = await _service.ExportModelCostsAsync("csv");
            var result = await _service.ImportModelCostsAsync(csv, "csv");

            csv.Should().Contain("1.250000");
            result.SuccessCount.Should().Be(1);
            result.FailureCount.Should().Be(0);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }

        imported.Should().NotBeNull();
        imported!.CostName.Should().Be(source.CostName);
        imported.PricingModel.Should().Be(source.PricingModel);
        using (var expectedPricing = JsonDocument.Parse(pricingConfiguration))
        using (var actualPricing = JsonDocument.Parse(imported.PricingConfiguration!))
        {
            JsonElement.DeepEquals(actualPricing.RootElement, expectedPricing.RootElement)
                .Should().BeTrue();
        }
        imported.InputCostPerMillionTokens.Should().Be(1.25m);
        imported.OutputCostPerMillionTokens.Should().Be(2.5m);
        imported.EmbeddingCostPerMillionTokens.Should().Be(0.125m);
        imported.BatchProcessingMultiplier.Should().Be(0.75m);
        imported.SupportsBatchProcessing.Should().BeTrue();
        imported.CostPerSearchUnit.Should().Be(0.0125m);
        imported.CachedInputCostPerMillionTokens.Should().Be(0.625m);
        imported.CachedInputWriteCostPerMillionTokens.Should().Be(0.875m);
    }

    [Theory]
    [InlineData("csv")]
    [InlineData("json")]
    public async Task FileSnapshotPreservesEveryBatchTokenRateAndClearsOldOverrides(string format)
    {
        var source = new ModelCost { CostName = "precise", SupportsBatchProcessing = true,
            InputCostPerMillionTokens = 99999999.9999999999m, OutputCostPerMillionTokens = .0000000001m,
            CachedInputCostPerMillionTokens = .9999999999m, CachedInputWriteCostPerMillionTokens = 0m,
            ReasoningCostPerMillionTokens = 1.2345678901m };
        var target = new ModelCost { Id = 7, CostName = "precise", SupportsBatchProcessing = true, BatchProcessingMultiplier = .53m };
        _mockModelCostRepository.Setup(x => x.GetPaginatedAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<ModelCost> { source }, 1));
        _mockModelCostRepository.Setup(x => x.GetByCostNameAsync(source.CostName, It.IsAny<CancellationToken>())).ReturnsAsync(target);
        SetupPriceWrite(7);

        var file = await _service.ExportModelCostsAsync(format);
        Assert.Equal(1, (await _service.ImportModelCostsAsync(file, format)).SuccessCount);
        Assert.Null(target.BatchProcessingMultiplier);
        Assert.Equal(source.InputCostPerMillionTokens, target.InputCostPerMillionTokens);
        Assert.Equal(source.OutputCostPerMillionTokens, target.OutputCostPerMillionTokens);
        Assert.Equal(source.CachedInputCostPerMillionTokens, target.CachedInputCostPerMillionTokens);
        Assert.Equal(source.CachedInputWriteCostPerMillionTokens, target.CachedInputWriteCostPerMillionTokens);
        Assert.Equal(source.ReasoningCostPerMillionTokens, target.ReasoningCostPerMillionTokens);

        source.CachedInputCostPerMillionTokens = null;
        source.CachedInputWriteCostPerMillionTokens = null;
        source.ReasoningCostPerMillionTokens = null;
        var inherited = await _service.ExportModelCostsAsync(format);
        Assert.Equal(1, (await _service.ImportModelCostsAsync(inherited, format)).SuccessCount);
        Assert.Null(target.CachedInputCostPerMillionTokens);
        Assert.Null(target.CachedInputWriteCostPerMillionTokens);
        Assert.Null(target.ReasoningCostPerMillionTokens);
    }

    [Fact]
    public async Task CsvImport_WithInvalidRequiredDecimal_FailsInsteadOfSubstitutingZero()
    {
        const string csv = """
            Cost Name,Pricing Model,Pricing Configuration,Input Cost (per million tokens),Output Cost (per million tokens),Embedding Cost (per million tokens),Batch Processing Multiplier,Supports Batch Processing,Search Unit Cost (per 1K units),Cached Input Cost (per million tokens),Cached Write Cost (per million tokens)
            broken,Standard,,not-a-number,2.000000,,,No,,,
            """;

        var result = await _service.ImportModelCostsAsync(csv, "csv");

        result.SuccessCount.Should().Be(0);
        result.FailureCount.Should().Be(1);
        result.Errors.Should().ContainSingle(error => error.Contains("input cost", StringComparison.OrdinalIgnoreCase));
        VerifyPriceWrites(Times.Never());
    }

    [Theory]
    [InlineData("csv", false)]
    [InlineData("csv", true)]
    [InlineData("json", false)]
    [InlineData("json", true)]
    public async Task FileImport_PublishesModelCostChangedForEveryWrite(string format, bool updatesExisting)
    {
        const string costName = "imported-cost";
        var existing = new ModelCost
        {
            Id = 42,
            CostName = costName,
            PricingModel = PricingModel.Standard,
            ReasoningCostPerMillionTokens = 4.5678901234m,
            InputCostPerMillionTokens = 0.5m,
            OutputCostPerMillionTokens = 1m
        };
        _mockModelCostRepository
            .Setup(x => x.GetByCostNameAsync(costName, It.IsAny<CancellationToken>()))
            .ReturnsAsync(updatesExisting ? existing : null);
        SetupPriceWrite(updatesExisting ? 42 : 43);

        var importData = format == "json"
            ? JsonSerializer.Serialize(new[]
            {
                new ModelCostExportDto
                {
                    CostName = costName,
                    PricingModel = PricingModel.Standard,
                    InputCostPerMillionTokens = 1.25m,
                    OutputCostPerMillionTokens = 2.5m
                }
            })
            : """
              Cost Name,Pricing Model,Pricing Configuration,Input Cost (per million tokens),Output Cost (per million tokens),Embedding Cost (per million tokens),Batch Processing Multiplier,Supports Batch Processing,Search Unit Cost (per 1K units),Cached Input Cost (per million tokens),Cached Write Cost (per million tokens)
              imported-cost,Standard,,1.25,2.5,,,No,,,
              """;

        var result = await _service.ImportModelCostsAsync(importData, format);

        result.SuccessCount.Should().Be(1);
        result.FailureCount.Should().Be(0);
        if (updatesExisting && format == "csv") Assert.Equal(4.5678901234m, existing.ReasoningCostPerMillionTokens);
        _mockPublishEndpoint.Verify(
            x => x.PublishAsync(
                It.Is<ModelCostChanged>(e =>
                    e.ModelCostId == (updatesExisting ? 42 : 43) &&
                    e.CostName == costName &&
                    e.ChangeType == (updatesExisting ? "Updated" : "Created")),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
