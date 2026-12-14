using System.Data.Common;
using System.Net.Http.Json;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Configuration.ModelCatalogs;
using ConduitLLM.Configuration.Models;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Tests.Admin.Endpoints;
using ConduitLLM.Tests.Configuration.Data;
using ConduitLLM.Tests.Configuration.ModelCatalogs;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace ConduitLLM.Tests.Admin.Services;

[Collection("MigrationEnvironment")]
[Trait("Component", "ReleaseMigration")]
public sealed class ModelCatalogServiceTests
{
    private readonly Mock<IEventBus> _events = new();
    private readonly Mock<IModelCatalogClient> _client = new();
    private readonly string[] _providers = ["groq", "openrouter"];
    private const string Identifier = "test/Model";

    private static CatalogSnapshot Snapshot(decimal rate = 1.25m, string version = "v1")
    {
        var file = new CatalogFile("file", version);
        var manifest = new CatalogManifest(1, version, DateTimeOffset.UnixEpoch, [
            new("groq", "Groq", 2, 1, file, file), new("openrouter", "OpenRouter", 13, 1, file, file)]);
        return new CatalogSnapshot(manifest, manifest.Providers.Select(entry => new ProviderCatalog(
            entry.Id, new ProviderCatalogConfiguration { ProviderType = entry.ProviderType },
            new Dictionary<string, ProviderCatalogModel>
            {
                [Identifier] = new()
                {
                    Name = "Model", Owner = "test", Series = "Series", Family = "Family", SupportsChat = true,
                    MaxInputTokens = 4096, MaxOutputTokens = 1024, InputModalities = ["text"], OutputModalities = ["text"],
                    CapabilitySource = ModelCapabilitySource.ProviderApi, CapabilitiesLastVerifiedAt = DateTime.UnixEpoch.AddTicks(17)
                }
            },
            new Dictionary<string, CatalogPrice>
            {
                [Identifier] = new() { Status = "priced", PricingModel = "standard", Rates = new()
                {
                    InputPerMillionTokens = entry.Id == "groq" ? rate : 0.1234567891m,
                    OutputPerMillionTokens = 2m
                } }
            })).ToArray());
    }

    private void Serve(CatalogSnapshot snapshot) =>
        _client.Setup(c => c.LoadAsync(It.IsAny<string[]>(), "all", It.IsAny<CancellationToken>())).ReturnsAsync(snapshot);

    private sealed class Factory(string connectionString) : IDbContextFactory<ConduitDbContext>
    {
        public ConduitDbContext CreateDbContext() => new(new DbContextOptionsBuilder<ConduitDbContext>()
            .UseNpgsql(connectionString, pg => pg.EnableRetryOnFailure()).Options);
    }

    private async Task<ModelCatalogService> ServiceAsync(Factory factory, IModelCatalogOutbox? outbox = null)
    {
        await using var db = factory.CreateDbContext();
        await db.Database.MigrateAsync();
        Serve(Snapshot());
        return new ModelCatalogService(_client.Object, factory, _events.Object,
            NullLogger<ModelCatalogService>.Instance, outbox);
    }

    private static CatalogApplyRequest SelectDefaults(CatalogPreview preview) =>
        new(preview.Items.Select(x => x.Provider).Distinct().ToArray(), "all", preview.Token,
            preview.Items.Select(item => new CatalogSelection(item.Provider, item.Identifier,
                item.ModelAction is "create" or "update", item.PriceAction is "create" or "update"))
                .Where(x => x.Model || x.Price).ToArray());

