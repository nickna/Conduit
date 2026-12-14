using System.Data.Common;
using System.Net;

using ConduitLLM.Admin.Services;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Configuration.Models;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Core.Caching;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Services;
using ConduitLLM.Gateway.Consumers;
using ConduitLLM.Tests.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Data;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Enums;
using ConduitLLM.Configuration.Options;
using ConduitLLM.Tests.TestInfrastructure;

using AwesomeAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Moq;
using Moq.Protected;

using Xunit;

namespace ConduitLLM.Tests.Admin.Services
{
    /// <summary>
    /// Tests for OpenRouter drift detection: pricing/capability drift, model-removed, and idempotent
    /// re-detection. Uses an in-memory DbContext and a mocked catalog fetch.
    /// </summary>
    [Trait("Category", "Unit")]
    [Trait("Component", "Admin")]
    public class OpenRouterDriftDetectionServiceTests : IDisposable
    {
        private readonly DbContextOptions<ConduitDbContext> _dbOptions;
        private readonly Mock<IDbContextFactory<ConduitDbContext>> _dbFactory;
        private readonly SqliteTestDatabase _database;

        public OpenRouterDriftDetectionServiceTests()
        {
            _database = new SqliteTestDatabase();
            _dbOptions = _database.Options;
            _dbFactory = new Mock<IDbContextFactory<ConduitDbContext>>();
            _dbFactory.Setup(x => x.CreateDbContextAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => _database.CreateContext());
        }

        private void SeedOpenRouterMapping(bool withCost = true)
        {
            using var db = new ConduitDbContext(_dbOptions);
            db.Providers.Add(new Provider { Id = 1, ProviderType = ProviderType.OpenRouter, ProviderName = "OpenRouter", IsEnabled = true });
            db.ModelAuthors.Add(new ModelAuthor { Id = 1, Name = "Anthropic" });
            db.ModelSeries.Add(new ModelSeries { Id = 1, AuthorId = 1, Name = "Claude", Parameters = "{}" });
            db.Models.Add(new Model { Id = 1, Name = "Claude 3.5 Sonnet", ModelSeriesId = 1, SupportsVision = false, SupportsFunctionCalling = false, SupportsImageGeneration = false });
            if (withCost)
            {
                db.ModelCosts.Add(new ModelCost { Id = 1, CostName = "claude", InputCostPerMillionTokens = 3.0m, OutputCostPerMillionTokens = 15.0m, IsActive = true });
            }
            db.ModelProviderTypeAssociations.Add(new ModelProviderTypeAssociation
            {
                Id = 1,
                ModelId = 1,
                ModelCostId = withCost ? 1 : null,
                Provider = ProviderType.OpenRouter,
                OperationalCapabilitiesJson = ModelCapabilityResolver.SerializeOverrides(new() { SupportsStreaming = false }),
                Identifier = "anthropic/claude-3.5-sonnet"
            });
            db.ModelProviderMappings.Add(new ModelProviderMapping
            {
                Id = 1,
                ProviderId = 1,
                ProviderModelId = "anthropic/claude-3.5-sonnet",
                ModelAlias = "claude",
                ModelProviderTypeAssociationId = 1,
                IsEnabled = true
            });
            db.SaveChanges();
        }

        private OpenRouterDriftDetectionService CreateService(string catalogJson)
        {
            var handler = new Mock<HttpMessageHandler>();
            handler.Protected()
                .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
                .ReturnsAsync(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(catalogJson) });
            var httpFactory = new Mock<IHttpClientFactory>();
            httpFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(handler.Object));

