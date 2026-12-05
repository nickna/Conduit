#if !CONDUIT_NATIVE_AOT
using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.IntegrationTests.Infrastructure;
using ConduitLLM.SchemaStartupFixtures;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace ConduitLLM.IntegrationTests.Tests;

[Collection("Postgres advisory locks")]
public sealed class AdminBatchReadTests(PostgresLockTestContainerFixture postgres)
{
    [Fact]
    public async Task ActiveCountsRespectValidProviderProgressAndTerminalCountsUseOnlyTheManifest()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var ct = timeout.Token;
        var db = await SchemaStartupDatabase.CreateAsync(postgres.ConnectionString, false, ct);
        try
        {
            await using var source = NpgsqlDataSource.Create(db.ConnectionString);
            await using var context = new ConduitDbContext(new DbContextOptionsBuilder<ConduitDbContext>().UseNpgsql(source).Options);
            await context.Database.MigrateAsync(ct);
            var now = DateTime.UtcNow;
            context.Add(new BatchFile { Id = "input", VirtualKeyId = 41, ObjectKey = "private", FileName = "batch.jsonl",
                CreatedAt = now, ExpiresAt = now.AddDays(1), Purpose = BatchFilePurpose.Input });
            var cases = new (string Id, string Progress, int Succeeded, int Failed)[]
            {
                ("reported", """{"CompletedCount":2,"FailedCount":2}""", 2, 2),
                ("partial", """{"FailedCount":2}""", 1, 2),
                ("stale", """{"CompletedCount":0,"FailedCount":0}""", 1, 1),
                ("conflict", """{"CompletedCount":3,"FailedCount":3}""", 1, 1),
                ("overflow", """{"CompletedCount":2147483647,"FailedCount":2147483647}""", 1, 1),
                ("malformed", """{"CompletedCount":"2","FailedCount":-4}""", 1, 1),
                ("terminal", """{"CompletedCount":3,"FailedCount":0}""", 1, 1)
            };
            foreach (var c in cases)
            {
                context.Add(new BatchJob { Id = c.Id, InputFileId = "input", VirtualKeyId = 41, VirtualKeyGroupId = 3,
                    ProviderId = 11, ProviderType = ProviderType.OpenAI, ProviderJobId = "upstream-" + c.Id,
                    ModelAlias = "alias", ProviderModel = "upstream", Endpoint = "/v1/chat/completions", CompletionWindow = "24h",
                    PricingJson = "{}", BillingRequestId = "bill-" + c.Id, CreatedAt = now, UpdatedAt = now, ProgressJson = c.Progress,
                    State = c.Id == "terminal" ? BatchJobState.Expired : BatchJobState.Polling,
                    CompletedAt = c.Id == "terminal" ? now : null, TotalCount = 4, CompletedCount = 1, FailedCount = 1 });
                foreach (var i in Enumerable.Range(1, 4))
                    context.Add(new BatchItem { JobId = c.Id, LineNumber = i, CustomId = i.ToString(),
                        Outcome = i switch { 1 => BatchItemOutcome.Succeeded, 2 => BatchItemOutcome.Failed, _ => BatchItemOutcome.Pending } });
            }
            await context.SaveChangesAsync(ct);
            var read = new AdminBatchReadService(source);
            var page = await read.ListAsync(1, 25, null, null, null, null, null, null, ct);
            foreach (var c in cases)
            {
                var summary = Assert.Single(page.Items, j => j.Id == c.Id);
                Assert.Equal((c.Succeeded, c.Failed), (summary.CompletedCount, summary.FailedCount));
                Assert.InRange(summary.CompletedCount + summary.FailedCount, 0, summary.TotalCount);
                var detail = (await read.GetAsync(c.Id, ct))!;
                Assert.Equal((c.Succeeded, c.Failed), (detail.Job.CompletedCount, detail.Job.FailedCount));
                Assert.Equal((1, 1, 2), (detail.Outcomes.Succeeded, detail.Outcomes.Failed, detail.Outcomes.Pending));
            }
        }
        finally { await SchemaStartupDatabase.DropAsync(postgres.ConnectionString, db.Name); }
    }

    [Fact]
    public async Task PaginatesByStableOrderFiltersHistoryAndRedactsPrivateEvidence()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var ct = timeout.Token;
        var db = await SchemaStartupDatabase.CreateAsync(postgres.ConnectionString, false, ct);
        try
        {
            await using var source = NpgsqlDataSource.Create(db.ConnectionString);
            await using var context = new ConduitDbContext(new DbContextOptionsBuilder<ConduitDbContext>().UseNpgsql(source).Options);
            await context.Database.MigrateAsync(ct);
            var now = DateTime.UtcNow.Date.AddDays(-2).AddHours(12);
            var files = new[] { "a", "b", "c" }.Select(id => new BatchFile
            {
                Id = "file-" + id, VirtualKeyId = id == "c" ? 42 : 41, ObjectKey = "private-key-" + id,
                FileName = "private.jsonl", Purpose = BatchFilePurpose.Input, CreatedAt = now.AddHours(-1),
                ExpiresAt = id == "b" ? now : DateTime.UtcNow.AddDays(1)
            });
            context.AddRange(files);
            foreach (var id in new[] { "a", "b", "c" })
            {
                var when = id == "c" ? now.AddHours(-3) : now;
                context.Add(new BatchJob
                {
                    Id = id, InputFileId = "file-" + id, VirtualKeyId = id == "c" ? 42 : 41, VirtualKeyGroupId = 5,
                    ProviderId = id == "c" ? 22 : 11, ProviderType = ProviderType.Groq, ModelAlias = id == "c" ? "other" : "chat",
                    ProviderModel = "private-model", Endpoint = "/v1/chat/completions", CompletionWindow = "24h",
                    PricingJson = "{}", BillingRequestId = "bill-" + id, ProviderInputFileId = "upstream-file-id",
                    State = id == "c" ? BatchJobState.NeedsReconciliation : BatchJobState.Ready,
                    ProgressJson = """{"Resolution":{"Evidence":"sensitive operator note"},"Errors":[{"Code":"batch_usage_missing","Message":"RAW SECRET"},{"Code":"RAW SECRET","Message":"RAW SECRET"}]}""",
                    CreatedAt = when, UpdatedAt = when, NextActionAt = id switch
                        { "c" => null, "b" => DateTime.UtcNow.AddHours(1), _ => when },
                    ReservedAmount = id == "c" ? 99_999_999.00000001m : 0, TotalCount = 1
                });
                context.Add(new BatchItem { JobId = id, LineNumber = 1, CustomId = "private-id" });
            }
            await context.SaveChangesAsync(ct);
            var reads = new AdminBatchReadService(source);
            var page = await reads.ListAsync(1, 1, BatchJobState.Ready, now, now.AddHours(1), 11, "chat", 41, ct);
            Assert.Equal(2, page.TotalCount);
            Assert.Equal("b", Assert.Single(page.Items).Id);
            var next = await reads.ListAsync(2, 1, BatchJobState.Ready, now, now.AddHours(1), 11, "chat", 41, ct);
            Assert.Equal("a", Assert.Single(next.Items).Id);
            Assert.Empty((await reads.ListAsync(3, 1, BatchJobState.Ready, now, now.AddHours(1), 11, "chat", 41, ct)).Items);
            Assert.Empty((await reads.ListAsync(1, 25, null, null, now, 11, null, null, ct)).Items); // exclusive end
            Assert.Empty((await reads.ListAsync(1, 25, null, null, null, null, "chat' OR true --", null, ct)).Items);
            var active = (await reads.GetAsync("a", ct))!;
            var expired = (await reads.GetAsync("b", ct))!;
            var uncertain = (await reads.GetAsync("c", ct))!;
            Assert.Contains("overdue", Assert.Single(active.Job.Alerts));
            Assert.Contains("unconfirmed", Assert.Single(uncertain.Job.Alerts));
            Assert.Equal("99999999.00000001", uncertain.Job.ReservedAmount);
            Assert.Equal(1, uncertain.Outcomes.Pending);
            Assert.Equal(new[] { "input", "output", "error" }, active.Files.Select(f => f.Kind));
            Assert.True(active.Files[0].Available);
            Assert.False(expired.Files[0].Available);
            Assert.False(active.Files[1].Available);
            Assert.Contains(active.Errors, e => e.Code == "batch_usage_missing");
            Assert.Contains(active.Errors, e => e.Code == "batch_error");
            Assert.All(active.Errors, e => Assert.DoesNotContain("SECRET", e.ToString()));
            Assert.Null(active.Job.ActualCost);
            Assert.Null(active.Savings);
            Assert.Null(await reads.GetAsync("unknown", ct));

            async Task<string[]> AttentionIds() => (await reads.ListAsync(1, 25, null, null, null, null, null, null, ct,
                needsAttention: true)).Items.Select(j => j.Id).ToArray();
            Assert.Equal(new[] { "a", "c" }, await AttentionIds());
            var leased = await context.BatchJobs.SingleAsync(j => j.Id == "a", ct);
            leased.LeaseOwner = "active";
            leased.LeaseExpiresAt = DateTime.UtcNow.AddMinutes(1);
            leased.LeaseToken = Guid.NewGuid();
            var terminal = await context.BatchJobs.SingleAsync(j => j.Id == "b", ct);
            terminal.State = BatchJobState.Expired;
            terminal.Settlement = BatchSettlementState.NeedsReconciliation;
            terminal.CompletedAt = DateTime.UtcNow;
            terminal.NextActionAt = null;
            await context.SaveChangesAsync(ct);
            Assert.Equal(new[] { "b", "c" }, await AttentionIds());
        }
        finally { await SchemaStartupDatabase.DropAsync(postgres.ConnectionString, db.Name); }
    }
}
#endif
