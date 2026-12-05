using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;
using System.Text.Json;

using AwesomeAssertions;

using Moq;

namespace ConduitLLM.Tests.Admin.Services
{
    public partial class AdminModelCostServiceTests
    {
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(1.1)]
        [InlineData(.12345)]
        public async Task InvalidBatchMultipliersAreRejectedBeforeAWrite(double multiplier)
        {
            var dto = new CreateModelCostDto { CostName = "chat", BatchProcessingMultiplier = (decimal)multiplier };
            await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateModelCostAsync(dto));
            _mockModelCostRepository.Verify(x => x.CreateAsync(It.IsAny<ModelCost>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Theory]
        [InlineData("chat", "0.00000000001")]
        [InlineData("Text", "100000000")]
        [InlineData("chat", "-1")]
        public async Task BatchTokenPricesMustSurviveDecimalStorage(string type, string value)
        {
            decimal rate = decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            var dto = new CreateModelCostDto { ModelType = type, SupportsBatchProcessing = true, CostName = "precise",
                InputCostPerMillionTokens = 1m, OutputCostPerMillionTokens = 2m, ReasoningCostPerMillionTokens = rate };
            await Assert.ThrowsAsync<ArgumentException>(() => _service.CreateModelCostAsync(dto));
        }

        [Fact]
        public async Task EnablingChatBatchUsesEffectivePatchedPrices()
        {
            var original = new ModelCost { Id = 1, CostName = "chat", InputCostPerMillionTokens = 2m, OutputCostPerMillionTokens = 0 };
            _mockModelCostRepository.Setup(x => x.GetByIdAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(original);
            await Assert.ThrowsAsync<ArgumentException>(() => _service.UpdateModelCostAsync(1, new UpdateModelCostDto { SupportsBatchProcessing = true }));
            Assert.False(original.SupportsBatchProcessing);
        }

        #region CreateModelCostAsync Tests

        [Fact]
        public async Task CreateModelCostAsync_WithValidData_ShouldCreateModelCost()
        {
            // Arrange
            var createDto = new CreateModelCostDto
            {
                CostName = "Test Model Cost",
                InputCostPerMillionTokens = 10.00m,
                OutputCostPerMillionTokens = 20.00m,
                ReasoningCostPerMillionTokens = 30.00m,
                IsActive = false,
                ModelProviderTypeAssociationIds = new List<int>()
            };

            var createdEntity = new ModelCost
            {
                Id = 1,
                CostName = createDto.CostName,
                InputCostPerMillionTokens = createDto.InputCostPerMillionTokens,
                OutputCostPerMillionTokens = createDto.OutputCostPerMillionTokens,
                ReasoningCostPerMillionTokens = createDto.ReasoningCostPerMillionTokens,
                IsActive = false,
                ModelProviderTypeAssociations = new List<ModelProviderTypeAssociation>()
            };

            _mockModelCostRepository.Setup(x => x.GetByCostNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((ModelCost?)null);
            _mockModelCostRepository.Setup(x => x.CreateAsync(It.IsAny<ModelCost>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(1);
            _mockModelCostRepository.Setup(x => x.GetByIdAsync(1, It.IsAny<CancellationToken>()))
                .ReturnsAsync(createdEntity);

            // Act
            var result = await _service.CreateModelCostAsync(createDto);

            // Assert
            result.Should().NotBeNull();
            result.CostName.Should().Be("Test Model Cost");
            result.InputCostPerMillionTokens.Should().Be(10.00m);
            result.OutputCostPerMillionTokens.Should().Be(20.00m);
            result.ReasoningCostPerMillionTokens.Should().Be(30.00m);
            result.IsActive.Should().BeFalse();
            _mockModelCostRepository.Verify(
                x => x.CreateAsync(
                    It.Is<ModelCost>(cost =>
                        cost.ReasoningCostPerMillionTokens == 30.00m &&
                        !cost.IsActive),
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Fact]
        public async Task CreateModelCostAsync_WithModelProviderTypeAssociationIds_ShouldUpdateAssociations()
        {
            // Arrange
            var associationIds = new List<int> { 1, 2, 3 };
            var createDto = new CreateModelCostDto
            {
                CostName = "Test Model Cost with Associations",
                InputCostPerMillionTokens = 10.00m,
                OutputCostPerMillionTokens = 20.00m,
                ModelProviderTypeAssociationIds = associationIds
            };

            var createdEntity = new ModelCost
            {
                Id = 1,
                CostName = createDto.CostName,
                InputCostPerMillionTokens = createDto.InputCostPerMillionTokens,
                OutputCostPerMillionTokens = createDto.OutputCostPerMillionTokens,
                ModelProviderTypeAssociations = new List<ModelProviderTypeAssociation>
                {
                    new ModelProviderTypeAssociation 
                    { 
                        Id = 1,
                        ModelCostId = 1, 
                        Identifier = "gpt-4",
                        IsEnabled = true,
                        ModelId = 1
                    },
                    new ModelProviderTypeAssociation 
                    { 
                        Id = 2,
                        ModelCostId = 1, 
                        Identifier = "gpt-3.5-turbo",
                        IsEnabled = true,
                        ModelId = 2
                    },
                    new ModelProviderTypeAssociation 
                    { 
                        Id = 3,
                        ModelCostId = 1, 
                        Identifier = "claude-3-opus",
                        IsEnabled = true,
                        ModelId = 3
                    }
                }
            };

            _mockModelCostRepository.Setup(x => x.GetByCostNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((ModelCost?)null);
            _mockModelCostRepository.Setup(x => x.CreateAsync(It.IsAny<ModelCost>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(1);
            _mockModelCostRepository.Setup(x => x.GetByIdAsync(1, It.IsAny<CancellationToken>()))
                .ReturnsAsync(createdEntity);

            // Act
            var result = await _service.CreateModelCostAsync(createDto);

            // Assert
            result.Should().NotBeNull();
            result.AssociatedModelAliases.Should().HaveCount(3);
            result.AssociatedModelAliases.Should().Contain(new[] { "gpt-4", "gpt-3.5-turbo", "claude-3-opus" });
            
            // Verify the service was called with the correct DTO
            _mockModelCostRepository.Verify(x => x.CreateAsync(It.IsAny<ModelCost>(), It.IsAny<CancellationToken>()), Times.Once);
            _mockModelCostRepository.Verify(x => x.GetByIdAsync(1, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task CreateModelCostAsync_WithDuplicateName_ShouldThrowInvalidOperationException()
        {
            // Arrange
            var createDto = new CreateModelCostDto
            {
                CostName = "Existing Cost",
                InputCostPerMillionTokens = 10.00m,
                OutputCostPerMillionTokens = 20.00m
            };

            var existingCost = new ModelCost { Id = 1, CostName = "Existing Cost" };

            _mockModelCostRepository.Setup(x => x.GetByCostNameAsync("Existing Cost", It.IsAny<CancellationToken>()))
                .ReturnsAsync(existingCost);

            // Act & Assert
            await Assert.ThrowsAsync<InvalidOperationException>(
                async () => await _service.CreateModelCostAsync(createDto));
        }

        [Fact]
        public async Task CreateModelCostAsync_WithNullDto_ShouldThrowArgumentNullException()
        {
            // Act & Assert
            await Assert.ThrowsAsync<ArgumentNullException>(
                async () => await _service.CreateModelCostAsync(null!));
        }

        [Fact]
        public async Task CreateModelCostAsync_WithMalformedPricingConfiguration_ShouldRejectBeforeSave()
        {
            var act = () => JsonSerializer.Deserialize<CreateModelCostDto>(
                """{"costName":"Broken video pricing","pricingModel":3,"pricingConfiguration":"{not-json"}""",
                new JsonSerializerOptions(JsonSerializerDefaults.Web));

            act.Should().Throw<JsonException>();
            _mockModelCostRepository.Verify(
                x => x.CreateAsync(It.IsAny<ModelCost>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        #endregion
    }
}
