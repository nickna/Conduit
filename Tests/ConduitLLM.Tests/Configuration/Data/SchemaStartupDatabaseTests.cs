using ConduitLLM.Configuration.Data;
using ConduitLLM.Migrator;
using ConduitLLM.SchemaStartupFixtures;

using Npgsql;

namespace ConduitLLM.Tests.Configuration.Data;

[Collection("MigrationEnvironment")]
public sealed class SchemaStartupDatabaseTests
{
    private const string BeforeBatchBilling = "20261205040558_DurableBatchExecution";

    [SkippableFact]
    public async Task MissingSchema_IsIsolatedUninitializedAndCleanupIsIdempotent()
    {
        var management = ManagementConnection();
        var fixture = await SchemaStartupDatabase.CreateAsync(management, previousSchema: false);
        try
        {
            Assert.Null(fixture.AppliedVersion);
            await using var dataSource = NpgsqlDataSource.Create(fixture.ConnectionString);
            Assert.False((await new SchemaVersionProbe(dataSource).GetStatusAsync()).IsCurrent);
            Assert.False(await TableExistsAsync(fixture.ConnectionString, "__EFMigrationsHistory"));
            Assert.True(await DatabaseExistsAsync(management, fixture.Name));
        }
        finally { await DropAsync(management, fixture.Name); }
        Assert.False(await DatabaseExistsAsync(management, fixture.Name));
        await DropAsync(management, fixture.Name);
    }

    [SkippableTheory]
    [InlineData(null)]
    [InlineData(BeforeBatchBilling)]
    public async Task PreviousSchema_IsRealPriorDdlAndReleaseMigratorUpgradesIt(string? targetMigration)
    {
        var management = ManagementConnection();
        var fixture = await SchemaStartupDatabase.CreateAsync(management, previousSchema: true, targetMigration: targetMigration);
        var variables = new[] { "DATABASE_URL", "ConduitLLM__Messaging__Backend", "ConduitLLM__Messaging__Wolverine__Transport" };
        var originals = variables.Select(Environment.GetEnvironmentVariable).ToArray();
        try
        {
            Assert.NotNull(fixture.AppliedVersion);
            Assert.NotEqual(ConduitSchemaVersion.Current, fixture.AppliedVersion);
            var previousHistory = await ReadAppliedMigrationsAsync(fixture.ConnectionString);
            Assert.NotEmpty(previousHistory);
            Assert.Equal(fixture.AppliedVersion, previousHistory[^1]);
            Assert.DoesNotContain(ConduitSchemaVersion.Current, previousHistory);
            // Validate real prior DDL, including the historical schema used to test the billing backfill.
            Assert.True(await TableExistsAsync(fixture.ConnectionString, "WebhookReplayAudits"));
            Assert.True(await TableExistsAsync(fixture.ConnectionString, "VirtualKeyGroupTransactions"));
            Assert.True(await TableExistsAsync(fixture.ConnectionString, "FunctionExecutionClaims"));
            foreach (var table in new[] { "BatchFiles", "BatchJobs", "BatchItems" })
                Assert.True(await TableExistsAsync(fixture.ConnectionString, table));
            Assert.True(await TableExistsAsync(fixture.ConnectionString, "BatchProviderThrottles"));
            if (targetMigration == BeforeBatchBilling)
            {
                Assert.False(await TableExistsAsync(fixture.ConnectionString, "BatchBillingOwners"));
                await SeedLegacyBatchAsync(fixture.ConnectionString);
            }
            Environment.SetEnvironmentVariable(variables[0], fixture.ConnectionString);
            Environment.SetEnvironmentVariable(variables[1], "Wolverine");
            Environment.SetEnvironmentVariable(variables[2], "InMemory");
            Assert.Equal(0, await MigrationRunner.RunAsync());
            await using var dataSource = NpgsqlDataSource.Create(fixture.ConnectionString);
            Assert.True((await new SchemaVersionProbe(dataSource).GetStatusAsync()).IsCurrent);
            Assert.True(await TableExistsAsync(fixture.ConnectionString, "WebhookReplayAudits"));
            Assert.True(await TableExistsAsync(fixture.ConnectionString, "VirtualKeyGroupTransactions"));
            Assert.True(await TableExistsAsync(fixture.ConnectionString, "FunctionExecutionClaims"));
            foreach (var table in new[] { "BatchFiles", "BatchJobs", "BatchItems" })
                Assert.True(await TableExistsAsync(fixture.ConnectionString, table));
            Assert.True(await TableExistsAsync(fixture.ConnectionString, "BatchProviderThrottles"));
            Assert.True(await TableExistsAsync(fixture.ConnectionString, "BatchBillingOwners"));
            if (targetMigration == BeforeBatchBilling)
                await AssertLegacyBatchUpgradeAsync(dataSource);
            var upgradedHistory = await ReadAppliedMigrationsAsync(fixture.ConnectionString);
            Assert.Equal(previousHistory, upgradedHistory.Take(previousHistory.Count));
            Assert.Equal(ConduitSchemaVersion.Current, upgradedHistory[^1]);
            if (targetMigration is null)
                Assert.Single(upgradedHistory.Skip(previousHistory.Count));
            Assert.Equal(0, await MigrationRunner.RunAsync());
            Assert.Equal(upgradedHistory, await ReadAppliedMigrationsAsync(fixture.ConnectionString));
        }
        finally
        {
            for (var index = 0; index < variables.Length; index++)
                Environment.SetEnvironmentVariable(variables[index], originals[index]);
            await DropAsync(management, fixture.Name);
        }
    }

