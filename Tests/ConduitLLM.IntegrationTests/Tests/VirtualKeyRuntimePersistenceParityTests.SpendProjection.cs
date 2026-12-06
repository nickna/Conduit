using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;

using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;

using Npgsql;

using Xunit;

namespace ConduitLLM.IntegrationTests.Tests;

public sealed partial class VirtualKeyRuntimePersistenceParityTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task GetSpendSnapshotAsync_ChangedBalanceMembershipAndMissingRows_RemainFreshAsync(bool typedNpgsql, bool pooled)
    {
        var schema = $"vk_spend_projection_{Guid.NewGuid():N}";
        try
        {
            var ids = await CreateAndSeedSchemaAsync(schema);
            await using var source = NpgsqlDataSource.Create(WithSearchPath(schema));
            IVirtualKeyRuntimeStore store = pooled
                ? CreatePooledSpendStore(source)
                : CreateRuntimeMatrixStore(source, typedNpgsql);
            var projection = Assert.IsAssignableFrom<IVirtualKeySpendSnapshotStore>(store);

            async Task AssertProjectionAsync(int keyId, VirtualKeySpendSnapshot? expected)
            {
                var full = await store.GetByIdAsync(keyId);
                VirtualKeySpendSnapshot? fullProjection = full is null
                    ? null
                    : new(full.VirtualKeyGroupId, full.Group.Balance);
                Assert.Equal(expected, fullProjection);

                using var observed = new SpendProjectionCommands();
                Assert.Equal(expected, await projection.GetSpendSnapshotAsync(keyId));
                var sql = Assert.Single(observed.Statements);
                var select = sql[..sql.IndexOf("FROM", StringComparison.Ordinal)].Split(
                    (char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                var columns = string.Join(' ', select);
                if (typedNpgsql)
                    Assert.Equal("SELECT key.\"VirtualKeyGroupId\", key_group.\"Balance\"", columns);
                else
                    Assert.Matches("""^SELECT \w+\."VirtualKeyGroupId", \w+\."Balance"$""", columns);
                Assert.Contains("INNER JOIN \"VirtualKeyGroups\"", sql);
                Assert.DoesNotContain("KeyHash", sql);
                Assert.DoesNotContain("Metadata", sql);
                Assert.DoesNotContain("RowVersion", sql);
            }

            await AssertProjectionAsync(ids.KeyId, new(ids.GroupId, 100m));
            await AssertProjectionAsync(int.MinValue, null);
            await using (var connection = await source.OpenConnectionAsync())
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    UPDATE "VirtualKeyGroups" SET "Balance" = 1.23456789 WHERE "Id" = @group;
                    UPDATE "VirtualKeys" SET "IsEnabled" = false, "ExpiresAt" = now() - interval '1 day'
                        WHERE "Id" = @key;
                    """;
                command.Parameters.AddWithValue("group", ids.GroupId);
                command.Parameters.AddWithValue("key", ids.KeyId);
                await command.ExecuteNonQueryAsync();
            }
            // Settlement must still find disabled/expired keys; authentication is separate.
            await AssertProjectionAsync(ids.KeyId, new(ids.GroupId, 1.23456789m));

            int movedGroup;
            await using (var connection = await source.OpenConnectionAsync())
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    INSERT INTO "VirtualKeyGroups" ("GroupName", "Balance", "LifetimeCreditsAdded",
                        "LifetimeSpent", "CreatedAt", "UpdatedAt")
                    VALUES ('moved group', 27.12345678, 30, 2.87654322, now(), now()) RETURNING "Id";
                    """;
                movedGroup = Convert.ToInt32(await command.ExecuteScalarAsync());
                command.CommandText = "UPDATE \"VirtualKeys\" SET \"VirtualKeyGroupId\" = @group WHERE \"Id\" = @key";
                command.Parameters.AddWithValue("group", movedGroup);
                command.Parameters.AddWithValue("key", ids.KeyId);
                await command.ExecuteNonQueryAsync();
            }
            await AssertProjectionAsync(ids.KeyId, new(movedGroup, 27.12345678m));

            await using (var connection = await source.OpenConnectionAsync())
            await using (var command = connection.CreateCommand())
            {
                // Owned test schema only: an orphan proves the same INNER JOIN
                // missing-group semantics as the complete runtime-key read.
                command.CommandText = """
                    ALTER TABLE "VirtualKeys" DROP CONSTRAINT "VirtualKeys_VirtualKeyGroupId_fkey";
                    UPDATE "VirtualKeys" SET "VirtualKeyGroupId" = @missing WHERE "Id" = @key;
                    """;
                command.Parameters.AddWithValue("missing", int.MaxValue);
                command.Parameters.AddWithValue("key", ids.KeyId);
                await command.ExecuteNonQueryAsync();
            }
            await AssertProjectionAsync(ids.KeyId, null);
            await using (var command = source.CreateCommand("DELETE FROM \"VirtualKeys\" WHERE \"Id\" = @id"))
            {
                command.Parameters.AddWithValue("id", ids.KeyId);
                await command.ExecuteNonQueryAsync();
            }
            await AssertProjectionAsync(ids.KeyId, null);
        }
        finally { await DropSchemaAsync(schema); }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task GetSpendSnapshotAsync_CancellationDuringPoolAndSqlWaits_ReusesConnectionAsync(bool typedNpgsql, bool pooled)
    {
        var schema = $"vk_spend_cancel_{Guid.NewGuid():N}";
        try
        {
            var ids = await CreateAndSeedSchemaAsync(schema);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var applicationName = schema;
            var connectionString = new NpgsqlConnectionStringBuilder(WithSearchPath(schema))
                { ApplicationName = applicationName, MaxPoolSize = 1 }.ConnectionString;
            await using var source = NpgsqlDataSource.Create(connectionString);
            IVirtualKeyRuntimeStore store = pooled
                ? CreatePooledSpendStore(source)
                : CreateRuntimeMatrixStore(source, typedNpgsql);
            var projection = Assert.IsAssignableFrom<IVirtualKeySpendSnapshotStore>(store);

            using (var cancelled = new CancellationTokenSource())
            {
                cancelled.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => projection.GetSpendSnapshotAsync(ids.KeyId, cancelled.Token));
            }
            await using (var held = await source.OpenConnectionAsync(deadline.Token))
            {
                Assert.Equal(System.Data.ConnectionState.Open, held.State);
                using var cancelled = new CancellationTokenSource();
                var pending = projection.GetSpendSnapshotAsync(ids.KeyId, cancelled.Token);
                try
                {
                    Assert.False(pending.IsCompleted);
                    cancelled.Cancel();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
                }
                finally { await DrainRuntimeCancellationAsync(pending, cancelled); }
            }
            Assert.Equal(new VirtualKeySpendSnapshot(ids.GroupId, 100m), await projection.GetSpendSnapshotAsync(ids.KeyId, deadline.Token));

            await using var blocker = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString)
                { Pooling = false, ApplicationName = applicationName + "_blocker" }.ConnectionString);
            await blocker.OpenAsync(deadline.Token);
            await using var transaction = await blocker.BeginTransactionAsync(deadline.Token);
            try
            {
                await using (var command = blocker.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = $"LOCK TABLE \"{schema}\".\"VirtualKeys\" IN ACCESS EXCLUSIVE MODE";
                    await command.ExecuteNonQueryAsync(deadline.Token);
                }
                using var cancelled = new CancellationTokenSource();
                var pending = projection.GetSpendSnapshotAsync(ids.KeyId, cancelled.Token);
                try
                {
                    await WaitForRuntimeLockWaitAsync(connectionString, applicationName, blocker.ProcessID, pending, deadline.Token);
                    cancelled.Cancel();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
                }
                finally { await DrainRuntimeCancellationAsync(pending, cancelled); }
            }
            finally { await transaction.RollbackAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)); }
            Assert.Equal(new VirtualKeySpendSnapshot(ids.GroupId, 100m), await projection.GetSpendSnapshotAsync(ids.KeyId, deadline.Token));
        }
        finally { await DropSchemaAsync(schema); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetSpendSnapshotAsync_EfAndFullReadSeeOnlyCommittedBalances(bool pooled)
    {
        var schema = $"vk_spend_visibility_{Guid.NewGuid():N}";
        try
        {
            var ids = await CreateAndSeedSchemaAsync(schema);
            await using var source = NpgsqlDataSource.Create(WithSearchPath(schema));
            var leases = new SpendReadLeases();
            var store = pooled
                ? CreatePooledSpendStore(source, leases)
                : new EfVirtualKeyRuntimeStore(new TestDbContextFactory(source));
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var token = deadline.Token;

            async Task AssertBalanceAsync(decimal expected)
            {
                var full = await store.GetByIdAsync(ids.KeyId, token);
                Assert.NotNull(full);
                Assert.Equal(expected, full.Group.Balance);
                Assert.Equal(new VirtualKeySpendSnapshot(full.VirtualKeyGroupId, expected),
                    await store.GetSpendSnapshotAsync(ids.KeyId, token));
            }

            await AssertBalanceAsync(100m);
            await using var writer = await source.OpenConnectionAsync(token);
            foreach (var commit in new[] { false, true })
            {
                await using var transaction = await writer.BeginTransactionAsync(token);
                await using var command = writer.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    UPDATE "VirtualKeys" SET "ExpiresAt" = NULL, "Metadata" = NULL,
                        "AllowedModels" = NULL, "ModelRateLimits" = NULL, "RowVersion" = NULL WHERE "Id" = @key;
                    UPDATE "VirtualKeyGroups" SET "Balance" = -2.12345678, "RowVersion" = NULL WHERE "Id" = @group;
                    """;
                command.Parameters.AddWithValue("key", ids.KeyId);
                command.Parameters.AddWithValue("group", ids.GroupId);
                await command.ExecuteNonQueryAsync(token);
                await AssertBalanceAsync(100m);
                if (commit)
                    await transaction.CommitAsync(token);
                else
                    await transaction.RollbackAsync(token);
                await AssertBalanceAsync(commit ? -2.12345678m : 100m);
            }

            if (pooled)
            {
                // Five snapshot commands reused one physical context with separate leases.
                // The five interleaved full reads must never reach the pool interceptor.
                Assert.Equal(5, leases.Ids.Count);
                Assert.Single(leases.Ids.Select(id => id.InstanceId).Distinct());
                Assert.Equal(5, leases.Ids.Select(id => id.Lease).Distinct().Count());
            }
        }
        finally { await DropSchemaAsync(schema); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetSpendSnapshotAsync_EfUsesTheConfiguredRetryStrategy(bool pooled)
    {
        var schema = $"vk_spend_retry_{Guid.NewGuid():N}";
        try
        {
            var ids = await CreateAndSeedSchemaAsync(schema);
            await using var source = NpgsqlDataSource.Create(WithSearchPath(schema));
            var failure = new FailFirstSpendRead();
            var store = pooled
                ? CreatePooledSpendStore(source, failure)
                : new EfVirtualKeyRuntimeStore(new RetryingSpendReadFactory(source, failure));
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            Assert.Equal(new VirtualKeySpendSnapshot(ids.GroupId, 100m),
                await store.GetSpendSnapshotAsync(ids.KeyId, deadline.Token));
            Assert.Equal(2, failure.Attempts);
        }
        finally { await DropSchemaAsync(schema); }
    }

    private static EfVirtualKeyRuntimeStore CreatePooledSpendStore(NpgsqlDataSource source, params IInterceptor[] interceptors)
    {
        var options = new DbContextOptionsBuilder<ConduitDbContext>()
            .UseNpgsql(source, pg => pg.EnableRetryOnFailure(1, TimeSpan.Zero, null))
            .AddInterceptors(interceptors)
            .Options;
        var pool = new PooledDbContextFactory<ConduitDbContext>(options, poolSize: 1);
        return new EfVirtualKeyRuntimeStore(new TestDbContextFactory(source), _ => pool);
    }

    private sealed class SpendReadLeases : DbCommandInterceptor
    {
        public List<DbContextId> Ids { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Ids.Add(eventData.Context!.ContextId);
            return ValueTask.FromResult(result);
        }
    }

    private sealed class RetryingSpendReadFactory(NpgsqlDataSource source, FailFirstSpendRead failure)
        : IDbContextFactory<ConduitDbContext>
    {
        public ConduitDbContext CreateDbContext() => new(new DbContextOptionsBuilder<ConduitDbContext>()
            .UseNpgsql(source, options => options.EnableRetryOnFailure(1, TimeSpan.Zero, null))
            .AddInterceptors(failure)
            .Options);
    }

    private sealed class FailFirstSpendRead : DbCommandInterceptor
    {
        public int Attempts { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (++Attempts == 1)
            {
                // Raise a real PostgreSQL serialization failure on the first attempt only.
                await using var failure = command.Connection!.CreateCommand();
                failure.CommandText = "DO $$ BEGIN RAISE EXCEPTION 'retry spend read' USING ERRCODE = '40001'; END $$;";
                await failure.ExecuteNonQueryAsync(cancellationToken);
            }
            return result;
        }
    }

    private sealed class SpendProjectionCommands : IDisposable
    {
        private readonly ActivityListener _listener;
        private readonly Activity _parent;
        public ConcurrentQueue<string> Statements { get; } = new();

        public SpendProjectionCommands()
        {
            var traceId = ActivityTraceId.CreateRandom();
            _listener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == "Npgsql",
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
                SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllDataAndRecorded,
                ActivityStopped = activity =>
                {
                    if (activity.TraceId == traceId && activity.GetTagItem("db.query.text") is string sql)
                        Statements.Enqueue(sql);
                }
            };
            ActivitySource.AddActivityListener(_listener);
            _parent = new Activity("fresh spend projection contract").SetIdFormat(ActivityIdFormat.W3C)
                .SetParentId(traceId, ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded).Start();
        }

        public void Dispose() { _parent.Dispose(); _listener.Dispose(); }
    }
}
