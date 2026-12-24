using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Configuration.Services;
using ConduitLLM.Core.Caching;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Services;
using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.Consumers;
using ConduitLLM.Tests.Admin.Endpoints;
using ConduitLLM.Tests.Core.Caching;
using ConduitLLM.Tests.Messaging;
using ConduitLLM.Tests.TestInfrastructure;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Moq;
using Npgsql;
using ZiggyCreatures.Caching.Fusion;

namespace ConduitLLM.Tests.Admin.Services;

[Collection(ApplicationCacheContractCollection.Name)]
public sealed class ModelCostRepricingTests : RepositoryTestBase
{
    private readonly Mock<IEventBus> _bus = new();
    private readonly ModelCostRepository _repository;

    public ModelCostRepricingTests()
    {
        _repository = new ModelCostRepository(CreateDbContextFactory(), NullLogger<ModelCostRepository>.Instance);
        SeedData(SeedOriginalPrice);
    }

    private static void SeedOriginalPrice(ConduitDbContext context)
    {
        var price = new ModelCost
        {
            Id = 1, CostName = "original", InputCostPerMillionTokens = 2m,
            EffectiveDate = DateTime.UtcNow.AddDays(-1), IsActive = true
        };
        var model = new Model
        {
            Name = "test-model",
            Series = new ModelSeries { Name = "series", Author = new ModelAuthor { Name = "author" } }
        };
        context.ModelProviderTypeAssociations.AddRange(
            new ModelProviderTypeAssociation { Id = 10, Model = model, Identifier = "old", ModelCost = price },
            new ModelProviderTypeAssociation { Id = 20, Model = model, Identifier = "new" });
        context.SaveChanges();
    }

    private AdminModelCostService Service(IModelCostChangeOutbox? outbox = null, IModelCostRepository? repository = null) =>
        new(repository ?? _repository, Mock.Of<IRequestLogRepository>(), NullLogger<AdminModelCostService>.Instance, _bus.Object, outbox);

    private AdminEndpointTestHost Host(IAdminModelCostService? service = null) => AdminEndpointTestHost.Create(services =>
    {
        services.AddHttpContextAccessor();
        services.ConfigureHttpJsonOptions(options => AdminJsonOptions.Configure(options.SerializerOptions));
        services.AddSingleton(service ?? Service());
        services.AddSingleton(CreateDbContextFactory());
        services.AddSingleton<IPricingRulesValidator, PricingRulesValidator>();
        services.AddScoped<ModelCostsEndpoints>();
    }, app => ModelCostsEndpoints.MapModelCostsEndpoints(app), useExceptionHandling: true);

    // Hold the detached read constant while another writer commits before the transaction.
    private sealed class SnapshotRepository(IDbContextFactory<ConduitDbContext> factory, ModelCost snapshot)
        : ModelCostRepository(factory, NullLogger<ModelCostRepository>.Instance)
    {
        public override Task<ModelCost?> GetByIdAsync(int id, CancellationToken cancellationToken = default) =>
            Task.FromResult<ModelCost?>(snapshot);
    }

    [Fact]
    public async Task ClearingLinksCannotRemoveAnotherPricesInterveningClaim()
    {
        await using var context = CreateContext();
        context.ModelCosts.Add(new ModelCost { Id = 2, CostName = "other" });
        await context.SaveChangesAsync();
        var options = new DbContextOptionsBuilder<ConduitDbContext>(Database.Options)
            .AddInterceptors(new ClaimBeforeUnlink()).Options;
        var repository = new ModelCostRepository(new TestDbContextFactory(options), NullLogger<ModelCostRepository>.Instance);

        await Service(repository: repository).UpdateModelCostAsync(1, new UpdateModelCostDto
            { ModelProviderTypeAssociationIds = [] });

        var other = await _repository.GetByIdAsync(2);
        Assert.Equal(10, Assert.Single(other!.ModelProviderTypeAssociations).Id);
        _bus.VerifyNoOtherCalls();
    }

