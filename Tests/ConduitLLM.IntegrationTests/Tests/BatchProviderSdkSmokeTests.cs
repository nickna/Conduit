#if !CONDUIT_NATIVE_AOT
using System.Security.Cryptography;

using ConduitLLM.BatchTestFixtures;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Enums;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Gateway.Services.Batches;
using ConduitLLM.IntegrationTests.Infrastructure;
using ConduitLLM.Providers.Batches;
using ConduitLLM.Providers.Http;
using ConduitLLM.SchemaStartupFixtures;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;

namespace ConduitLLM.IntegrationTests.Tests;

// Both SDK fixtures change process environment. Run them serially with independent host lifetimes.
[CollectionDefinition("BatchProviderSdkSmoke", DisableParallelization = true)]
public sealed class BatchProviderSdkSmokeCollection;

[Collection("BatchProviderSdkSmoke")]
public sealed class BatchProviderSdkSmokeTests(PostgresLockTestContainerFixture infrastructure)
    : IClassFixture<PostgresLockTestContainerFixture>
{
    [Theory]
    [Trait("Component", "BatchProviderSdkSmoke")]
    [InlineData(ProviderType.OpenAI, "gpt-4o-mini", "/v1/", "24h", 50)]
    [InlineData(ProviderType.Groq, "openai/gpt-oss-20b", "/openai/v1/", "48h", 50)]
    [InlineData(ProviderType.DeepInfra, "meta-llama/Meta-Llama-3.1-8B-Instruct", "/v1/openai/", "24h", 80)]
    public async Task OfficialSdkDrainsAndReconcilesProviderJobs(
        ProviderType type, string model, string root, string window, int expectedRatePercent)
    {
        var db = await SchemaStartupDatabase.CreateAsync(infrastructure.ConnectionString, false);
        try
        {
            await using var context = new ConduitDbContext(new DbContextOptionsBuilder<ConduitDbContext>()
                .UseNpgsql(db.ConnectionString).Options);
            await context.Database.MigrateAsync();
            var owner = new VirtualKey
            {
                KeyName = "batch-sdk-owner", KeyHash = Guid.NewGuid().ToString("N"),
                VirtualKeyGroup = new() { Id = RandomNumberGenerator.GetInt32(10_000_000, 900_000_000),
                    GroupName = "batch-sdk", Balance = 100 }
            };
            var other = new VirtualKey { KeyName = "empty-group-key", KeyHash = Guid.NewGuid().ToString("N"),
                VirtualKeyGroup = new() { Id = owner.VirtualKeyGroup.Id + 1, GroupName = "empty", Balance = 0 } };
            context.AddRange(owner, other);
            await context.SaveChangesAsync();
            var connection = new NpgsqlConnectionStringBuilder(db.ConnectionString);
            var uri = new UriBuilder("postgresql", connection.Host!, connection.Port, connection.Database)
                { UserName = connection.Username!, Password = connection.Password! };
            using var environment = new EnvironmentScope(new Dictionary<string, string?>
            {
                ["ASPNETCORE_ENVIRONMENT"] = "Test", ["CONDUIT_MIGRATION_MODE"] = "Skip",
                ["ConduitLLM__Messaging__Backend"] = "Wolverine", ["ConduitLLM__Messaging__Wolverine__Transport"] = "InMemory",
                ["BillingAdmission__Mode"] = "Off", ["Logging__EventLog__LogLevel__Default"] = "None",
                ["Logging__LogLevel__Default"] = "Warning", ["Logging__LogLevel__Microsoft"] = "Warning",
                ["DATABASE_URL"] = uri.Uri.AbsoluteUri, ["REDIS_URL"] = null,
                ["CONDUIT_REDIS_CONNECTION_STRING"] = infrastructure.RedisConnectionString
            });
            const string alias = "release-alias";
            var upstream = new BatchSdkProviderTransport(type, root, model, alias, window);
            var counters = new GatewayInvocationCounters();
            await using var factory = new SmokeGatewayFactory(counters, transcriptionBaseUrl: null, services =>
            {
                new BatchFileTestStorage().RegisterObjects(services);
                var provider = new Provider { Id = 71, ProviderType = type, ProviderName = "sdk-fixture",
                    IsEnabled = true, ProviderKeyCredentials = [new() { Id = 72, ProviderId = 71,
                        BaseUrl = "https://batch-fixture.invalid" + root, ApiKey = "fixture-key", IsEnabled = true }] };
                var mapping = new ModelProviderMapping
                {
                    Id = 73, Provider = provider, ProviderId = provider.Id, ModelAlias = alias, ProviderModelId = model,
                    ModelProviderTypeAssociationId = 74, ModelProviderTypeAssociation = new()
                    {
                        Id = 74, Provider = type, Model = new() { SupportsChat = true }, ModelCostId = 75,
                        ModelCost = new() { Id = 75, InputCostPerMillionTokens = 1, OutputCostPerMillionTokens = 2,
                            SupportsBatchProcessing = true }
                    }
                };
                var providers = new Mock<IProviderRepository>();
                providers.Setup(p => p.GetByIdAsync(provider.Id, It.IsAny<CancellationToken>())).ReturnsAsync(provider);
                services.RemoveAll<IProviderRepository>();
                services.AddSingleton(providers.Object);
                var mappings = new Mock<IModelProviderMappingService>();
                mappings.Setup(m => m.GetMappingsByModelAliasAsync(alias)).ReturnsAsync([mapping]);
                services.AddScoped(_ => new BatchRoutePolicy(mappings.Object, NullLogger<BatchRoutePolicy>.Instance));
                services.Configure<BatchRoutingOptions>(o => o.Providers[provider.Id] = new()
                    { Enabled = !upstream.Draining, Models = [model] });
                services.AddHttpClient(ProviderHttpClientNames.Batch).ConfigurePrimaryHttpMessageHandler(() => upstream);
                services.AddHostedService<BatchWorker>();
            }, owner, other);
            factory.UseKestrel(0);
            using var client = factory.CreateClient();
            await OpenAiSdkSmokeTests.RunSdkAsync("Python batch " + type,
                Environment.GetEnvironmentVariable("CONDUIT_SMOKE_PYTHON") ?? "python", "batch-provider-smoke.py",
                Path.Combine(OpenAiSdkSmokeTests.FindRepositoryRoot(), "tools", "openapi", "sdk-smoke"),
                new Uri(client.BaseAddress!, "/v1").AbsoluteUri, new Dictionary<string, string>
                { ["CONDUIT_SMOKE_CHAT_MODEL"] = alias, ["CONDUIT_SMOKE_BATCH_WINDOW"] = window }, TimeSpan.FromMinutes(3));

            // Public terminal status can precede accounting and deletion of upstream files.
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            while (await context.BatchJobs.CountAsync(j => j.Settlement == BatchSettlementState.Settled &&
                j.NextActionAt == null, deadline.Token) != 2) await Task.Delay(100, deadline.Token);
            upstream.AssertDrained();
            Assert.Equal(0, counters["chat.create"] + counters["chat.stream"]);
            var jobs = await context.BatchJobs.AsNoTracking().ToListAsync();
            Assert.Equal(2, jobs.Count);
            Assert.All(jobs, job => Assert.Equal((type, model, alias), (job.ProviderType, job.ProviderModel, job.ModelAlias)));
            foreach (var job in jobs)
            {
                var entries = await (from item in context.BatchItems join log in context.RequestLogs
                    on item.RequestLogId equals log.Id where item.JobId == job.Id
                    select new { item.CustomId, item.Cost, log.InputTokens, log.OutputTokens, LoggedCost = log.Cost }).ToListAsync();
                Assert.Equal(3, entries.Count);
                var expected = new Dictionary<string, int> { ["alpha"] = 5, ["omega"] = 9, ["bad"] = 0 };
                foreach (var entry in entries)
                {
                    var input = expected[entry.CustomId];
                    int output = input == 0 ? 0 : 2;
                    var cost = (input + output * 2m) * (expectedRatePercent / 100m) / 1_000_000m;
                    Assert.Equal((input, output, cost), (entry.InputTokens, entry.OutputTokens, entry.LoggedCost));
                    Assert.Equal(cost, entry.Cost);
                }
                var total = entries.Sum(e => e.LoggedCost);
                Assert.Equal(total, job.SettledAmount);
                var debit = await context.VirtualKeyGroupTransactions.SingleAsync(t => t.ReferenceId == job.BillingRequestId);
                Assert.Equal(total, debit.Amount);
                Assert.Equal(TransactionType.Debit, debit.TransactionType);
                Assert.Equal(owner.VirtualKeyGroupId, debit.VirtualKeyGroupId);
            }
        }
        finally { await SchemaStartupDatabase.DropAsync(infrastructure.ConnectionString, db.Name); }
    }
}
#endif
