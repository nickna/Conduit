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
public sealed class AdminBatchActionTests(PostgresLockTestContainerFixture postgres)
{
    [Fact]
    public async Task DownloadHonorsOwnerPurposeAndRetentionAndCancellationRemainsDurable()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var ct = timeout.Token;
        var database = await SchemaStartupDatabase.CreateAsync(postgres.ConnectionString, false, ct);
        try
        {
            await using var source = NpgsqlDataSource.Create(database.ConnectionString);
            await using var db = new ConduitDbContext(new DbContextOptionsBuilder<ConduitDbContext>().UseNpgsql(source).Options);
            await db.Database.MigrateAsync(ct);
            var now = DateTime.UtcNow;
            BatchFile File(string name, BatchFilePurpose purpose, int owner = 1) => new()
            {
                Id = name, VirtualKeyId = owner, Purpose = purpose, ObjectKey = "private-" + name, FileName = "file.jsonl",
                CreatedAt = now.AddDays(-1), ExpiresAt = name == "expired" ? now.AddMinutes(-1) : now.AddDays(1),
                DeletedAt = name == "deleted" ? now.AddHours(-1) : null
            };
            db.BatchFiles.AddRange(File("input", BatchFilePurpose.Input), File("usable", BatchFilePurpose.Output),
                File("expired", BatchFilePurpose.Error), File("deleted", BatchFilePurpose.Output), File("foreign", BatchFilePurpose.Output, 2));
            await db.SaveChangesAsync(ct);
            BatchJob Job(string id, string output) => new()
            {
                Id = id, VirtualKeyId = 1, VirtualKeyGroupId = 1, InputFileId = "input", OutputFileId = output, ErrorFileId = "expired",
                ModelAlias = "alias", ProviderModel = "p", Endpoint = "/v1/chat/completions", CompletionWindow = "24h",
                PricingJson = "{}", BillingRequestId = "bill-" + id, TotalCount = 2, CreatedAt = now, UpdatedAt = now,
                State = id == "terminal" ? BatchJobState.Expired : BatchJobState.NeedsReconciliation,
                CompletedAt = id == "terminal" ? now : null
            };
            db.BatchJobs.AddRange(Job("suspended", "usable"), Job("terminal", "deleted"), Job("bad-purpose", "input"));
            await db.SaveChangesAsync(ct);
            var actions = new AdminBatchActions(source);
            Assert.Equal("private-input", await actions.FindDownloadAsync("suspended", BatchFilePurpose.Input, ct));
            Assert.Equal("private-usable", await actions.FindDownloadAsync("suspended", BatchFilePurpose.Output, ct));
            Assert.Null(await actions.FindDownloadAsync("suspended", BatchFilePurpose.Error, ct));
            Assert.Null(await actions.FindDownloadAsync("terminal", BatchFilePurpose.Output, ct));
            Assert.Null(await actions.FindDownloadAsync("bad-purpose", BatchFilePurpose.Output, ct));
            Assert.Null(await actions.FindDownloadAsync("foreign", BatchFilePurpose.Output, ct));
            Assert.Equal(BatchCancelResult.Terminal, await actions.CancelAsync("terminal", ct));
            Assert.Equal(BatchCancelResult.Missing, await actions.CancelAsync("missing", ct));
            Assert.Equal(BatchCancelResult.Requested, await actions.CancelAsync("suspended", ct));
            var pending = await db.BatchJobs.AsNoTracking().SingleAsync(j => j.Id == "suspended", ct);
            Assert.NotNull(pending.CancellationRequestedAt);
            Assert.Null(pending.NextActionAt);
            Assert.Equal(BatchJobState.NeedsReconciliation, pending.State);
            Assert.Equal(BatchCancelResult.Requested, await actions.CancelAsync("suspended", ct));
            var repeated = await db.BatchJobs.AsNoTracking().SingleAsync(j => j.Id == "suspended", ct);
            Assert.Equal(pending.CancellationRequestedAt, repeated.CancellationRequestedAt);
            Assert.Equal(pending.UpdatedAt, repeated.UpdatedAt);
        }
        finally { await SchemaStartupDatabase.DropAsync(postgres.ConnectionString, database.Name); }
    }
}
#endif