    private sealed class ClaimBeforeUnlink : DbCommandInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith("UPDATE \"ModelIdentifiers\"", StringComparison.Ordinal))
            {
                // SQLite permits only one writer. Inject the other claim immediately before
                // the unlink in this transaction, so its ownership predicate sees the change.
                await using var claim = command.Connection!.CreateCommand();
                claim.Transaction = command.Transaction;
                claim.CommandText = """UPDATE "ModelIdentifiers" SET "ModelCostId" = 2 WHERE "Id" = 10""";
                await claim.ExecuteNonQueryAsync(cancellationToken);
            }
            return result;
        }
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"description":"stale"}""")]
    [InlineData("""{"modelProviderTypeAssociationIds":[20]}""")]
    [InlineData(null)]
    public async Task StalePatchOrDeleteCannotOverwriteInterveningPrice(string? patch)
    {
        var original = await _repository.GetByIdAsync(1);
        await using var other = CreateContext();
        // Leave UpdatedAt untouched to prove the guard is not dependent on clock resolution.
        await other.ModelCosts.ExecuteUpdateAsync(s => s.SetProperty(c => c.InputCostPerMillionTokens, 6m));
        await AssertStaleWriteRejectedAsync(original!, patch);
        await AssertUnchangedAsync(6m);
    }

    [Theory]
    [InlineData("""{"modelProviderTypeAssociationIds":[10]}""")]
    [InlineData(null)]
    public async Task StalePatchOrDeleteCannotOverwriteInterveningAssociationOnlyChange(string? patch)
    {
        var original = (await _repository.GetByIdAsync(1))!;
        var updated = await Service().UpdateModelCostAsync(1, new UpdateModelCostDto
            { ModelProviderTypeAssociationIds = [20] });
        Assert.True(updated!.UpdatedAt > original.UpdatedAt);

        await AssertStaleWriteRejectedAsync(original, patch);
        var saved = (await _repository.GetByIdAsync(1))!;
        Assert.Equal(updated.UpdatedAt, saved.UpdatedAt);
        Assert.Equal(20, Assert.Single(saved.ModelProviderTypeAssociations).Id);
        _bus.Verify(bus => bus.PublishAsync(It.Is<ModelCostChanged>(change =>
            change.ChangedProperties.Contains(nameof(ModelCost.ModelProviderTypeAssociations))),
            It.IsAny<CancellationToken>()), Times.Once);
        _bus.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task UnchangedAssociationsPreserveTimestampAndSkipOutbox()
    {
        var original = (await _repository.GetByIdAsync(1))!;
        var outbox = new Mock<IModelCostChangeOutbox>(MockBehavior.Strict);
        var updated = await Service(outbox.Object).UpdateModelCostAsync(1, new UpdateModelCostDto
            { ModelProviderTypeAssociationIds = [10] });

        Assert.Equal(original.UpdatedAt, updated!.UpdatedAt);
        outbox.VerifyNoOtherCalls();
        await AssertUnchangedAsync();
    }

    private async Task AssertStaleWriteRejectedAsync(ModelCost original, string? patch)
    {
        using var host = Host(Service(repository: new SnapshotRepository(CreateDbContextFactory(), original)));
        using var body = new StringContent(patch ?? "", Encoding.UTF8, "application/merge-patch+json");
        using var response = patch is null
            ? await host.Client.DeleteAsync("/v1/admin/model-costs/1")
            : await host.Client.PatchAsync("/v1/admin/model-costs/1", body);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task PriceDeletedAfterReadReturnsNotFound()
    {
        var original = await _repository.GetByIdAsync(1);
        await using var other = CreateContext();
        await other.ModelCosts.ExecuteDeleteAsync();
        using var host = Host(Service(repository: new SnapshotRepository(CreateDbContextFactory(), original!)));
        using var body = new StringContent("{}", Encoding.UTF8, "application/merge-patch+json");
        using var response = await host.Client.PatchAsync("/v1/admin/model-costs/1", body);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        _bus.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DatabaseFailureDuringEnlistmentIsNotAStalePriceConflict()
    {
        var outbox = new Mock<IModelCostChangeOutbox>();
        outbox.Setup(o => o.EnlistAsync(It.IsAny<DbTransaction>(), It.IsAny<ModelCostChanged>()))
            .ThrowsAsync(new DbUpdateConcurrencyException("Database error", new IOException()));
        using var host = Host(Service(outbox.Object));
        using var response = await host.Client.DeleteAsync("/v1/admin/model-costs/1");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        await AssertUnchangedAsync();
    }

    [Theory]
    [InlineData("perVideo", "0.28")]
    [InlineData("perSecondVideo", "0.045")]
    [InlineData("perImage", "0.06")]
    [InlineData("inferenceSteps", "0.007")]
    [InlineData("tieredTokens", "0.4")]
    [InlineData("rulesBased", "0.06")]
    public async Task ImportSnapshot_WebAdminPreset_SavesAndPricesBothNewAndReassignedRows(
        string formula, string expectedCost)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Join(directory.FullName, "Conduit.slnx")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        var path = Path.Join(directory.FullName, "WebAdmin", "src", "app", "model-costs", "utils", "pricingPresets.json");
        using var presets = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        var configuration = presets.RootElement.GetProperty(formula);
        using var host = Host();
        foreach (var associationId in new[] { 20, 10 })
        {
            using var response = await host.Client.PostAsJsonAsync("/v1/admin/model-costs/import?snapshot=true", new[]
            {
                new
                {
                    costName = "imported",
                    pricingModel = formula,
                    pricingConfiguration = configuration,
                    modelProviderTypeAssociationIds = new[] { associationId },
                    modelType = formula switch
                    {
                        "perVideo" or "perSecondVideo" => "video",
                        "tieredTokens" => "chat",
                        _ => "image"
                    },
                    isActive = true,
                    priority = associationId,
                    description = "Price snapshot",
                    inputCostPerMillionTokens = 0m,
                    outputCostPerMillionTokens = 0m,
                    cachedInputCostPerMillionTokens = associationId == 20 ? 0.1234567891m : (decimal?)null
                }
            });
            var content = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, content);
            using var result = JsonDocument.Parse(content);
            Assert.Equal(1, result.RootElement.GetProperty("successCount").GetInt32());

            var saved = await _repository.GetByCostNameAsync("imported");
            Assert.NotNull(saved);
            Assert.Equal(associationId, Assert.Single(saved.ModelProviderTypeAssociations).Id);
            Assert.Equal(associationId, saved.Priority);
            Assert.Equal("Price snapshot", saved.Description);
            Assert.Equal(associationId == 20 ? 0.1234567891m : (decimal?)null, saved.CachedInputCostPerMillionTokens);
            Assert.Equal(Enum.Parse<PricingModel>(formula, true), saved.PricingModel);
            ModelPricingConfigurationValidator.Validate(saved.PricingModel, saved.PricingConfiguration);
            var reader = new Mock<IModelCostReader>();
            reader.Setup(x => x.GetCostByIdAsync(saved.Id, It.IsAny<CancellationToken>())).ReturnsAsync(saved);
            var calculator = new CostCalculationService(reader.Object, NullLogger<CostCalculationService>.Instance,
                new PricingRulesEvaluator(NullLogger<PricingRulesEvaluator>.Instance));
            var usage = formula switch
            {
                "perVideo" => new Usage { VideoResolution = "768p", VideoDurationSeconds = 6 },
                "perSecondVideo" => new Usage { VideoResolution = "480p", VideoDurationSeconds = 1 },
                "perImage" => new Usage { ImageCount = 1, ImageResolution = "1792x1024" },
                "inferenceSteps" => new Usage { ImageCount = 1, InferenceSteps = 20 },
                "tieredTokens" => new Usage { PromptTokens = 1000, TotalTokens = 1000 },
                _ => new Usage { ImageCount = 1, ImageResolution = "1080p" }
            };
            var amount = await calculator.CalculateCostByIdAsync(saved.Id, usage);
            Assert.Equal(decimal.Parse(expectedCost, System.Globalization.CultureInfo.InvariantCulture), amount);
            Assert.Null(usage.PricingFallbackReason);
        }
    }

    [Fact]
    public async Task ImportSnapshot_UnresolvedIdentifier_RejectsWithoutChangingPriceOrLinks()
    {
        var result = await Service().ImportModelCostsAsync([
            new CreateModelCostDto { CostName = "original", ModelProviderTypeAssociationIds = [20, 999] },
            new CreateModelCostDto { CostName = "original" }
        ], snapshot: true);
        Assert.Equal(2, result.FailureCount);
        await AssertUnchangedAsync();
    }

    [Fact]
    public async Task ImportUsesTheSnapshotBeforeApplyingUpdatedFieldsAndPreservesLinks()
    {
        var result = await Service().ImportModelCostsAsync(
            [new CreateModelCostDto { CostName = "original", InputCostPerMillionTokens = 7m }]);
        Assert.Equal(1, result.SuccessCount);
        var updated = await _repository.GetByIdAsync(1);
        Assert.Equal(7m, updated!.InputCostPerMillionTokens);
        Assert.Equal(10, Assert.Single(updated.ModelProviderTypeAssociations).Id);
        _bus.Verify(bus => bus.PublishAsync(It.Is<ModelCostChanged>(c => c.ChangeType == "Updated"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("""{"inputCostPerMillionTokens":3}""", true)]
    [InlineData("""{"modelProviderTypeAssociationIds":null}""", false)]
    [InlineData("""{"modelProviderTypeAssociationIds":[]}""", false)]
    public async Task MergePatchPreservesOrClearsAssociations(string json, bool preserve)
    {
        using var host = Host();
        using var body = new StringContent(json, Encoding.UTF8, "application/merge-patch+json");
        using var response = await host.Client.PatchAsync("/v1/admin/model-costs/1", body);
        response.EnsureSuccessStatusCode();
        var saved = await _repository.GetByIdAsync(1);
        Assert.Equal(preserve ? 3m : 2m, saved!.InputCostPerMillionTokens);
        if (preserve) Assert.Equal(10, Assert.Single(saved.ModelProviderTypeAssociations).Id);
        else Assert.Empty(saved.ModelProviderTypeAssociations);
        _bus.Verify(bus => bus.PublishAsync(It.Is<ModelCostChanged>(change =>
            change.ChangedProperties.Contains(nameof(ModelCost.ModelProviderTypeAssociations)) == !preserve),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnknownAssociationRejectsTheWholeWrite(bool create)
    {
        using var host = Host();
        const string route = "/v1/admin/model-costs";
        using var body = new StringContent(
            """{"inputCostPerMillionTokens":9,"modelProviderTypeAssociationIds":[20,999]}""",
            Encoding.UTF8, "application/merge-patch+json");
        using var response = create
            ? await host.Client.PostAsJsonAsync(route, new CreateModelCostDto
                { CostName = "new price", ModelProviderTypeAssociationIds = [20, 999] }, AdminJsonOptions.Create())
            : await host.Client.PatchAsync(route + "/1", body);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertUnchangedAsync();
    }

    [Fact]
    public async Task CreateAssignsGeneratedPriceIdAndDispatchesOnlyAfterCommit()
    {
        var outbox = new Mock<IModelCostChangeOutbox>();
        ModelCostChanged? dispatched = null;
        outbox.Setup(o => o.EnlistAsync(It.IsAny<DbTransaction>(), It.IsAny<ModelCostChanged>()))
            .ReturnsAsync((DbTransaction _, ModelCostChanged message) => (Func<Task>)(async () =>
            {
                var committed = await _repository.GetByIdAsync(message.ModelCostId);
                if (committed?.ModelProviderTypeAssociations.Single().Id == 20)
                    dispatched = message;
            }));
        var created = await Service(outbox.Object).CreateModelCostAsync(
            new CreateModelCostDto { CostName = "new price", ModelProviderTypeAssociationIds = [20] });

        Assert.NotNull(dispatched);
        Assert.Equal("Created", dispatched.ChangeType);
        Assert.Equal(created.Id, dispatched.ModelCostId);
        Assert.Equal(20, Assert.Single(created.ModelProviderTypeAssociationIds));
        _bus.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AssociationWriteFailureRollsBackThePriceAndDoesNotStageInvalidation(bool create)
    {
        await using var context = CreateContext();
        await context.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_link BEFORE UPDATE OF "ModelCostId" ON "ModelIdentifiers"
            WHEN NEW."Id" = 20
            BEGIN SELECT RAISE(ABORT, 'association write failed'); END;
            """);
        var outbox = new Mock<IModelCostChangeOutbox>();
        var service = Service(outbox.Object);
        if (create)
            await Assert.ThrowsAsync<SqliteException>(() => service.CreateModelCostAsync(
                new CreateModelCostDto { CostName = "replacement", ModelProviderTypeAssociationIds = [20] }));
        else
            await Assert.ThrowsAsync<SqliteException>(() => service.UpdateModelCostAsync(1, Reprice()));
        outbox.VerifyNoOtherCalls();
        await AssertUnchangedAsync();
    }

    private static UpdateModelCostDto Reprice() => new()
    {
        InputCostPerMillionTokens = 9m, ModelProviderTypeAssociationIds = [20]
    };

    private async Task AssertUnchangedAsync(decimal expectedRate = 2m)
    {
        await using var check = CreateContext();
        Assert.Equal(expectedRate, (await check.ModelCosts.SingleAsync()).InputCostPerMillionTokens);
        Assert.Equal(new int?[] { 1, null }, await check.ModelProviderTypeAssociations
            .OrderBy(a => a.Id).Select(a => a.ModelCostId).ToArrayAsync());
        _bus.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task ManagedLookupsRefreshAtScheduledActivationAndExpiryWithoutWrites(int scheduledPriority) =>
        AssertScheduleAsync(CreateDbContextFactory(), scheduledPriority, "");

    [SkippableFact]
    public async Task PostgreSqlAndRedisObserveScheduledPricesWithoutInvalidation()
    {
        var redis = Environment.GetEnvironmentVariable("CONDUIT_CACHE_TEST_REDIS");
        var postgres = Environment.GetEnvironmentVariable("CONDUIT_CACHE_TEST_POSTGRES");
        Skip.If(string.IsNullOrWhiteSpace(redis) || string.IsNullOrWhiteSpace(postgres),
            "Set CONDUIT_CACHE_TEST_REDIS and CONDUIT_CACHE_TEST_POSTGRES for distributed price scheduling.");
        var database = $"conduit_price_schedule_{Guid.NewGuid():N}";
        var target = new NpgsqlConnectionStringBuilder(postgres) { Database = database, Pooling = false };
        var options = new DbContextOptionsBuilder<ConduitDbContext>().UseNpgsql(target.ConnectionString).Options;
        var factory = new TestDbContextFactory(() => new ConduitDbContext(options));
        await using var context = factory.CreateDbContext();
        await using var connection = new NpgsqlConnection(postgres);
        await connection.OpenAsync();
        await using var create = new NpgsqlCommand($"CREATE DATABASE \"{database}\"", connection);
        await create.ExecuteNonQueryAsync();
        try
        {
            await context.Database.EnsureCreatedAsync();
            SeedOriginalPrice(context);
            await AssertScheduleAsync(factory, 2, redis);
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE \"{database}\"", connection);
            await drop.ExecuteNonQueryAsync();
        }
    }

    private static async Task AssertScheduleAsync(
        IDbContextFactory<ConduitDbContext> factory, int scheduledPriority, string redis)
    {
        var clock = new FusionPricingCacheTests.Clock { Now = new DateTimeOffset(2038, 1, 1, 0, 0, 0, TimeSpan.Zero) };
        var start = clock.Now.AddSeconds(10);
        var end = start.AddSeconds(10);
        await using (var context = await factory.CreateDbContextAsync())
        {
            var existing = await context.ModelCosts.SingleAsync();
            existing.Priority = 1;
            existing.EffectiveDate = clock.Now.AddDays(-1).UtcDateTime;
            var scheduled = new ModelCost
            {
                Id = 2, CostName = "scheduled", Priority = scheduledPriority,
                EffectiveDate = start.UtcDateTime, ExpiryDate = end.UtcDateTime
            };
            var model = await context.Models.SingleAsync();
            context.ModelProviderTypeAssociations.AddRange(
                new() { Provider = ProviderType.OpenAI, Model = model, Identifier = "old", ModelCost = scheduled },
                new() { Provider = ProviderType.Groq, Model = model, Identifier = "next", ModelCost = scheduled });
            await context.SaveChangesAsync();
        }

        var repository = new ModelCostRepository(factory, NullLogger<ModelCostRepository>.Instance);
        using var host = new ServiceCollection().AddLogging().AddDistributedMemoryCache()
            .AddSingleton<TimeProvider>(clock)
            .AddConduitApplicationCache(new ConfigurationBuilder().Build(), $"price-{Guid.NewGuid():N}", redis)
            .BuildServiceProvider();
        if (redis.Length == 0)
            host.GetRequiredKeyedService<IFusionCache>(ApplicationCacheOptions.ServiceKey)
                .SetupDistributedCache(host.GetRequiredService<IDistributedCache>());
        else
            await RedisCacheTestReadiness.WarmAsync(host, ApplicationCacheDomain.Costs);
        var gateway = ActivatorUtilities.CreateInstance<FusionModelCostReader>(host,
            new ModelCostReader(repository, NullLogger<ModelCostReader>.Instance));
        var admin = ActivatorUtilities.CreateInstance<FusionModelCostService>(host,
            new ModelCostService(repository, NullLogger<ModelCostService>.Instance));

        Assert.Null(await gateway.GetCostByIdAsync(2));
        Assert.Null(await gateway.GetCostForModelAsync("next"));
        Assert.Equal(1, (await gateway.GetCostForModelAsync("old"))!.Id);
        Assert.Equal(2, (await admin.ListModelCostsAsync()).Count);
        clock.Now = start;
        Assert.Equal(2, (await admin.GetCostByIdAsync(2))!.Id);
        Assert.Equal(2, (await gateway.GetCostForModelAsync("next"))!.Id);
        var winner = await gateway.GetCostForModelAsync("old");
        Assert.Equal(2, winner!.Id);
        Assert.Equal(2, winner.ModelProviderTypeAssociations.Count);
        Assert.Null(await gateway.GetCostForModelAsync("OLD"));
        clock.Now = end;
        Assert.Null(await gateway.GetCostByIdAsync(2));
        Assert.Null(await admin.GetCostForModelAsync("next"));
        Assert.Equal(1, (await gateway.GetCostForModelAsync("old"))!.Id);
        Assert.Equal(2, (await admin.ListModelCostsAsync()).Count);
    }

    [Theory]
    [InlineData(ModelCostCacheProfile.Complete, false)]
    [InlineData(ModelCostCacheProfile.NativeRuntime, false)]
    [InlineData(ModelCostCacheProfile.Complete, true)]
    [InlineData(ModelCostCacheProfile.NativeRuntime, true)]
    public async Task FailedEnlistmentRollsBackAndDeferredDispatchRefreshesWarmGateway(
        ModelCostCacheProfile profile, bool delete)
    {
        using var host = new ServiceCollection().AddLogging().AddDistributedMemoryCache()
            .AddConduitApplicationCache(new ConfigurationBuilder().Build(), "test", "")
            .BuildServiceProvider();
        host.GetRequiredKeyedService<IFusionCache>(ApplicationCacheOptions.ServiceKey)
            .SetupDistributedCache(host.GetRequiredService<IDistributedCache>());
        var gateway = ActivatorUtilities.CreateInstance<FusionModelCostReader>(host,
            new ModelCostReader(_repository, NullLogger<ModelCostReader>.Instance), profile);
        var original = await gateway.GetCostByIdAsync(1);
        Assert.Equal(2m, original!.InputCostPerMillionTokens);
        Assert.Equal(2m, (await gateway.GetCostForModelAsync("old"))!.InputCostPerMillionTokens);
        Assert.Null(await gateway.GetCostForModelAsync("new"));

        var outbox = new TestOutbox { FailEnlistment = true };
        var service = Service(outbox);
        Task WriteAsync() => delete ? service.DeleteModelCostAsync(1) : service.UpdateModelCostAsync(1, Reprice());
        await Assert.ThrowsAsync<IOException>(WriteAsync);
        await AssertUnchangedAsync();
        Assert.Equal(2m, (await gateway.GetCostByIdAsync(1))!.InputCostPerMillionTokens);

        outbox.FailEnlistment = false;
        await WriteAsync();
        var saved = await _repository.GetByIdAsync(1);
        if (delete) Assert.Null(saved);
        else
        {
            Assert.Equal(9m, saved!.InputCostPerMillionTokens);
            Assert.Equal(20, Assert.Single(saved.ModelProviderTypeAssociations).Id);
        }
        Assert.Equal(1, outbox.DispatchAttempts);
        Assert.Equal(2m, (await gateway.GetCostByIdAsync(1))!.InputCostPerMillionTokens);
        _bus.VerifyNoOtherCalls();

        // Simulate the durable transport retrying after immediate dispatch failed.
        var handler = new ModelCostCacheInvalidationHandler(gateway, null, Mock.Of<IDiscoveryCacheService>(),
            NullLogger<ModelCostCacheInvalidationHandler>.Instance);
        var pending = Assert.IsType<ModelCostChanged>(outbox.Pending);
        Assert.Equal(1, pending.ModelCostId);
        Assert.Equal(delete ? "Deleted" : "Updated", pending.ChangeType);
        Assert.Contains(delete ? "Deleted" : nameof(ModelCost.ModelProviderTypeAssociations), pending.ChangedProperties);
        await handler.HandleAsync(pending, new TestEventContext());
        decimal? expected = delete ? null : 9m;
        Assert.Equal(expected, (await gateway.GetCostByIdAsync(1))?.InputCostPerMillionTokens);
        Assert.Null(await gateway.GetCostForModelAsync("old"));
        Assert.Equal(expected, (await gateway.GetCostForModelAsync("new"))?.InputCostPerMillionTokens);
        Assert.Equal(2m, original.InputCostPerMillionTokens);
    }

    private sealed class TestOutbox : IModelCostChangeOutbox
    {
        public bool FailEnlistment { get; set; }
        public ModelCostChanged? Pending { get; private set; }
        public int DispatchAttempts { get; private set; }

        public async Task<Func<Task>> EnlistAsync(DbTransaction transaction, ModelCostChanged change)
        {
            // The transaction supplied to the outbox must already see both changed rows.
            await using var command = transaction.Connection!.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = change.ChangeType == "Deleted" ? """
                SELECT COUNT(*) FROM "ModelIdentifiers" a WHERE a."Id" = 10 AND a."ModelCostId" IS NULL
                AND NOT EXISTS (SELECT 1 FROM "ModelCosts" c WHERE c."Id" = 1)
                """ : """
                SELECT COUNT(*) FROM "ModelCosts" c JOIN "ModelIdentifiers" a ON a."ModelCostId" = c."Id"
                WHERE a."Id" = 20 AND c."InputCostPerMillionTokens" = 9
                """;
            Assert.Equal(1L, await command.ExecuteScalarAsync());
            if (FailEnlistment) throw new IOException("Outbox unavailable");
            Pending = change;
            return () =>
            {
                DispatchAttempts++;
                throw new IOException("Immediate delivery unavailable");
            };
        }
    }
}
