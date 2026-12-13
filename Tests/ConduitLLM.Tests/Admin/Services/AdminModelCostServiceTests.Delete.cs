using AwesomeAssertions;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Events;

using Moq;

namespace ConduitLLM.Tests.Admin.Services
{
    public partial class AdminModelCostServiceTests
    {
        #region DeleteModelCostAsync Tests

        [Fact]
        public async Task DeleteModelCostAsync_WithExistingId_ShouldReturnTrue()
        {
            // Arrange
            var existing = new ModelCost { Id = 1, CostName = "original" };
            _mockModelCostRepository.Setup(x => x.GetByIdAsync(1, It.IsAny<CancellationToken>()))
                .ReturnsAsync(existing);
            _mockModelCostRepository.Setup(x => x.SaveWithAssociationsAsync(
                existing, null, null, null, It.IsAny<CancellationToken>())).ReturnsAsync((1, false));

            // Act
            var result = await _service.DeleteModelCostAsync(1);

            // Assert
            result.Should().BeTrue();
            VerifyPriceWrites(Times.Once());
            _mockPublishEndpoint.Verify(x => x.PublishAsync(It.Is<ModelCostChanged>(change =>
                change.ModelCostId == 1 && change.CostName == "original" && change.ChangeType == "Deleted"),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task DeleteModelCostAsync_WithNonExistentId_ShouldReturnFalse()
        {
            // Arrange
            _mockModelCostRepository.Setup(x => x.GetByIdAsync(999, It.IsAny<CancellationToken>()))
                .ReturnsAsync(default(ModelCost?));

            // Act
            var result = await _service.DeleteModelCostAsync(999);

            // Assert
            result.Should().BeFalse();
            VerifyPriceWrites(Times.Never());
            _mockPublishEndpoint.VerifyNoOtherCalls();
        }

        #endregion
    }
}