            var options = Options.Create(new OpenRouterSyncOptions { ModelsEndpoint = "https://test.invalid/models" });
            var logger = new Mock<ILogger<OpenRouterDriftDetectionService>>();
            return new OpenRouterDriftDetectionService(_dbFactory.Object, httpFactory.Object, options, logger.Object);
        }

        private AdminProviderSyncService CreateReviewer(IEventBus bus, IAdminModelProviderMappingService mappings = null)
        {
            var factory = _database.CreateDbContextFactory();
            mappings ??= new AdminModelProviderMappingService(
                new ModelProviderMappingRepository(factory, NullLogger<ModelProviderMappingRepository>.Instance),
                new ProviderRepository(factory, NullLogger<ProviderRepository>.Instance),
                new ModelRepository(factory, NullLogger<ModelRepository>.Instance),
                NullLogger<AdminModelProviderMappingService>.Instance, bus);
            return new AdminProviderSyncService(factory, Mock.Of<IAdminModelCostService>(), mappings,
                NullLogger<AdminProviderSyncService>.Instance, bus);
        }

        [Theory]
        [InlineData(DriftType.ModelRemoved)]
        [InlineData(DriftType.ModelDeprecated)]
        public async Task ApprovalDisablesMappingAndExpiresWarmGatewayRoutingAsync(DriftType type)
        {
            SeedOpenRouterMapping();
            await CreateService(type == DriftType.ModelRemoved ? """{"data":[]}""" :
                """{"data":[{"id":"anthropic/claude-3.5-sonnet","expiration_date":"2030-01-01"}]}""")
                .RunSyncAsync("Manual");
            using var db = _database.CreateContext();
            var id = db.ProviderMetadataDriftItems.Where(i => i.DriftType == type).Select(i => i.Id).Single();
            var bus = new Mock<IEventBus>();
            var reviewer = CreateReviewer(bus.Object);

            var services = new ServiceCollection().AddLogging();
            services.AddConduitApplicationCache(new ConfigurationBuilder().Build(), "test", "");
            services.AddSingleton<IModelMappingCacheInvalidator, ModelMappingCacheInvalidator>();
            using var gateway = services.BuildServiceProvider();
            var reader = ActivatorUtilities.CreateInstance<FusionModelProviderMappingService>(gateway,
                new ModelProviderMappingReader(new ModelProviderMappingRepository(_database.CreateDbContextFactory(),
                    NullLogger<ModelProviderMappingRepository>.Instance)));
            Assert.NotNull(await reader.GetMappingByModelAliasAsync("claude"));

            var result = type == DriftType.ModelRemoved
                ? await reviewer.ApplyAsync(id, "reviewer")
                : Assert.Single((await reviewer.ApplyBulkAsync([id], "reviewer")).Results);
            Assert.True(result.Success, result.Error);
            Assert.False(db.ModelProviderMappings.Single().IsEnabled);
            Assert.Equal(DriftStatus.Applied, db.ProviderMetadataDriftItems.Single(i => i.Id == id).Status);
            Assert.False((await reviewer.ApplyAsync(id, "reviewer")).Success);

            var change = Assert.IsType<ModelMappingChanged>(Assert.Single(bus.Invocations).Arguments[0]);
            Assert.False(change.IsEnabled);
            Assert.Equal("claude", change.ModelAlias);
            var discovery = new Mock<IDiscoveryCacheService>();
            await new ModelMappingCacheInvalidationHandler(gateway.GetRequiredService<IModelMappingCacheInvalidator>(),
                discovery.Object, NullLogger<ModelMappingCacheInvalidationHandler>.Instance)
                .HandleAsync(change, new TestEventContext());
            discovery.Verify(d => d.InvalidateAllDiscoveryAsync(It.IsAny<CancellationToken>()), Times.Once);
            Assert.Null(await reader.GetMappingByModelAliasAsync("claude"));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task MovedOrConcurrentlyUpdatedMappingLeavesReviewPendingAsync(bool moved)
        {
            SeedOpenRouterMapping();
            await CreateService("""{"data":[]}""").RunSyncAsync("Manual");
            using var db = _database.CreateContext();
            var id = db.ProviderMetadataDriftItems.Select(i => i.Id).Single();
            var bus = new Mock<IEventBus>();
            var writer = new Mock<IAdminModelProviderMappingService>();
            writer.Setup(w => w.DisableMappingAsync(It.IsAny<ModelProviderMapping>()))
                .ReturnsAsync(new ModelMappingWriteResult(ModelMappingWriteStatus.Conflict));
            if (moved)
            {
                db.ModelProviderMappings.Single().ProviderModelId = "different/model";
                db.SaveChanges();
            }

            var result = await CreateReviewer(bus.Object, writer.Object).ApplyAsync(id, "reviewer");
            Assert.False(result.Success);
            Assert.True(result.Stale);
            writer.Verify(w => w.DisableMappingAsync(It.IsAny<ModelProviderMapping>()), moved ? Times.Never() : Times.Once());
            Assert.True(db.ModelProviderMappings.Single().IsEnabled);
            Assert.Equal(DriftStatus.Pending, db.ProviderMetadataDriftItems.Single().Status);
            bus.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task ApprovalCommittedDuringSyncPreventsRetirementAndReplacementAsync()
        {
            SeedOpenRouterMapping();
            await CreateService("""{"data":[]}""").RunSyncAsync("Manual");
            using var db = _database.CreateContext();
            db.ModelProviderMappings.Single().ProviderModelId = "renamed";
            db.SaveChanges();

            var options = new DbContextOptionsBuilder<ConduitDbContext>(_dbOptions)
                .AddInterceptors(new ApproveBeforeRetirement(db)).Options;
            _dbFactory.Setup(x => x.CreateDbContextAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => new ConduitDbContext(options));
            var result = await CreateService("""{"data":[]}""").RunSyncAsync("Manual");

            Assert.Equal("Completed", result.Status);
            Assert.Equal(0, result.ItemsAutoResolved);
            Assert.Equal(0, result.ItemsCreated);
            var original = db.ProviderMetadataDriftItems.Single();
            Assert.Equal(DriftStatus.Applied, original.Status);
            Assert.Equal("reviewer", original.ResolvedBy);
        }

        private sealed class ApproveBeforeRetirement(ConduitDbContext reviewer) : DbTransactionInterceptor
        {
            public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
                DbConnection connection, TransactionStartingEventData eventData,
                InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
            {
                // Let the reviewer win after detection has read the pending row.
                var pending = eventData.Context?.ChangeTracker.Entries<ProviderMetadataDriftItem>()
                    .SingleOrDefault(entry => entry.Entity.Status == DriftStatus.Pending);
                if (pending != null)
                    await reviewer.ProviderMetadataDriftItems.Where(x => x.Id == pending.Entity.Id)
                        .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, DriftStatus.Applied)
                            .SetProperty(x => x.ResolvedBy, "reviewer"), cancellationToken);
                return result;
            }
        }

        [Fact]
        public async Task RepeatedSyncCannotRetargetAnApprovalToANewProviderAsync()
        {
            SeedOpenRouterMapping();
            var detector = CreateService("""{"data":[]}""");
            await detector.RunSyncAsync("Manual");
            using var db = _database.CreateContext();
            var original = db.ProviderMetadataDriftItems.Select(i => i.Id).Single();
            db.Providers.Add(new Provider { Id = 2, ProviderType = ProviderType.OpenRouter, ProviderName = "Other" });
            db.ModelProviderMappings.Single().ProviderId = 2;
            db.SaveChanges();
            await detector.RunSyncAsync("Manual");

            var bus = new Mock<IEventBus>();
            Assert.False((await CreateReviewer(bus.Object).ApplyAsync(original, "reviewer")).Success);
            Assert.Equal(DriftStatus.AutoResolved, db.ProviderMetadataDriftItems.Single(i => i.Id == original).Status);
            Assert.Equal(2, db.ProviderMetadataDriftItems.Single(i => i.Status == DriftStatus.Pending).ProviderId);
            Assert.True(db.ModelProviderMappings.AsNoTracking().Single().IsEnabled);
            bus.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task ApprovedCapabilitiesAndTokenLimitsChangeOnlyTheProviderAndInvalidateBothTimesAsync()
        {
            SeedOpenRouterMapping();
            await CreateService("""
                {"data":[{"id":"anthropic/claude-3.5-sonnet","context_length":8192,
                  "architecture":{"input_modalities":["text","image"],"output_modalities":["text"]},
                  "supported_parameters":["tools"]}]}
                """).RunSyncAsync("Manual");
            using var db = _database.CreateContext();
            var ids = db.ProviderMetadataDriftItems
                .Where(i => i.DriftType == DriftType.ContextWindow || i.DriftType == DriftType.Capabilities)
                .Select(i => i.Id).ToList();
            var bus = new Mock<IEventBus>();
            var results = await CreateReviewer(bus.Object).ApplyBulkAsync(ids, "reviewer");
            Assert.All(results.Results, result => Assert.True(result.Success, result.Error));
            Assert.Equal(2, results.SucceededCount);
            var association = db.ModelProviderTypeAssociations.Include(a => a.Model).Single();
            Assert.Equal(8192, association.MaxInputTokens);
            Assert.Null(association.Model.MaxInputTokens);
            Assert.False(association.Model.SupportsVision);
            Assert.True(ModelCapabilityResolver.Resolve(association.Model, association).SupportsVision);
            Assert.False(ModelCapabilityResolver.DeserializeOverrides(association.OperationalCapabilitiesJson).SupportsStreaming);
            bus.Verify(b => b.PublishAsync(It.Is<ModelUpdated>(m => m.ModelId == 1 &&
                m.ChangeType == "IdentifierUpdated"), It.IsAny<CancellationToken>()), Times.Exactly(2));
        }

        [Fact]
        public async Task RunSyncAsync_DetectsPricingAndCapabilityDrift()
        {
            // Arrange — provider raised prompt price to $4/M and now reports image input (vision)
            SeedOpenRouterMapping();
            var catalog = "{\"data\":[{\"id\":\"anthropic/claude-3.5-sonnet\"," +
                          "\"pricing\":{\"prompt\":\"0.000004\",\"completion\":\"0.000015\"}," +
                          "\"architecture\":{\"input_modalities\":[\"text\",\"image\"],\"output_modalities\":[\"text\"]}," +
                          "\"supported_parameters\":[\"tools\"]}]}";
            var service = CreateService(catalog);

            // Act
            var run = await service.RunSyncAsync("Manual");

            // Assert
            run.Status.Should().Be("Completed");
            using var db = new ConduitDbContext(_dbOptions);
            var items = db.ProviderMetadataDriftItems.ToList();
            items.Select(i => i.DriftType).Should().Contain(DriftType.Pricing);
            items.Select(i => i.DriftType).Should().Contain(DriftType.Capabilities);
            items.Should().OnlyContain(i => i.Status == DriftStatus.Pending);
        }

        [Fact]
        public async Task RunSyncAsync_ModelNotInCatalog_CreatesModelRemovedDrift()
        {
            // Arrange — catalog does not contain the mapped model
            SeedOpenRouterMapping();
            var service = CreateService("{\"data\":[{\"id\":\"some/other-model\",\"pricing\":{\"prompt\":\"0.000001\",\"completion\":\"0.000002\"}}]}");

            // Act
            await service.RunSyncAsync("Manual");

            // Assert
            using var db = new ConduitDbContext(_dbOptions);
            db.ProviderMetadataDriftItems.Select(i => i.DriftType).Should().Contain(DriftType.ModelRemoved);
        }

        [Fact]
        public async Task RunSyncAsync_RunTwice_DoesNotDuplicatePendingItems()
        {
            // Arrange
            SeedOpenRouterMapping();
            var catalog = "{\"data\":[{\"id\":\"anthropic/claude-3.5-sonnet\"," +
                          "\"pricing\":{\"prompt\":\"0.000004\",\"completion\":\"0.000015\"}}]}";
            var service = CreateService(catalog);

            // Act
            await service.RunSyncAsync("Manual");
            var secondRun = await service.RunSyncAsync("Manual");

            // Assert — the second run refreshes the existing pending pricing item, not duplicates it
            using var db = new ConduitDbContext(_dbOptions);
            db.ProviderMetadataDriftItems.Count(i => i.DriftType == DriftType.Pricing && i.Status == DriftStatus.Pending)
                .Should().Be(1);
            secondRun.ItemsUpdated.Should().BeGreaterThan(0);
        }

        [Fact]
        public async Task RunSyncAsync_NoModelCost_DetectsMissingCost()
        {
            // Arrange — mapping has no ModelCost but the provider publishes pricing
            SeedOpenRouterMapping(withCost: false);
            var service = CreateService("{\"data\":[{\"id\":\"anthropic/claude-3.5-sonnet\",\"pricing\":{\"prompt\":\"0.000003\",\"completion\":\"0.000015\"}}]}");

            // Act
            await service.RunSyncAsync("Manual");

            // Assert
            using var db = new ConduitDbContext(_dbOptions);
            db.ProviderMetadataDriftItems.Select(i => i.DriftType).Should().Contain(DriftType.MissingCost);
        }

        [Fact]
        public async Task RunSyncAsync_CancelledCatalogFetch_PersistsCancelledWithoutDriftMutations()
        {
            SeedOpenRouterMapping();
            using var cancellation = new CancellationTokenSource();
            var handler = new Mock<HttpMessageHandler>();
            handler.Protected().Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
                .Returns(async (HttpRequestMessage _, CancellationToken token) =>
                {
                    cancellation.Cancel();
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                    return new HttpResponseMessage(HttpStatusCode.OK);
                });
            var factory = new Mock<IHttpClientFactory>();
            factory.Setup(service => service.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(handler.Object));
            var service = new OpenRouterDriftDetectionService(_dbFactory.Object, factory.Object,
                Options.Create(new OpenRouterSyncOptions { ModelsEndpoint = "https://test.invalid/models" }),
                Mock.Of<ILogger<OpenRouterDriftDetectionService>>());
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.RunSyncAsync("Manual", cancellation.Token));
            await using var verification = _database.CreateContext();
            var run = await verification.ProviderMetadataSyncRuns.SingleAsync();
            run.Status.Should().Be("Cancelled");
            run.CompletedAt.Should().NotBeNull();
            (await verification.ProviderMetadataDriftItems.CountAsync()).Should().Be(0);
        }

        public void Dispose() => _database.Dispose();
    }
}
