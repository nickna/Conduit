using System.Data.Common;

using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Tests.TestInfrastructure;

using Microsoft.Extensions.Logging;

using Moq;

namespace ConduitLLM.Tests.Admin.Services
{
    public partial class AdminModelCostServiceTests : IDisposable
    {
        private readonly Mock<IModelCostRepository> _mockModelCostRepository;
        private readonly Mock<IRequestLogRepository> _mockRequestLogRepository;
        private readonly Mock<IEventBus> _mockPublishEndpoint;
        private readonly Mock<ILogger<AdminModelCostService>> _mockLogger;
        private readonly AdminModelCostService _service;
        private readonly SqliteTestDatabase _database;

        public AdminModelCostServiceTests()
        {
            _mockModelCostRepository = new Mock<IModelCostRepository>();
            _mockRequestLogRepository = new Mock<IRequestLogRepository>();
            _mockPublishEndpoint = new Mock<IEventBus>();
            _mockLogger = new Mock<ILogger<AdminModelCostService>>();

            _database = new SqliteTestDatabase();

            _service = new AdminModelCostService(
                _mockModelCostRepository.Object,
                _mockRequestLogRepository.Object,
                _mockLogger.Object,
                _mockPublishEndpoint.Object);
        }

        private AdminModelCostService CreateDatabaseService() => new(
            new ModelCostRepository(_database.CreateDbContextFactory(), Mock.Of<ILogger<ModelCostRepository>>()),
            _mockRequestLogRepository.Object, _mockLogger.Object, _mockPublishEndpoint.Object);

        private void SetupPriceWrite(int id, Action<ModelCost>? observe = null)
        {
            _mockModelCostRepository.Setup(x => x.SaveWithAssociationsAsync(
                    It.IsAny<ModelCost?>(), It.IsAny<ModelCost>(), It.IsAny<IReadOnlyCollection<int>?>(), null, It.IsAny<CancellationToken>()))
                .Callback<ModelCost?, ModelCost, IReadOnlyCollection<int>?, Func<DbTransaction, int, bool, Task>?, CancellationToken>(
                    (_, price, _, _, _) => observe?.Invoke(price))
                .ReturnsAsync((id, false));
        }

        private void VerifyPriceWrites(Times times) =>
            _mockModelCostRepository.Verify(x => x.SaveWithAssociationsAsync(
                It.IsAny<ModelCost?>(), It.IsAny<ModelCost?>(), It.IsAny<IReadOnlyCollection<int>?>(),
                It.IsAny<Func<DbTransaction, int, bool, Task>?>(), It.IsAny<CancellationToken>()), times);

        public void Dispose()
        {
            _database.Dispose();
        }

        private ConduitDbContext CreateDbContext()
        {
            return _database.CreateContext();
        }

        private static void AddModels(ConduitDbContext context, params int[] modelIds)
        {
            foreach (var modelId in modelIds)
            {
                context.Models.Add(new Model
                {
                    Id = modelId,
                    Name = $"admin-cost-model-{modelId}",
                    Series = new ModelSeries
                    {
                        Id = modelId,
                        Name = $"admin-cost-series-{modelId}",
                        Parameters = "{}",
                        Author = new ModelAuthor
                        {
                            Id = modelId,
                            Name = $"admin-cost-author-{modelId}"
                        }
                    }
                });
            }
        }
    }
}
