using System.Text.Json;
using ConduitLLM.Core.Models;
using AwesomeAssertions;
using Moq;
using Xunit.Abstractions;
using ConduitLLM.Configuration.Entities;

namespace ConduitLLM.Tests.Core.Services
{
    /// <summary>
    /// Tests for batch processing functionality
    /// </summary>
    public class CostCalculationServiceBatchTests : CostCalculationServiceTestBase
    {
        public CostCalculationServiceBatchTests(ITestOutputHelper output) : base(output)
        {
        }

        [Fact]
        public async Task WireBatchFlagCanBeReportedButCannotAuthorizeADiscount()
        {
            const string model = "synchronous";
            _modelCostServiceMock.Setup(x => x.GetCostForModelAsync(model, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ModelCost
                {
                    InputCostPerMillionTokens = 10m,
                    SupportsBatchProcessing = true,
                    BatchProcessingMultiplier = .5m
                });
            var usage = JsonSerializer.Deserialize<Usage>("""{"prompt_tokens":1000,"is_batch":true}""")!;
            Assert.True(usage.IsBatch);
            Assert.Equal(.01m, await _service.CalculateCostAsync(model, usage.CopyForBilling()));
            usage.IsBatch = true;
            Assert.Equal(.005m, await _service.CalculateCostAsync(model, usage));
        }

        [Fact]
        public async Task StreamingWireFlagsCannotAuthorizeBatchDiscounts()
        {
            const string model = "streaming";
            _modelCostServiceMock.Setup(x => x.GetCostForModelAsync(model, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ModelCost
                {
                    InputCostPerMillionTokens = 10m,
                    SupportsBatchProcessing = true,
                    BatchProcessingMultiplier = .5m
                });
            var reported = JsonSerializer.Deserialize<Usage>("""{"is_batch":true}""")!;
            var trusted = new Usage { PromptTokens = 1000, IsBatch = true };
            var updated = trusted.WithStreamingUpdate(reported);
            Assert.True(updated.IsBatch);
            Assert.Equal(.01m, await _service.CalculateCostAsync(model, updated));

            var next = new Usage { TotalTokens = 1000 };
            Assert.Equal(.01m, await _service.CalculateCostAsync(model, updated.WithStreamingUpdate(next)));
            Assert.Equal(.005m, await _service.CalculateCostAsync(model, trusted.WithStreamingUpdate(next)));
        }

        [Fact]
        public async Task CalculateCostAsync_WithBatchProcessing_AppliesDiscount()
        {
            // Arrange
            var modelId = "openai/gpt-4o";
            var usage = new Usage
            {
                PromptTokens = 1000,
                CompletionTokens = 500,
                TotalTokens = 1500,
                IsBatch = true
            };
            var modelCost = new ModelCost
            {
                CostName = modelId,
                InputCostPerMillionTokens = 1000.00m,
                OutputCostPerMillionTokens = 2000.00m,
                SupportsBatchProcessing = true,
                BatchProcessingMultiplier = 0.5m // 50% discount
            };

            _modelCostServiceMock
                .Setup(x => x.GetCostForModelAsync(modelId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(modelCost);

            // Act
            var result = await _service.CalculateCostAsync(modelId, usage);

            // Assert
            // Expected without batch: (1000 * 1000.00 / 1_000_000) + (500 * 2000.00 / 1_000_000) = 1.0 + 1.0 = 2.0
            // Expected with 50% batch discount: 2.0 * 0.5 = 1.0
            result.Should().Be(1.0m);
        }

        [Fact]
        public async Task CalculateCostAsync_WithBatchProcessingButNotSupported_NoDiscount()
        {
            // Arrange
            var modelId = "openai/gpt-3.5";
            var usage = new Usage
            {
                PromptTokens = 1000,
                CompletionTokens = 500,
                TotalTokens = 1500,
                IsBatch = true
            };
            var modelCost = new ModelCost
            {
                CostName = modelId,
                InputCostPerMillionTokens = 1000.00m,
                OutputCostPerMillionTokens = 2000.00m,
                SupportsBatchProcessing = false, // Model doesn't support batch
                BatchProcessingMultiplier = 0.5m
            };

            _modelCostServiceMock
                .Setup(x => x.GetCostForModelAsync(modelId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(modelCost);

            // Act
            var result = await _service.CalculateCostAsync(modelId, usage);

            // Assert
            // Expected: No discount applied since model doesn't support batch
            // (1000 * 1000.00 / 1_000_000) + (500 * 2000.00 / 1_000_000) = 1.0 + 1.0 = 2.0
            result.Should().Be(2.0m);
        }

        [Fact]
        public async Task CalculateCostAsync_WithBatchFalse_NoDiscount()
        {
            // Arrange
            var modelId = "openai/gpt-4o";
            var usage = new Usage
            {
                PromptTokens = 1000,
                CompletionTokens = 500,
                TotalTokens = 1500,
                IsBatch = false
            };
            var modelCost = new ModelCost
            {
                CostName = modelId,
                InputCostPerMillionTokens = 1000.00m,
                OutputCostPerMillionTokens = 2000.00m,
                SupportsBatchProcessing = true,
                BatchProcessingMultiplier = 0.5m
            };

            _modelCostServiceMock
                .Setup(x => x.GetCostForModelAsync(modelId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(modelCost);

            // Act
            var result = await _service.CalculateCostAsync(modelId, usage);

            // Assert
            // Expected: No discount since IsBatch is false
            // (1000 * 1000.00 / 1_000_000) + (500 * 2000.00 / 1_000_000) = 1.0 + 1.0 = 2.0
            result.Should().Be(2.0m);
        }

        [Fact]
        public async Task CalculateCostAsync_WithBatchNullMultiplier_NoDiscount()
        {
            // Arrange
            var modelId = "openai/gpt-4o";
            var usage = new Usage
            {
                PromptTokens = 1000,
                CompletionTokens = 500,
                TotalTokens = 1500,
                IsBatch = true
            };
            var modelCost = new ModelCost
            {
                CostName = modelId,
                InputCostPerMillionTokens = 1000.00m,
                OutputCostPerMillionTokens = 2000.00m,
                SupportsBatchProcessing = true,
                BatchProcessingMultiplier = null // No multiplier defined
            };

            _modelCostServiceMock
                .Setup(x => x.GetCostForModelAsync(modelId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(modelCost);

            // Act
            var result = await _service.CalculateCostAsync(modelId, usage);

            // Assert
            // Expected: No discount since multiplier is null
            // (1000 * 1000.00 / 1_000_000) + (500 * 2000.00 / 1_000_000) = 1.0 + 1.0 = 2.0
            result.Should().Be(2.0m);
        }

        // Test removed: CalculateCostAsync_WithBatchAndMultiModalUsage_AppliesDiscountToAll
        // Multimodal batch pricing (image/video) now handled via RulesBased pricing configuration

        [Theory]
        [InlineData(0.5, 1.0)]  // 50% discount
        [InlineData(0.6, 1.2)]  // 40% discount
        [InlineData(0.4, 0.8)]  // 60% discount
        [InlineData(1.0, 2.0)]  // No discount
        public async Task CalculateCostAsync_WithVariousBatchMultipliers_AppliesCorrectDiscount(decimal multiplier, decimal expectedCost)
        {
            // Arrange
            var modelId = "openai/gpt-4o";
            var usage = new Usage
            {
                PromptTokens = 1000,
                CompletionTokens = 500,
                TotalTokens = 1500,
                IsBatch = true
            };
            var modelCost = new ModelCost
            {
                CostName = modelId,
                InputCostPerMillionTokens = 1000.00m,
                OutputCostPerMillionTokens = 2000.00m,
                SupportsBatchProcessing = true,
                BatchProcessingMultiplier = multiplier
            };

            _modelCostServiceMock
                .Setup(x => x.GetCostForModelAsync(modelId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(modelCost);

            // Act
            var result = await _service.CalculateCostAsync(modelId, usage);

            // Assert
            result.Should().Be(expectedCost);
        }

        [Fact]
        public async Task CalculateCostAsync_WithCachedTokensAndBatchProcessing_AppliesBothDiscounts()
        {
            // Arrange
            var modelId = "anthropic/claude-3-haiku";
            var usage = new Usage
            {
                PromptTokens = 1000,
                CompletionTokens = 500,
                TotalTokens = 1500,
                CachedInputTokens = 600,
                IsBatch = true
            };

            var modelCost = new ModelCost
            {
                CostName = modelId,
                InputCostPerMillionTokens = 10.00m,
                OutputCostPerMillionTokens = 30.00m,
                CachedInputCostPerMillionTokens = 1.00m,
                SupportsBatchProcessing = true,
                BatchProcessingMultiplier = 0.5m  // 50% discount for batch
            };

            _modelCostServiceMock.Setup(m => m.GetCostForModelAsync(modelId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(modelCost);

            // Act
            var result = await _service.CalculateCostAsync(modelId, usage);

            // Assert
            // Regular input: 400 * 10.00 / 1_000_000 = 0.004
            // Cached input: 600 * 1.00 / 1_000_000 = 0.0006
            // Output: 500 * 30.00 / 1_000_000 = 0.015
            // Subtotal: 0.004 + 0.0006 + 0.015 = 0.0196
            // With batch discount: 0.0196 * 0.5 = 0.0098
            result.Should().Be(0.0098m);
        }

        [Fact]
        public async Task CalculateCostAsync_WithSearchUnitsAndBatchProcessing_AppliesDiscountToAll()
        {
            // Arrange
            var modelId = "cohere/rerank-3.5";
            var usage = new Usage
            {
                PromptTokens = 1000,
                CompletionTokens = 0,
                TotalTokens = 1000,
                SearchUnits = 100,
                IsBatch = true
            };
            var modelCost = new ModelCost
            {
                CostName = modelId,
                InputCostPerMillionTokens = 10.00m,
                OutputCostPerMillionTokens = 0m,
                CostPerSearchUnit = 2.0m,
                SupportsBatchProcessing = true,
                BatchProcessingMultiplier = 0.5m // 50% discount
            };

            _modelCostServiceMock
                .Setup(x => x.GetCostForModelAsync(modelId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(modelCost);

            // Act
            var result = await _service.CalculateCostAsync(modelId, usage);

            // Assert
            // Token cost: 1000 * 10.00 / 1_000_000 = 0.01
            // Search unit cost: 100 * (2.0 / 1000) = 0.2
            // Total before discount: 0.01 + 0.2 = 0.21
            // After 50% discount: 0.21 * 0.5 = 0.105
            result.Should().Be(0.105m);
        }

        // Test removed: CalculateCostAsync_WithInferenceStepsAndBatchProcessing_AppliesDiscountToAll
        // Inference step batch pricing now handled via RulesBased pricing configuration
    }
}