    [SkippableFact]
    public async Task SeparateProviderPrices_RepeatIsNoOp_ImportedChangeUpdatesOnlyItsProvider()
    {
        await using var database = await ReleaseMigrationCommandTests.TemporaryDatabase.CreateAsync();
        var factory = new Factory(database.ConnectionString);
        var service = await ServiceAsync(factory);
        var request = new CatalogPreviewRequest(_providers, "all");
        var first = await service.PreviewAsync(request, default);
        await using var db = factory.CreateDbContext();
        Assert.False(await db.Models.AnyAsync());
        var selection = SelectDefaults(first);
        var bad = selection with { Selections = [new("groq", Identifier, false, true)] };
        await Assert.ThrowsAsync<ArgumentException>(() => service.ApplyAsync(bad, default));
        Assert.Equal(new CatalogApplyResult(2, 0, 2, 0, 0), await service.ApplyAsync(selection, default));
        _events.Verify(x => x.PublishAsync(It.Is<ModelCostChanged>(m => m.AdditionalModelCostIds!.Length == 1),
            It.IsAny<CancellationToken>()), Times.Once);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.ApplyAsync(selection, default));
        Assert.Single(await db.Models.ToListAsync());
        Assert.Equal(2, await db.ModelCosts.CountAsync());
        Assert.Equal(2, await db.ModelCostCatalogSources.CountAsync());
        var second = await service.PreviewAsync(request, default);
        Assert.All(second.Items, i =>
        {
            Assert.Equal("unchanged", i.ModelAction);
            Assert.Equal("unchanged", i.PriceAction);
        });

