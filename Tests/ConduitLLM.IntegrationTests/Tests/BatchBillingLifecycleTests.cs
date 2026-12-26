#if !CONDUIT_NATIVE_AOT
using System.Security.Cryptography;
using System.Text.Json;

using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Data;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Enums;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Options;
using ConduitLLM.Configuration.Services;
using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.Services.Batches;
using ConduitLLM.IntegrationTests.Infrastructure;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Persistence.Npgsql;
using ConduitLLM.SchemaStartupFixtures;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Npgsql;
using Xunit;

namespace ConduitLLM.IntegrationTests.Tests;

[Collection("Postgres advisory locks")]
public sealed class BatchBillingLifecycleTests(PostgresLockTestContainerFixture postgres)
{
    [Theory]
    [InlineData("complete")]
    [InlineData("subscriber")]
    [InlineData("partial")]
    [InlineData("partial-cancellation")]
    [InlineData("over")]
    [InlineData("no-invocation")]
    [InlineData("legacy-no-invocation")]
    [InlineData("zero")]
    public async Task OriginalGroupPaysOneAuditableSumAcrossRetries(string scenario)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var ct = timeout.Token;
        var db = await SchemaStartupDatabase.CreateAsync(postgres.ConnectionString, false, ct);
        try
        {
            await using var source = NpgsqlDataSource.Create(db.ConnectionString);
            var reports = new ConduitLLM.Admin.Services.AdminBatchReadService(source);
            await using var context = new ConduitDbContext(new DbContextOptionsBuilder<ConduitDbContext>().UseNpgsql(source).Options);
            await context.Database.MigrateAsync(ct);
            var groupId = RandomNumberGenerator.GetInt32(100_000_000, 900_000_000);
            var key = new VirtualKey { KeyName = "batch", KeyHash = Guid.NewGuid().ToString("N"),
                VirtualKeyGroup = new VirtualKeyGroup { Id = groupId, GroupName = "original", Balance = 1m } };
            var sibling = new VirtualKeyGroup { Id = groupId + 1, GroupName = "replacement", Balance = .2m };
            context.Add(key);
            context.Add(sibling);
            await context.SaveChangesAsync(ct);

            using var redis = new RedisConnectionFactory(Options.Create(new CacheOptions
                { RedisConnectionString = postgres.RedisConnectionString }), NullLogger<RedisConnectionFactory>.Instance);
            await using var spend = new BatchSpendUpdateService(new NpgsqlVirtualKeyRuntimeStore(source), redis,
                Options.Create(new BatchSpendingOptions()), NullLogger<BatchSpendUpdateService>.Instance,
                Mock.Of<IBillingAlertingService>());
            var store = new NpgsqlBatchRuntimeStore(source);
            var billing = new Gateway.Services.Batches.BatchBilling(store, spend.JobSpend);
            var recovery = new BatchAccountingRecovery(store, spend.JobSpend, Options.Create(new BatchWorkerOptions { DeleteProviderFiles = false }));
            await using var commands = new ServiceCollection().AddSingleton(recovery).AddSingleton(spend.JobSpend)
                .AddSingleton<IBatchRuntimeStore>(store).BuildServiceProvider();
            var now = DateTime.UtcNow;
            var id = $"batch_{Guid.NewGuid():N}";
            var rates = new BatchPricingSnapshot(.01m, .01m, .5m,
                SubscriptionDiscountPctV1: scenario == "subscriber" ? 25 : null);
            var job = new BatchJob
            {
                Id = id, BillingRequestId = $"bill-{id}", VirtualKeyId = key.Id, VirtualKeyGroupId = groupId,
                InputFileId = "file-input", ModelAlias = "alias", ProviderModel = "upstream", MappingId = 70,
                ProviderId = 7, ProviderType = ProviderType.OpenAI, ProviderKeyCredentialId = 3,
                AccountFingerprint = new string('a',64), MaximumOutputTokens = 100, DefaultOutputTokens = 10,
                Endpoint = "/v1/chat/completions", CompletionWindow = "24h", CreatedAt = now,
                PricingJson = JsonSerializer.Serialize(rates, BatchAccountingJsonContext.Default.BatchPricingSnapshot)
            };
            await store.CreateFileAsync(new BatchFile { Id = job.InputFileId, ObjectKey = "original", FileName = "batch.jsonl",
                VirtualKeyId = key.Id, CreatedAt = now, ExpiresAt = now.AddHours(1), SizeBytes = 100 }, ct);
            await store.CreateJobAsync(job, new[] { "a", "b" }.Select((string item, int i) =>
                new BatchItem { JobId = id, LineNumber = i + 1, CustomId = item }).ToArray(), ct);

            async Task<(BatchJob, BatchLease)> ClaimAsync()
            {
                var claimed = (await store.TryClaimAsync("replica-" + Guid.NewGuid(), TimeSpan.FromMinutes(1), ct))!;
                Assert.NotNull(claimed);
                return (claimed, new BatchLease(claimed.Id, claimed.LeaseToken!.Value));
            }
            async Task CheckpointAsync(BatchLease lease, BatchCheckpoint change) =>
                Assert.True(await store.CheckpointAsync(lease, change, ct));

            var (ready, lease) = await ClaimAsync();
            await billing.CheckAvailableAsync(key.Id, groupId, .00001m, ct);
            Assert.Equal(402, (await Assert.ThrowsAsync<BatchRoutingException>(() =>
                billing.CheckAvailableAsync(key.Id, groupId, 2m, ct))).StatusCode);
            await using var reservation = await billing.BeginAsync(ready, lease, ct);
            foreach (var (custom, number) in new[] { ("a", 1), ("b", 2) })
                await reservation.ObserveAsync(new BatchRewriteItem(custom, number,
                    new ChatCompletionRequest { Model = "alias", Messages = [new Message { Role = "user", Content = "hello" }] },
                    10) { WireBodyBytes = 100 }, rates, ct);
            var bound = await reservation.ReserveAsync(ct);
            Assert.True(bound > .00000002m);
            Assert.Equal(bound, await reservation.ReserveAsync(ct));
            Assert.Equal(bound, await spend.GetPendingSpendForGroupAsync(groupId));
            await CheckpointAsync(lease, new(BatchJobState.Ready, now, ProviderInputFileId: "remote-file",
                Settlement: BatchSettlementState.Reserved, ReservedAmount: bound));
            (ready, lease) = await ClaimAsync();
            await CheckpointAsync(lease, new(BatchJobState.Submitting, now));
            await billing.MarkStartedAsync(ready, lease, ct);
            var noCall = scenario is "no-invocation" or "legacy-no-invocation";
            if (noCall)
            {
                var known = await billing.CaptureUncertainAsync(ready, lease, ct);
                Assert.Equal(0, known);
                await CheckpointAsync(lease, new(BatchJobState.NeedsReconciliation, null));
                if (scenario == "legacy-no-invocation")
                {
                    // Historical rows can lack a route or prices. Neither is needed to log a verified non-invocation.
                    await using var historic = source.CreateCommand("""
                        UPDATE "BatchJobs" SET "AccountFingerprint" = NULL, "MaximumOutputTokens" = NULL,
                            "DefaultOutputTokens" = NULL, "PricingJson" = '{}'::jsonb WHERE "Id" = @id
                        """);
                    historic.Parameters.AddWithValue("id", id);
                    await historic.ExecuteNonQueryAsync(ct);
                }
                var waived = new BatchResolutionPlan(id, key.Id, "test-operator", "The provider verified that no job was created.", 0m, true, []);
                var closed = await recovery.ResolveAsync(waived, ct);
                Assert.Equal(BatchJobState.Failed, closed.State);
                Assert.Equal(BatchSettlementState.Settled, closed.Settlement);
                Assert.Equal(0, await spend.GetPendingSpendForGroupAsync(groupId));
                Assert.Equal(2, await context.RequestLogs.CountAsync(ct));
                var zero = (await reports.GetAsync(id, ct))!;
                Assert.Equal("0.00000000", zero.Job.ActualCost);
                Assert.Equal("0.00000000", zero.StandardCost);
                Assert.Empty(await context.VirtualKeyGroupTransactions.Where(t => t.ReferenceId == job.BillingRequestId).ToListAsync(ct));
                return;
            }

            // The group is mutable after dispatch. The charge and all evidence must stay with the admission owner.
            key.VirtualKeyGroup = sibling;
            await context.SaveChangesAsync(ct);
            var progress = new BatchProgress { TerminalStatus = scenario switch
                { "partial" => "expired", "partial-cancellation" => "cancelled", _ => "completed" },
                FinalizingAt = DateTime.UtcNow.AddMinutes(-2) };
            await CheckpointAsync(lease, new(BatchJobState.Finalizing, now, ProviderJobId: "upstream", ProgressJson: progress.Serialize()));
            (var finalizing, lease) = await ClaimAsync();
            var usage = scenario == "over" ? new BatchItemUsage(10000,0) : new BatchItemUsage(1,0);
            if (scenario == "zero") usage = new(0, 0);
            if (scenario == "subscriber") usage = new(8, 0);
            foreach (var item in await store.ListItemsAsync(key.Id, id, 0, 100, ct))
            {
                if (scenario == "partial" && item.LineNumber == 2) continue;
                var cancelled = scenario == "zero" || (scenario == "partial-cancellation" && item.LineNumber == 2);
                item.Outcome = cancelled ? BatchItemOutcome.Cancelled : BatchItemOutcome.Succeeded;
                item.UsageJson = JsonSerializer.Serialize(cancelled ? new BatchItemUsage(0, 0) : usage, BatchAccountingJsonContext.Default.BatchItemUsage);
                Assert.Equal(BatchWriteResult.Applied, await store.RecordItemAsync(lease, item, ct));
            }
            var state = scenario switch { "partial" => BatchJobState.Expired, "partial-cancellation" => BatchJobState.Cancelled, _ => BatchJobState.Completed };
            if (scenario == "partial")
            {
                var known = await billing.CaptureUncertainAsync(finalizing, lease, ct);
                Assert.Equal(.00000001m, known);
                Assert.Equal(bound, await spend.GetPendingSpendForGroupAsync(groupId));
                await CheckpointAsync(lease, new(state, null, Settlement: BatchSettlementState.NeedsReconciliation,
                    ProgressJson: (progress with { ConfirmedCharge = known }).Serialize()));
                var pending = (await reports.GetAsync(id, ct))!;
                Assert.Equal(nameof(BatchJobState.Expired), pending.Job.Status);
                Assert.Equal(nameof(BatchSettlementState.NeedsReconciliation), pending.Job.Settlement);
                Assert.Equal("0.00000001", pending.ConfirmedCost);
                Assert.Null(pending.Job.ActualCost);
                Assert.Null(pending.Savings);
            }
            else
            {
                await CheckpointAsync(lease, new(state, now));
                (var terminal, lease) = await ClaimAsync();
                var result = await billing.SettleAsync(terminal, lease, false, ct);
                if (scenario == "over")
                {
                    Assert.Null(result);
                    var known = await billing.CaptureUncertainAsync(terminal, lease, ct);
                    Assert.Equal(.0001m, known);
                    Assert.Equal(known, await spend.GetPendingSpendForGroupAsync(groupId));
                    await CheckpointAsync(lease, new(state, null, Settlement: BatchSettlementState.NeedsReconciliation,
                        ProgressJson: (progress with { ConfirmedCharge = known }).Serialize()));
                }
                else
                {
                    Assert.NotNull(result);
                    // Simulate a missing response after ledger commit and before the job checkpoint.
                    Assert.Equal(result, await billing.SettleAsync(terminal, lease, false, ct));
                    await CheckpointAsync(lease, new(state, null, Settlement: BatchSettlementState.Settled,
                        SettledAmount: result.Amount, BilledAt: result.BilledAt));
                }
            }
            decimal expected = scenario switch
                { "partial" => .00000004m, "partial-cancellation" => .00000001m, "over" => .0001m, "zero" => 0m,
                  "subscriber" => .00000006m, _ => .00000002m };
            if (scenario is "partial" or "over")
            {
                var decisions = scenario == "partial" ? new[] { new BatchLineDecision(2, "expired", .00000003m) } : [];
                var plan = new BatchResolutionPlan(id, key.Id, "operator-1", "Verified provider statement 112", expected, false, decisions);
                Assert.Equal(0, await BatchAccountingCommand.RunAsync(["batch-accounting", "inspect", key.Id.ToString(), id], commands, ct));
                await Assert.ThrowsAsync<InvalidDataException>(() => recovery.ResolveAsync(plan with { Total = expected + 1 }, ct));
                var resolved = await recovery.ResolveAsync(plan, ct);
                Assert.Equal(expected, resolved.SettledAmount);
                Assert.Equal("operator-1", BatchProgress.FromJob(resolved).Resolution!.Actor);
                var path = Path.GetTempFileName();
                try
                {
                    await File.WriteAllTextAsync(path, JsonSerializer.Serialize(plan, BatchWorkerJsonContext.Default.BatchResolutionPlan), ct);
                    Assert.Equal(0, await BatchAccountingCommand.RunAsync(["batch-accounting", "resolve", path], commands, ct));
                    Assert.Equal(resolved.BilledAt, (await store.GetJobAsync(key.Id, id, ct))!.BilledAt);
                    await File.WriteAllTextAsync(path, """{"JobId":"batch_x","VirtualKeyId":1,"Actor":"a","Evidence":"e","Total":0,"NoInvocation":false,"Rows":[{"Line":1,"Outcome":"succeeded"}]}""", ct);
                    await Assert.ThrowsAsync<JsonException>(() => BatchAccountingCommand.RunAsync(["batch-accounting", "resolve", path], commands, ct));
                }
                finally { File.Delete(path); }
                await Assert.ThrowsAsync<InvalidOperationException>(() => recovery.ResolveAsync(plan with { Actor = "other" }, ct));
            }
            var saved = (await store.GetJobAsync(key.Id, id, ct))!;
            var logs = await context.RequestLogs.AsNoTracking().OrderBy(r => r.Id).ToArrayAsync(ct);
            Assert.Equal(2, logs.Length);
            Assert.Equal(expected, logs.Sum(r => r.Cost));
            Assert.All(logs, r =>
            {
                Assert.Equal(groupId, r.BillingVirtualKeyGroupId);
                Assert.Equal(key.Id, r.VirtualKeyId);
                Assert.Equal(saved.BilledAt, r.BilledAtUtc);
            });
            Assert.Equal(expected, saved.SettledAmount);
            var debits = await context.VirtualKeyGroupTransactions.AsNoTracking().Where(t => t.ReferenceId == job.BillingRequestId).ToListAsync(ct);
            var debit = Assert.Single(debits);
            var report = (await reports.GetAsync(id, ct))!;
            Assert.Equal(debit.Amount.ToString("F8", System.Globalization.CultureInfo.InvariantCulture), report.Job.ActualCost);
            Assert.Equal(report.Job.ActualCost, report.ConfirmedCost);
            Assert.Equal(groupId, report.Job.VirtualKeyGroupId);
            if (scenario == "partial") Assert.Null(report.Savings); // Manual charge for a line without normalized usage.
            else
            {
                var standard = scenario switch
                {
                    "over" => .0002m, "partial-cancellation" => .00000001m, "zero" => 0m,
                    "subscriber" => .00000012m, _ => .00000002m
                };
                Assert.Equal(standard.ToString("F8", System.Globalization.CultureInfo.InvariantCulture), report.StandardCost);
                Assert.Equal((standard - debit.Amount).ToString("F8", System.Globalization.CultureInfo.InvariantCulture), report.Savings);
            }
            Assert.Equal(expected, debit.Amount); // The ledger stores the magnitude and direction separately.
            if (expected > 0) Assert.Equal(TransactionType.Debit, debit.TransactionType);
            Assert.Equal(1m - expected, await context.VirtualKeyGroups.AsNoTracking().Where(g => g.Id == groupId).Select(g => g.Balance).SingleAsync(ct));
            Assert.Equal(.2m, await context.VirtualKeyGroups.AsNoTracking().Where(g => g.Id == sibling.Id).Select(g => g.Balance).SingleAsync(ct));
            Assert.Equal(0, await spend.GetPendingSpendForGroupAsync(groupId));
        }
        finally { await SchemaStartupDatabase.DropAsync(postgres.ConnectionString, db.Name); }
    }
}
#endif
