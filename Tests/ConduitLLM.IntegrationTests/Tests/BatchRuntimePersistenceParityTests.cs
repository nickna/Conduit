#if !CONDUIT_NATIVE_AOT
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Data;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.IntegrationTests.Infrastructure;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Persistence.Npgsql;
using ConduitLLM.SchemaStartupFixtures;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;

namespace ConduitLLM.IntegrationTests.Tests;

[Collection("Postgres advisory locks")]
public sealed class BatchRuntimePersistenceParityTests(PostgresLockTestContainerFixture postgres)
{
    private const string BeforeBatches = "20261016024856_AddFunctionExecutionClaims";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpgradedDatabasePreservesSynchronousAccountingAndSupportsBatchContract(bool typed)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var token = deadline.Token;
        var db = await SchemaStartupDatabase.CreateAsync(postgres.ConnectionString, previousSchema: false, cancellationToken: token);
        try
        {
            await using var source = NpgsqlDataSource.Create(db.ConnectionString);
            var factory = new Factory(new DbContextOptionsBuilder<ConduitDbContext>().UseNpgsql(source).Options);
            await using var context = factory.CreateDbContext();
            var migrator = context.GetService<IMigrator>();
            await migrator.MigrateAsync(BeforeBatches, token);
            // Seed with the historical schema, before the virtual key entitlement column exists.
            await using var seed = source.CreateCommand("""
                WITH account AS (
                    INSERT INTO "VirtualKeyGroups" (
                        "GroupName", "Balance", "LifetimeCreditsAdded", "LifetimeSpent", "CreatedAt", "UpdatedAt")
                    VALUES ('pre-batch', 0, 0, 0, now(), now()) RETURNING "Id"
                )
                INSERT INTO "VirtualKeys" (
                    "KeyName", "KeyHash", "VirtualKeyGroupId", "IsEnabled",
                    "RateLimitRpm", "RateLimitRpd", "CreatedAt", "UpdatedAt")
                SELECT 'synchronous', @keyHash, "Id", true, 0, 0, now(), now() FROM account RETURNING "Id"
                """);
            seed.Parameters.AddWithValue("keyHash", Guid.NewGuid().ToString("N"));
            var keyId = (int)(await seed.ExecuteScalarAsync(token))!;
            IRequestLogRuntimeStore logs = typed ? new NpgsqlRequestLogRuntimeStore(source) : new EfRequestLogRuntimeStore(factory);
            var request = new RequestLogRuntimeRecord
            {
                VirtualKeyId = keyId, ModelName = "sync-chat", RequestType = "chat",
                Timestamp = DateTime.UtcNow, StatusCode = 200, Cost = 0.01234567m
            };
            // The older schema has no BillingVirtualKeyGroupId. Use the unchanged
            // synchronous SQL shape to create a historical row before upgrading.
            var original = await new NpgsqlRequestLogRuntimeStore(source).WriteAsync(request, token);

            await migrator.MigrateAsync(ConduitSchemaVersion.Current, token);
            Assert.Null(await context.VirtualKeys.Where(row => row.Id == keyId)
                .Select(row => row.AllowedFunctionConfigurationIds).SingleAsync(token));
            IBatchRuntimeStore store = typed ? new NpgsqlBatchRuntimeStore(source, BatchStoreContract.Limits)
                : new EfBatchRuntimeStore(factory, BatchStoreContract.Limits);
            await new BatchStoreContract(store, source, token).RunAsync();

            var current = await logs.WriteAsync(request, token);
            var persisted = await context.RequestLogs.AsNoTracking().Where(row => row.VirtualKeyId == keyId)
                .OrderBy(row => row.Id).ToListAsync(token);
            Assert.Equal(new[] { original, current }, persisted.Select(row => row.Id));
            Assert.All(persisted, row =>
            {
                Assert.Null(row.BillingVirtualKeyGroupId);
                Assert.Equal(request.ModelName, row.ModelName);
                Assert.Equal(request.Cost, row.Cost);
                Assert.Equal(request.StatusCode, row.StatusCode);
            });
        }
        finally
        {
            await SchemaStartupDatabase.DropAsync(postgres.ConnectionString, db.Name);
        }
    }

    private sealed class Factory(DbContextOptions<ConduitDbContext> options) : IDbContextFactory<ConduitDbContext>
    {
        public ConduitDbContext CreateDbContext() => new(options);
    }
}
#endif