        Serve(Snapshot(0.45m, "v2"));
        var update = SelectDefaults(await service.PreviewAsync(request, default));
        Assert.Equal("groq", Assert.Single(update.Selections).Provider);
        Serve(Snapshot(0.65m, "v3"));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.ApplyAsync(update, default));
        var revised = SelectDefaults(await service.PreviewAsync(request, default));
        Assert.Equal(new CatalogApplyResult(0, 0, 0, 1, 1), await service.ApplyAsync(revised, default));
        var links = await db.ModelProviderTypeAssociations.Include(x => x.ModelCost).ToListAsync();
        Assert.Equal(0.65m, links.Single(x => x.Provider == ProviderType.Groq).ModelCost!.InputCostPerMillionTokens);
        Assert.Equal(0.1234567891m, links.Single(x => x.Provider == ProviderType.OpenRouter).ModelCost!.InputCostPerMillionTokens);
    }

    [SkippableFact]
    public async Task ManualEditInvalidatesPreviewAndSharedPricesRequireIndividualSelection()
    {
        await using var database = await ReleaseMigrationCommandTests.TemporaryDatabase.CreateAsync();
        var factory = new Factory(database.ConnectionString);
        var service = await ServiceAsync(factory);
        var request = new CatalogPreviewRequest(_providers, "all");
        await service.ApplyAsync(SelectDefaults(await service.PreviewAsync(request, default)), default);
        Serve(Snapshot(0.99m, "v2"));
        var update = SelectDefaults(await service.PreviewAsync(request, default));
        await using var db = factory.CreateDbContext();
        var links = await db.ModelProviderTypeAssociations.Include(x => x.ModelCost).ToListAsync();
        var groq = links.Single(x => x.Provider == ProviderType.Groq);
        var other = links.Single(x => x.Provider == ProviderType.OpenRouter);
        groq.ModelCost!.InputCostPerMillionTokens = 8m;
        groq.CapabilitySource = ModelCapabilitySource.Manual;
        groq.MaxInputTokens = 9999;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.ApplyAsync(update, default));
        var local = await service.PreviewAsync(request, default);
        Assert.Equal("local", local.Items.First(x => x.Provider == "groq").PriceAction);
        Assert.Empty(SelectDefaults(local).Selections);
        other.ModelCostId = groq.ModelCostId;
        await db.SaveChangesAsync();
        var shared = await service.PreviewAsync(request, default);
        Assert.All(shared.Items, x => Assert.Equal("shared", x.PriceAction));
        await service.ApplyAsync(new(_providers, "all", shared.Token, [new("groq", Identifier, false, true)]), default);
        db.ChangeTracker.Clear();
        var after = await db.ModelProviderTypeAssociations.Include(x => x.ModelCost).ToListAsync();
        Assert.Equal(8m, after.Single(x => x.Provider == ProviderType.OpenRouter).ModelCost!.InputCostPerMillionTokens);
        Assert.Equal(0.99m, after.Single(x => x.Provider == ProviderType.Groq).ModelCost!.InputCostPerMillionTokens);
        Assert.Equal(9999, after.Single(x => x.Provider == ProviderType.Groq).MaxInputTokens);
    }

    [SkippableFact]
    public async Task LocalRulesStayIntactWhenAnAdministratorAdoptsASeparateCatalogRate()
    {
        await using var database = await ReleaseMigrationCommandTests.TemporaryDatabase.CreateAsync();
        var factory = new Factory(database.ConnectionString);
        var service = await ServiceAsync(factory);
        var request = new CatalogPreviewRequest(_providers, "all");
        await service.ApplyAsync(SelectDefaults(await service.PreviewAsync(request, default)), default);
        await using var db = factory.CreateDbContext();
        var link = await db.ModelProviderTypeAssociations.Include(x => x.ModelCost)
            .SingleAsync(x => x.Provider == ProviderType.Groq);
        var localId = link.ModelCost!.Id;
        link.ModelCost.BatchProcessingMultiplier = 0.6m;
        link.ModelCost.SupportsBatchProcessing = true;
        await db.SaveChangesAsync();
        // Simulate a legacy installation with no catalog history.
        await db.ModelCostCatalogSources.ExecuteDeleteAsync();
        var preview = await service.PreviewAsync(request, default);
        Assert.All(preview.Items, x => Assert.Equal("local", x.PriceAction));
        Assert.Empty(SelectDefaults(preview).Selections);
        await service.ApplyAsync(new(_providers, "all", preview.Token, [new("groq", Identifier, false, true)]), default);
        db.ChangeTracker.Clear();
        Assert.Equal(0.6m, (await db.ModelCosts.SingleAsync(x => x.Id == localId)).BatchProcessingMultiplier);
        var source = await db.ModelCostCatalogSources.SingleAsync();
        Assert.NotEqual(localId, source.ModelCostId);
        var next = await service.PreviewAsync(request, default);
        Assert.Equal("unchanged", next.Items.Single(x => x.Provider == "groq").PriceAction);
        Assert.Equal("local", next.Items.Single(x => x.Provider == "openrouter").PriceAction);
    }

    [SkippableFact]
    public async Task InvalidSelectionsLeaveThePreviewAndDatabaseUnchanged()
    {
        await using var database = await ReleaseMigrationCommandTests.TemporaryDatabase.CreateAsync();
        var factory = new Factory(database.ConnectionString);
        var service = await ServiceAsync(factory);
        var request = new CatalogPreviewRequest(_providers, "all");
        var preview = await service.PreviewAsync(request, default);
        var apply = SelectDefaults(preview);
        var first = apply.Selections[0];
        CatalogSelection[][] invalid =
        [
            [null!],
            [first with { Model = false, Price = false }],
            [first with { Identifier = "unknown" }],
            [first, first],
            [first with { Model = false }]
        ];
        foreach (var selections in invalid)
            await Assert.ThrowsAsync<ArgumentException>(() => service.ApplyAsync(apply with { Selections = selections }, default));

        Assert.Equal(preview.Token, (await service.PreviewAsync(request, default)).Token);
        _events.VerifyNoOtherCalls();
        await service.ApplyAsync(apply, default);
        var unchanged = await service.PreviewAsync(request, default);
        var repeat = apply with { Token = unchanged.Token };
        await Assert.ThrowsAsync<ArgumentException>(() => service.ApplyAsync(repeat, default));
        await Assert.ThrowsAsync<ArgumentException>(() => service.ApplyAsync(
            repeat with { Selections = [first with { Model = false }] }, default));
    }

    [SkippableFact]
    public async Task FailedImmediateDispatchDoesNotReportACommittedImportAsFailed()
    {
        await using var database = await ReleaseMigrationCommandTests.TemporaryDatabase.CreateAsync();
        var factory = new Factory(database.ConnectionString);
        var outbox = new Mock<IModelCatalogOutbox>(MockBehavior.Strict);
        outbox.Setup(x => x.EnlistAsync(It.IsAny<DbTransaction>(), It.IsAny<ModelCostChanged>()))
            .ReturnsAsync(() => Task.FromException(new TimeoutException("transport unavailable")));
        var service = await ServiceAsync(factory, outbox.Object);
        var request = new CatalogPreviewRequest(_providers, "all");
        var selection = SelectDefaults(await service.PreviewAsync(request, default));

        Assert.Equal(new CatalogApplyResult(2, 0, 2, 0, 0), await service.ApplyAsync(selection, default));
        Assert.Empty(SelectDefaults(await service.PreviewAsync(request, default)).Selections);
        outbox.Verify(x => x.EnlistAsync(It.IsAny<DbTransaction>(), It.IsAny<ModelCostChanged>()), Times.Once);
        outbox.VerifyNoOtherCalls();
    }

    [SkippableFact]
    public async Task ModelOnlyImportEnlistsDiscoveryBeforeCommitAndDispatchesAfterCommit()
    {
        await using var database = await ReleaseMigrationCommandTests.TemporaryDatabase.CreateAsync();
        var factory = new Factory(database.ConnectionString);
        var outbox = new Mock<IModelCatalogOutbox>(MockBehavior.Strict);
        var service = await ServiceAsync(factory, outbox.Object);
        var preview = await service.PreviewAsync(new(_providers, "all"), default);
        var selection = new CatalogApplyRequest(_providers, "all", preview.Token, [new("groq", Identifier, true, false)]);
        var dispatched = false;
        outbox.Setup(x => x.EnlistAsync(It.IsAny<DbTransaction>(),
                It.Is<DiscoveryCacheInvalidationRequested>(e => e.CorrelationId == preview.Token)))
            .ThrowsAsync(new IOException("discovery outbox unavailable"));
        await Assert.ThrowsAsync<IOException>(() => service.ApplyAsync(selection, default));
        await using var db = factory.CreateDbContext();
        Assert.False(await db.Models.AnyAsync());

        outbox.Setup(x => x.EnlistAsync(It.IsAny<DbTransaction>(),
                It.Is<DiscoveryCacheInvalidationRequested>(e => e.CorrelationId == preview.Token)))
            .Returns(async (DbTransaction transaction, DiscoveryCacheInvalidationRequested _) =>
            {
                await using var command = transaction.Connection!.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """SELECT COUNT(*) FROM "ModelIdentifiers" """;
                Assert.Equal(1L, await command.ExecuteScalarAsync());
                Assert.False(await db.Models.AnyAsync());
                return async () => dispatched = await db.Models.AnyAsync();
            });
        Assert.Equal(new CatalogApplyResult(1, 0, 0, 0, 1), await service.ApplyAsync(selection, default));
        Assert.True(dispatched);
        Assert.False(await db.ModelCosts.AnyAsync());
        _events.VerifyNoOtherCalls();
    }

    [SkippableFact]
    public async Task OutboxFailureRollsBackModelsPricesAndProvenance()
    {
        await using var database = await ReleaseMigrationCommandTests.TemporaryDatabase.CreateAsync();
        var factory = new Factory(database.ConnectionString);
        var outbox = new Mock<IModelCatalogOutbox>();
        outbox.Setup(x => x.EnlistAsync(It.IsAny<DbTransaction>(), It.IsAny<ModelCostChanged>()))
            .ThrowsAsync(new InvalidOperationException("outbox offline"));
        var service = await ServiceAsync(factory, outbox.Object);
        var selection = SelectDefaults(await service.PreviewAsync(new(_providers, "all"), default));
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyAsync(selection, default));
        Assert.Equal("outbox offline", failure.Message);
        await using var db = factory.CreateDbContext();
        Assert.False(await db.Models.AnyAsync());
        Assert.False(await db.ModelCosts.AnyAsync());
        Assert.False(await db.ModelCostCatalogSources.AnyAsync());
        _events.VerifyNoOtherCalls();
    }

    [SkippableFact]
    public async Task GeneratedWebsiteSnapshot_ImportsThroughAdminHttpAndRepeatsWithoutChanges()
    {
        var root = Environment.GetEnvironmentVariable("CONDUIT_TEST_CATALOG_ROOT");
        await using var database = await ReleaseMigrationCommandTests.TemporaryDatabase.CreateAsync();
        var factory = new Factory(database.ConnectionString);
        // CI exercises an isolated fixture. Supplying a checkout tests the complete
        // published snapshot through the same transport without any live dependency.
        using var http = new ModelCatalogClientTests.CatalogServer { LocalRoot = root }.CreateClient();
        using var host = AdminEndpointTestHost.Create(services =>
        {
            services.ConfigureHttpJsonOptions(options => AdminJsonOptions.Configure(options.SerializerOptions));
            services.AddSingleton<IModelCatalogClient>(new ModelCatalogClient(http));
            services.AddSingleton<IDbContextFactory<ConduitDbContext>>(factory);
            services.AddSingleton(_events.Object);
            services.AddScoped<IModelCatalogService, ModelCatalogService>();
        }, endpoints => endpoints.MapModelCatalogEndpoints());
        await using var db = factory.CreateDbContext();
        await db.Database.MigrateAsync();
        const string path = "/v1/admin/model-catalogs";
        var manifest = (await host.Client.GetFromJsonAsync<CatalogManifest>($"{path}/manifest"))!;
        var request = new CatalogPreviewRequest(manifest.Providers.Select(x => x.Id).ToArray(), "all");
        async Task<CatalogPreview> PreviewAsync()
        {
            using var response = await host.Client.PostAsJsonAsync($"{path}/preview", request);
            return (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<CatalogPreview>())!;
        }
        var preview = await PreviewAsync();
        Assert.Equal(manifest.Providers.Sum(x => x.ModelCount), preview.Items.Length);
        Assert.All(preview.Items, i => Assert.Equal("create", i.ModelAction));
        using var applied = await host.Client.PostAsJsonAsync($"{path}/apply", SelectDefaults(preview));
        var result = (await applied.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<CatalogApplyResult>())!;
        Assert.Equal(preview.Items.Length, result.ModelsCreated);
        Assert.Equal(preview.Items.Count(x => x.PriceAction == "create"), result.PricesCreated);
        Assert.Equal(result.PricesCreated, await db.ModelCostCatalogSources.CountAsync());
        var repeat = await PreviewAsync();
        Assert.All(repeat.Items, i => Assert.Equal("unchanged", i.ModelAction));
        Assert.All(repeat.Items.Where(x => x.Proposed is not null), i => Assert.Equal("unchanged", i.PriceAction));
    }

    [SkippableFact]
    public async Task ModelsAndPricingCanBeImportedSeparately()
    {
        await using var database = await ReleaseMigrationCommandTests.TemporaryDatabase.CreateAsync();
        var factory = new Factory(database.ConnectionString);
        using var http = new ModelCatalogClientTests.CatalogServer().CreateClient();
        var service = new ModelCatalogService(new ModelCatalogClient(http), factory, _events.Object,
            NullLogger<ModelCatalogService>.Instance);
        await using var db = factory.CreateDbContext();
        await db.Database.MigrateAsync();
        var pricing = new CatalogPreviewRequest(["groq"], "pricing");
        Assert.Equal("skip", Assert.Single((await service.PreviewAsync(pricing, default)).Items).PriceAction);
        var models = await service.PreviewAsync(new(["groq"], "models"), default);
        Assert.Equal("skip", Assert.Single(models.Items).PriceAction);
        var create = SelectDefaults(models) with { Mode = "models" };
        await service.ApplyAsync(create, default);
        _events.Verify(e => e.PublishAsync(It.IsAny<DiscoveryCacheInvalidationRequested>(),
            It.IsAny<CancellationToken>()), Times.Once);
        Assert.False(await db.ModelCosts.AnyAsync());
        var rates = await service.PreviewAsync(pricing, default);
        Assert.Equal("create", Assert.Single(rates.Items).PriceAction);
        await service.ApplyAsync(SelectDefaults(rates) with { Mode = "pricing" }, default);
        Assert.Equal(0.1234567891m, (await db.ModelCosts.SingleAsync()).InputCostPerMillionTokens);
        Assert.Equal("unchanged", Assert.Single((await service.PreviewAsync(pricing, default)).Items).PriceAction);
    }
}
