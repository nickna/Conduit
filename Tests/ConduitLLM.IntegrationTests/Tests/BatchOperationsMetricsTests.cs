#if !CONDUIT_NATIVE_AOT
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Gateway.Services.Batches;
using ConduitLLM.IntegrationTests.Infrastructure;
using ConduitLLM.SchemaStartupFixtures;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace ConduitLLM.IntegrationTests.Tests;

[Collection("Postgres advisory locks")]
public sealed class BatchOperationsMetricsTests(PostgresLockTestContainerFixture postgres)
{
    [Fact]
    public async Task SnapshotExcludesLiveLeasesFuturePollsAndSettledCleanup()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var ct = timeout.Token;
        var db = await SchemaStartupDatabase.CreateAsync(postgres.ConnectionString, false, ct);
        try
        {
            await using var source = NpgsqlDataSource.Create(db.ConnectionString);
            await using var context = new ConduitDbContext(new DbContextOptionsBuilder<ConduitDbContext>().UseNpgsql(source).Options);
            await context.Database.MigrateAsync(ct);
            var empty = await BatchOperationsMonitor.ReadJobsAsync(source, ct);
            Assert.Equal((0d, 0L, 0L), (empty.QueueSeconds, empty.StalledPolls, empty.UnresolvedJobs));
            var now = DateTime.UtcNow;
            var old = now.AddMinutes(-20);
            context.Add(new BatchFile { Id = "in", VirtualKeyId = 1, ObjectKey = "private", FileName = "in.jsonl",
                CreatedAt = now, ExpiresAt = now.AddDays(1) });
            void Add(string id, BatchJobState state, int group, BatchSettlementState settlement = BatchSettlementState.Pending,
                DateTime? due = null, bool leased = false, DateTime? completed = null)
            {
                context.Add(new BatchJob { Id = id, BillingRequestId = id, InputFileId = "in", ModelAlias = "alias",
                    ProviderModel = "model", Endpoint = "/v1/chat/completions", CompletionWindow = "24h", PricingJson = "{}",
                    VirtualKeyId = 1, VirtualKeyGroupId = group, ProviderType = ProviderType.OpenAI,
                    State = state, Settlement = settlement, CreatedAt = old, UpdatedAt = old, NextActionAt = due,
                    LeaseToken = leased ? Guid.NewGuid() : null, LeaseOwner = leased ? "worker" : null,
                    LeaseExpiresAt = leased ? now.AddMinutes(2) : null, CompletedAt = completed });
            }
            Add("ready", BatchJobState.Ready, 1);
            Add("overdue", BatchJobState.Polling, 1, BatchSettlementState.Reserved, old);
            Add("leased", BatchJobState.Polling, 1, due: old, leased: true);
            Add("scheduled", BatchJobState.Polling, 1, due: now.AddMinutes(5));
            Add("unknown", BatchJobState.NeedsReconciliation, 2);
            Add("terminal", BatchJobState.Expired, 2, completed: old);
            Add("manual", BatchJobState.Completed, 2, BatchSettlementState.NeedsReconciliation, completed: now);
            Add("recent", BatchJobState.Completed, 2, completed: now);
            Add("cleanup", BatchJobState.Completed, 3, BatchSettlementState.Settled, old, completed: old);
            await context.SaveChangesAsync(ct);
            var snapshot = await BatchOperationsMonitor.ReadJobsAsync(source, ct);
            Assert.InRange(snapshot.QueueSeconds, 1190, 1250);
            Assert.Equal((1L, 3L), (snapshot.StalledPolls, snapshot.UnresolvedJobs));
            Assert.Equal(2, snapshot.Groups.Count);
            Assert.True(snapshot.Groups[1]);
            Assert.False(snapshot.Groups[2]);
        }
        finally { await SchemaStartupDatabase.DropAsync(postgres.ConnectionString, db.Name); }
    }
}
#endif