    private static async Task AssertLegacyBatchUpgradeAsync(NpgsqlDataSource dataSource)
    {
        await using (var preserved = dataSource.CreateCommand("""
                SELECT count(*) FROM "BatchJobs" WHERE "Id" = 'legacy' AND "ProviderJobId" = 'remote'
                    AND "State" = 8 AND "NextActionAt" IS NULL
                    AND "AccountFingerprint" IS NULL AND "MaximumOutputTokens" IS NULL AND "DefaultOutputTokens" IS NULL
                    AND "IdempotencyKeyHash" IS NULL AND "PayloadHash" IS NULL
                    AND "MetadataJson" IS NULL AND "ProgressJson" IS NULL
                """))
            Assert.Equal(1L, await preserved.ExecuteScalarAsync());
        await using var owners = dataSource.CreateCommand("""
                SELECT "JobId", "VirtualKeyId", "VirtualKeyGroupId" FROM "BatchBillingOwners"
                """);
        await using var reader = await owners.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal("moved", reader.GetString(0));
        Assert.Equal(70002, reader.GetInt32(1));
        Assert.Equal(70003, reader.GetInt32(2));
        Assert.False(await reader.ReadAsync());
    }

    [SkippableFact]
    public async Task MatchingNameWithoutOwnershipMarker_CannotBeRemoved()
    {
        var management = ManagementConnection();
        var name = "conduit_native_startup_" + Guid.NewGuid().ToString("N");
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(management) { Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection))
            await create.ExecuteNonQueryAsync();
        try
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => SchemaStartupDatabase.DropAsync(management, name));
            Assert.Contains("ownership marker", exception.Message);
            Assert.True(await DatabaseExistsAsync(management, name));
        }
        finally
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await using var drop = new NpgsqlCommand($"DROP DATABASE \"{name}\" WITH (FORCE)", connection);
            await drop.ExecuteNonQueryAsync(deadline.Token);
        }
    }

    [Theory]
    [InlineData("conduitdb")]
    [InlineData("conduit_native_startup_00000000000000000000000000000000\";")]
    [InlineData("conduit_native_startup_gggggggggggggggggggggggggggggggg")]
    public async Task UnsafeDatabaseNames_AreRejectedBeforeConnecting(string name)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => SchemaStartupDatabase.DropAsync("Host=127.0.0.1;Port=1", name));
    }

    private static string ManagementConnection()
    {
        var connection = Environment.GetEnvironmentVariable("CONDUIT_LOCK_TEST_POSTGRES");
        Skip.If(string.IsNullOrEmpty(connection), "Real PostgreSQL tests require CONDUIT_LOCK_TEST_POSTGRES with database creation rights.");
        return connection!;
    }

    private static async Task DropAsync(string management, string name)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await SchemaStartupDatabase.DropAsync(management, name, deadline.Token);
    }

    private static async Task SeedLegacyBatchAsync(string connectionString)
    {
        // One historical owner is absent, and the other key has changed groups.
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var seed = new NpgsqlCommand("""
            INSERT INTO "BatchFiles" ("Id", "VirtualKeyId", "Purpose", "ObjectKey", "FileName", "SizeBytes", "CreatedAt", "ExpiresAt")
            VALUES ('input', 70001, 0, 'private/input', 'input.jsonl', 1, now(), now() + interval '1 day'),
                   ('moved-input', 70002, 0, 'private/moved', 'moved.jsonl', 1, now(), now() + interval '1 day');
            INSERT INTO "VirtualKeyGroups" ("Id", "GroupName", "Balance", "LifetimeCreditsAdded", "LifetimeSpent", "CreatedAt", "UpdatedAt")
            VALUES (70003, 'original', 0, 0, 0, now(), now()), (70004, 'current', 0, 0, 0, now(), now());
            INSERT INTO "VirtualKeys" ("Id", "KeyName", "KeyHash", "VirtualKeyGroupId", "IsEnabled", "CreatedAt", "UpdatedAt")
            VALUES (70002, 'moved', 'moved-hash', 70004, true, now(), now());
            INSERT INTO "BatchJobs" ("Id", "VirtualKeyId", "VirtualKeyGroupId", "InputFileId", "ModelAlias",
                "MappingId", "ProviderId", "ProviderType", "ProviderAccountGroup", "ProviderKeyCredentialId",
                "ProviderModel", "Endpoint", "CompletionWindow", "PricingJson", "BillingRequestId", "ProviderJobId",
                "State", "Settlement", "ReservedAmount", "TotalCount", "CompletedCount", "FailedCount", "CreatedAt", "UpdatedAt")
            VALUES ('legacy', 70001, 70003, 'input', 'alias', 1, 1, 1, 0, 1, 'model', '/v1/chat/completions',
                '24h', '{}', 'bill-legacy', 'remote', 2, 1, 1, 1, 0, 0, now(), now()),
                ('moved', 70002, 70003, 'moved-input', 'alias', 1, 1, 1, 0, 1, 'model', '/v1/chat/completions',
                '24h', '{}', 'bill-moved', 'remote-moved', 2, 1, 1, 1, 0, 0, now(), now());
            """, connection);
        await seed.ExecuteNonQueryAsync();
    }

    private static async Task<bool> DatabaseExistsAsync(string management, string name)
    {
        await using var connection = new NpgsqlConnection(management);
        await connection.OpenAsync();
        await using var query = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM pg_database WHERE datname = @name)", connection);
        query.Parameters.AddWithValue("name", name);
        return (bool)(await query.ExecuteScalarAsync())!;
    }

    private static async Task<bool> TableExistsAsync(string connectionString, string name)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var query = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = @name)", connection);
        query.Parameters.AddWithValue("name", name);
        return (bool)(await query.ExecuteScalarAsync())!;
    }

    private static async Task<List<string>> ReadAppliedMigrationsAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var query = new NpgsqlCommand("""
            SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId"
            """, connection);
        await using var reader = await query.ExecuteReaderAsync();
        var result = new List<string>();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result;
    }
}
