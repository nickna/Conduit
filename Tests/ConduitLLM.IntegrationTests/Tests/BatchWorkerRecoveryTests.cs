#if !CONDUIT_NATIVE_AOT
using System.Text;
using System.Text.Json;

using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Data;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models.Batches;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Gateway.Services.Batches;
using ConduitLLM.IntegrationTests.Infrastructure;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Persistence.Npgsql;
using ConduitLLM.Providers.Batches;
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
public sealed class BatchWorkerRecoveryTests(PostgresLockTestContainerFixture postgres)
{
    [Theory]
    [InlineData("expiry")]
    [InlineData("ambiguous")]
    [InlineData("lost-claim")]
    [InlineData("cancel-ready")]
    [InlineData("cancel-create")]
    [InlineData("denied")]
    [InlineData("mismatched-settlement")]
    [InlineData("unknown-status")]
    [InlineData("throttled")]
    [InlineData("legacy")]
    [InlineData("finalize-exhausted")]
    [InlineData("finalize-unavailable")]
    [InlineData("legacy-finalization")]
    public async Task FreshReplicasResumeOnlyDurableWork(string scenario)
    {
        var db = await SchemaStartupDatabase.CreateAsync(postgres.ConnectionString, false);
        try
        {
            await using var source = NpgsqlDataSource.Create(db.ConnectionString);
            await using var context = new ConduitDbContext(new DbContextOptionsBuilder<ConduitDbContext>().UseNpgsql(source).Options);
            await context.Database.MigrateAsync();
            context.Add(new VirtualKey
            {
                Id = 41, KeyName = "recovery-test", KeyHash = Guid.NewGuid().ToString("N"),
                VirtualKeyGroup = new VirtualKeyGroup { Id = 1, GroupName = "recovery-test" }
            });
            await context.SaveChangesAsync();
            var run = new Run(source, scenario);
            await run.ExerciseAsync();
        }
        finally { await SchemaStartupDatabase.DropAsync(postgres.ConnectionString, db.Name); }
    }

    private sealed class Run(NpgsqlDataSource source, string scenario) : IBatchBilling, IBatchReservation
    {
        private const string Input = """{"custom_id":"a","method":"POST","url":"/v1/chat/completions","body":{"model":"alias","messages":[{"role":"user","content":"hello"}]}}""";
        private readonly NpgsqlBatchRuntimeStore _store = new(source);
        private readonly Mock<IBatchProviderClient> _client = new(MockBehavior.Strict);
        private readonly Mock<IBatchProviderClientFactory> _clients = new(MockBehavior.Strict);
        private readonly Mock<IBatchObjectStore> _objects = new(MockBehavior.Strict);
        private int _creates, _uploads, _starts, _downloads, _puts, _settlements, _cancels, _polls;
        private readonly HashSet<string> _deleted = [];
        private bool _observed;
        private bool Local => scenario is "cancel-ready" or "denied";
        private BatchProviderStatus Terminal => scenario switch
        {
            "expiry" => BatchProviderStatus.Expired,
            "cancel-create" => BatchProviderStatus.Cancelled,
            _ => BatchProviderStatus.Completed
        };

        private static BatchProviderJob Remote(BatchProviderStatus status) =>
            new("upstream", status, null, "uploaded",
                status is BatchProviderStatus.Completed or BatchProviderStatus.Expired or BatchProviderStatus.Cancelled ? "results" : null,
                null, 1, null, null, [], "/v1/chat/completions", "24h", null, null);

        public async Task ExerciseAsync()
        {
            var now = DateTime.UtcNow;
            await _store.CreateFileAsync(new BatchFile
            {
                Id = "file", ObjectKey = "input", VirtualKeyId = 41, FileName = "input.jsonl",
                CreatedAt = now, ExpiresAt = now.AddDays(1), SizeBytes = Input.Length
            });
            await _store.CreateJobAsync(new BatchJob
            {
                Id = "local", VirtualKeyId = 41, VirtualKeyGroupId = 1, BillingRequestId = "bill-local",
                InputFileId = "file", ModelAlias = "alias", ProviderModel = "upstream-model",
                MappingId = 1, ProviderId = 1, ProviderType = ProviderType.OpenAI, ProviderKeyCredentialId = 1,
                AccountFingerprint = new string('a', 64), MaximumOutputTokens = 128, DefaultOutputTokens = 32,
                Endpoint = "/v1/chat/completions", CompletionWindow = "24h", CreatedAt = now,
                MetadataJson = """{"purpose":"test"}""",
                PricingJson = JsonSerializer.Serialize(new BatchPricingSnapshot(2, 4, .5m),
                    BatchAccountingJsonContext.Default.BatchPricingSnapshot)
            }, [new BatchItem { JobId = "local", CustomId = "a", LineNumber = 1 }]);
            Configure();
            if (scenario == "legacy")
            {
                await ExecuteAsync("""UPDATE "BatchJobs" SET "AccountFingerprint" = NULL, "MaximumOutputTokens" = NULL, "DefaultOutputTokens" = NULL""");
                var suspended = await StepAsync();
                Assert.Equal(BatchJobState.NeedsReconciliation, suspended.State);
                Assert.Null(suspended.NextActionAt);
                Assert.Equal(0, _uploads);
                return;
            }
            if (scenario == "cancel-ready") Assert.True(await _store.RequestCancellationAsync(41, "local"));
            var uploaded = await StepAsync();
            if (scenario != "cancel-ready") Assert.Equal("uploaded", uploaded.ProviderInputFileId);

            if (scenario == "lost-claim")
            {
                // Kill a replica at the dispatch boundary. Its successor cannot tell
                // whether the call was sent, so must never take the create path.
                var claimed = (await _store.TryClaimAsync("dead", TimeSpan.FromMinutes(1)))!;
                var stale = new BatchLease(claimed.Id, claimed.LeaseToken!.Value);
                Assert.True(await _store.CheckpointAsync(stale, new(BatchJobState.Submitting, DateTime.UtcNow)));
                await ExecuteAsync("""UPDATE "BatchJobs" SET "LeaseExpiresAt" = now() - interval '1 second'""");
                Assert.Equal(BatchJobState.NeedsReconciliation, (await StepAsync()).State);
                Assert.False(await _store.CheckpointAsync(stale, new(BatchJobState.Polling, DateTime.UtcNow, ProviderJobId: "late")));
                Assert.Equal(0, _creates);
                return;
            }

            if (!Local)
            {
                var submitted = await StepAsync();
                if (scenario == "ambiguous")
                {
                    Assert.Equal(BatchJobState.NeedsReconciliation, submitted.State);
                    Assert.Null(submitted.NextActionAt);
                    Assert.Null(await _store.TryClaimAsync("other", TimeSpan.FromMinutes(1)));
                    var recovery = new BatchSubmissionRecovery(_store, _clients.Object);
                    Assert.False(await recovery.AttachAsync("local", "unrelated", default));
                    Assert.True(await recovery.AttachAsync("local", "upstream", default));
                }
                else Assert.Equal("upstream", submitted.ProviderJobId);
                if (scenario == "unknown-status")
                {
                    var current = submitted;
                    for (int i = 0; i < 6 && current.NextActionAt != null; i++) current = await StepAsync();
                    Assert.Equal(BatchJobState.NeedsReconciliation, current.State);
                    Assert.Equal("upstream", current.ProviderJobId);
                    Assert.Null(current.NextActionAt);
                    Assert.Equal(1, _creates);
                    var claim = (await _store.TryClaimReconciliationAsync("local", "operator", TimeSpan.FromMinutes(1)))!;
                    var lease = new BatchLease(claim.Id, claim.LeaseToken!.Value);
                    Assert.False(await _store.CheckpointAsync(lease, new(BatchJobState.Completed, null,
                        Settlement: BatchSettlementState.NeedsReconciliation)));
                    Assert.Equal((claim, lease), await BatchJobProcessor.RestoreTerminalAsync(_store, claim, lease, default));
                    return;
                }
                if (scenario == "throttled")
                {
                    var delayed = await StepAsync();
                    Assert.Equal(BatchJobState.Polling, delayed.State);
                    Assert.True(delayed.NextActionAt > DateTime.UtcNow.AddMinutes(4));
                    Assert.False(await _store.TryAcquireProviderSlotAsync(1, null, 100));
                }
                if (scenario == "cancel-create")
                {
                    var cancelling = await StepAsync();
                    Assert.Equal(BatchJobState.Polling, cancelling.State);
                    Assert.Equal("cancelling", BatchProgress.FromJob(cancelling).Status);
                }
                Assert.Equal(BatchJobState.Finalizing, (await StepAsync()).State);
                if (scenario is "finalize-exhausted" or "finalize-unavailable" or "legacy-finalization")
                {
                    await ResolveInterruptedFinalizationAsync();
                    return;
                }
                if (scenario == "expiry")
                {
                    // First download breaks, then publication breaks after the row was recorded.
                    Assert.Null((await StepAsync()).OutputFileId);
                    Assert.Null((await StepAsync()).OutputFileId);
                    Assert.Empty(await _store.ListFilesAsync(41, null, 10, false, false));
                }
                var terminal = await StepAsync();
                Assert.Equal(Terminal.ToString(), terminal.State.ToString());
                Assert.Equal(1, terminal.CompletedCount);
                Assert.NotNull(await _store.GetFileAsync(41, terminal.OutputFileId!));
                Assert.Null(await _store.GetFileAsync(42, terminal.OutputFileId!));
                Assert.Equal(BatchSettlementState.Reserved, terminal.Settlement);
                if (scenario == "expiry")
                    Assert.Equal(BatchSettlementState.Reserved, (await StepAsync()).Settlement);
            }
            else if (scenario == "denied") Assert.Equal(BatchJobState.Failed, (await StepAsync()).State);
            else Assert.Equal(BatchJobState.Cancelled, uploaded.State);

            var settled = await StepAsync();
            if (scenario == "mismatched-settlement")
            {
                Assert.Equal(BatchJobState.Completed, settled.State);
                Assert.Equal(BatchSettlementState.NeedsReconciliation, settled.Settlement);
                Assert.Null(settled.NextActionAt);
                Assert.Single(BatchProgress.FromJob(settled).Errors, e => e.Code == "reconciliation_required");
                Assert.Equal(1, _creates);
                Assert.Equal(1, _settlements);
                Assert.Empty(_deleted);
                return;
            }
            Assert.Equal(BatchSettlementState.Settled, settled.Settlement);
            Assert.Equal(Local ? 0m : .01m, settled.SettledAmount);
            if (scenario != "cancel-ready")
            {
                Assert.NotNull(settled.NextActionAt);
                Assert.Null((await StepAsync()).NextActionAt);
                Assert.Contains("uploaded", _deleted);
                if (!Local) Assert.Contains("results", _deleted);
            }
            Assert.Equal(scenario == "cancel-ready" ? 0 : 1, _uploads);
            Assert.Equal(scenario == "cancel-create" ? 1 : 0, _cancels);
            Assert.Equal(Local ? 0 : 1, _creates);
            Assert.Equal(scenario == "expiry" ? 2 : 1, _settlements);
        }

        private async Task ResolveInterruptedFinalizationAsync()
        {
            if (scenario == "legacy-finalization")
            {
                // Reproduce the previous worker's suspension, leaving the terminal
                // status in ProgressJson while the job itself has no completion time.
                var old = (await _store.TryClaimAsync("old-worker", TimeSpan.FromMinutes(1)))!;
                var oldLease = new BatchLease(old.Id, old.LeaseToken!.Value);
                Assert.True(await _store.CheckpointAsync(oldLease, new(BatchJobState.NeedsReconciliation, null)));
                var claim = (await _store.TryClaimReconciliationAsync("local", "operator", TimeSpan.FromMinutes(1)))!;
                var lease = new BatchLease(claim.Id, claim.LeaseToken!.Value);
                Assert.Null(claim.CompletedAt);
                Assert.False(await _store.CheckpointAsync(lease, new(BatchJobState.Expired, null,
                    Settlement: BatchSettlementState.NeedsReconciliation)));
                Assert.False(await _store.CheckpointAsync(lease, new(BatchJobState.Completed, DateTime.UtcNow)));
                Assert.True(await _store.CheckpointAsync(lease, new(BatchJobState.NeedsReconciliation, null)));
                await Assert.ThrowsAsync<BatchLeaseLostException>(() =>
                    BatchJobProcessor.RestoreTerminalAsync(_store, claim, lease, default));
            }
            else
            {
                if (scenario == "finalize-unavailable")
                    _clients.Setup(x => x.CreateForJobAsync(It.IsAny<BatchJob>(), It.IsAny<CancellationToken>()))
                        .ThrowsAsync(new InvalidDataException("Pinned account unavailable"));
                else
                {
                    // Exhaust publication retries after persisting a successful row.
                    _objects.Setup(x => x.PutAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
                        .ThrowsAsync(new IOException("Publication unavailable"));
                    for (int i = 0; i < 9; i++)
                        Assert.Equal(BatchJobState.Finalizing, (await StepAsync()).State);
                }
                var failed = await StepAsync();
                Assert.Equal(BatchJobState.Completed, failed.State);
                Assert.Equal(BatchSettlementState.NeedsReconciliation, failed.Settlement);
                Assert.NotNull(failed.CompletedAt);
                Assert.Null(failed.NextActionAt);
                Assert.Null(failed.OutputFileId);
                Assert.Equal(scenario == "finalize-exhausted" ? 1 : 0, failed.CompletedCount);
                Assert.Equal("upstream", failed.ProviderJobId);
                Assert.Equal("completed", BatchProgress.FromJob(failed).TerminalStatus);
                Assert.Equal(0, _settlements);
            }

            // A matching invoice can settle either path without polling or dispatch.
            var calls = _clients.Invocations.Count;
            const decimal amount = .000008m; // (4 input * 2 + 2 output * 4) * .5 per million
            var spend = new Mock<IBatchJobSpendService>(MockBehavior.Strict);
            spend.Setup(x => x.SettleAsync(It.IsAny<BatchJob>(), amount, It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>(), true))
                .ReturnsAsync(new SpendReservationSettlementResult(SpendReservationSettlementStatus.Settled, amount));
            var recovery = new BatchAccountingRecovery(_store, spend.Object, Options.Create(new BatchWorkerOptions()));
            var plan = new BatchResolutionPlan("local", 41, "operator", "Verified invoice", amount, false,
                [new BatchLineDecision(1, "succeeded", amount)]);
            var resolved = await recovery.ResolveAsync(plan, default);
            Assert.Equal(BatchJobState.Completed, resolved.State);
            Assert.Equal(BatchSettlementState.Settled, resolved.Settlement);
            Assert.Equal(amount, resolved.SettledAmount);
            Assert.Equal(resolved.BilledAt, (await recovery.ResolveAsync(plan, default)).BilledAt);
            Assert.Single(spend.Invocations);
            Assert.Equal(calls, _clients.Invocations.Count);
            Assert.Equal(1, _creates);
        }

        private async Task ExecuteAsync(string sql)
        {
            await using var cmd = source.CreateCommand(sql);
            await cmd.ExecuteNonQueryAsync();
        }

        private async Task<BatchJob> StepAsync()
        {
            // Advance only already scheduled work. Rebuild the worker and store on every
            // step so a successful run cannot rely on process-local state or a sticky lease.
            await ExecuteAsync("""UPDATE "BatchJobs" SET "NextActionAt" = now() WHERE "NextActionAt" IS NOT NULL; DELETE FROM "BatchProviderThrottles" """);
            var store = new NpgsqlBatchRuntimeStore(source);
            var files = Options.Create(new BatchFileOptions());
            var jsonl = new BatchJsonlProcessor(Options.Create(new BillingAdmissionOptions()), files);
            var routing = new BatchRoutingService(store, _objects.Object, null!, null!, jsonl, null!, files,
                Options.Create(new BatchAdmissionLimits()), NullLogger<BatchRoutingService>.Instance);
            var services = new ServiceCollection();
            services.AddSingleton<IBatchRuntimeStore>(store);
            services.AddSingleton<IBatchBilling>(this);
            services.AddSingleton(new BatchJobProcessor(store, _clients.Object, routing,
                new BatchResultIngestor(store, _objects.Object, files), this, Options.Create(new BatchWorkerOptions()),
                NullLogger<BatchJobProcessor>.Instance));
            await using var provider = services.BuildServiceProvider();
            using var worker = new BatchWorker(provider.GetRequiredService<IServiceScopeFactory>(),
                provider.GetRequiredService<IServiceProviderIsService>(), NullLogger<BatchWorker>.Instance);
            Assert.True(await worker.RunOnceAsync(default));
            return (await store.GetJobAsync(41, "local"))!;
        }

        private void Configure()
        {
            _objects.Setup(x => x.OpenAsync("input", It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => new MemoryStream(Encoding.UTF8.GetBytes(Input)));
            _objects.Setup(x => x.PutAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
                .Returns((string _, Stream stream, CancellationToken ct) =>
                {
                    if (++_puts == 1 && scenario == "expiry") throw new IOException("Interrupted publication");
                    return stream.CopyToAsync(Stream.Null, ct);
                });
            _clients.Setup(x => x.CreateForJobAsync(It.IsAny<BatchJob>(), It.IsAny<CancellationToken>())).ReturnsAsync(_client.Object);
            _client.SetupGet(x => x.Capabilities).Returns(BatchProviderCatalog.Get(ProviderType.OpenAI));
            _client.Setup(x => x.UploadAsync(It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => { _uploads++; return new BatchProviderFile("uploaded", null, null, null, null, null, null); });
            _client.Setup(x => x.CreateAsync(It.IsAny<BatchSubmission>(), It.IsAny<CancellationToken>()))
                .Returns(async (BatchSubmission submission, CancellationToken ct) =>
                {
                    _creates++;
                    Assert.Equal(1, _starts);
                    Assert.Equal("test", submission.Metadata!["purpose"]);
                    Assert.Equal(BatchJobState.Submitting, (await _store.GetJobAsync(41, "local", ct))!.State);
                    if (scenario == "ambiguous") throw new BatchProviderException(BatchFailureKind.AmbiguousSubmission, "Lost reply");
                    if (scenario == "cancel-create") await _store.RequestCancellationAsync(41, "local", ct);
                    return Remote(BatchProviderStatus.InProgress) with { CompletedCount = 0 };
                });
            _client.Setup(x => x.CancelAsync("upstream", It.IsAny<CancellationToken>())).ReturnsAsync(() =>
            {
                _cancels++;
                return Remote(BatchProviderStatus.Cancelling);
            });
            _client.Setup(x => x.GetAsync("upstream", It.IsAny<CancellationToken>())).ReturnsAsync(() =>
            {
                if (scenario == "throttled" && ++_polls == 1)
                    throw new BatchProviderException(BatchFailureKind.Retryable, "Slow down",
                        System.Net.HttpStatusCode.TooManyRequests, TimeSpan.FromMinutes(5));
                return Remote(scenario == "unknown-status" ? BatchProviderStatus.Unknown : Terminal);
            });
            _client.Setup(x => x.GetAsync("unrelated", It.IsAny<CancellationToken>()))
                .ReturnsAsync(Remote(Terminal) with { Id = "unrelated", InputFileId = "wrong-input" });
            _client.Setup(x => x.ReadResultsAsync("results", It.IsAny<CancellationToken>())).Returns(Rows);
            _client.Setup(x => x.DeleteFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns((string id, CancellationToken _) => { _deleted.Add(id); return Task.CompletedTask; });
        }

        private async IAsyncEnumerable<BatchProviderRow> Rows()
        {
            await Task.Yield();
            var row = new BatchProviderRow("a", "id", "request", 200, JsonElement.Parse("""{"model":"alias","choices":[]}"""),
                new BatchItemUsage(4, 2), null, BatchItemOutcome.Succeeded);
            yield return row;
            if (++_downloads == 1 && scenario == "expiry") throw new IOException("Interrupted download");
            yield return row;
        }

        public Task<IBatchReservation> BeginAsync(BatchJob job, BatchLease lease, CancellationToken ct) =>
            Task.FromResult<IBatchReservation>(this);
        public Task CheckAvailableAsync(int owner, int group, decimal maximum, CancellationToken ct) => Task.CompletedTask;
        public Task<decimal> CaptureUncertainAsync(BatchJob job, BatchLease lease, CancellationToken ct) => Task.FromResult(0m);
        public ValueTask ObserveAsync(BatchRewriteItem item, BatchPricingSnapshot prices, CancellationToken ct)
        {
            Assert.Equal(.5m, prices.Multiplier);
            _observed = true;
            return ValueTask.CompletedTask;
        }
        public Task<decimal> ReserveAsync(CancellationToken ct) => Task.FromResult(_observed ? 1m : throw new InvalidOperationException());
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public Task MarkStartedAsync(BatchJob job, BatchLease lease, CancellationToken ct)
        {
            if (scenario == "denied") throw new BatchDispatchDeniedException();
            _starts++;
            return Task.CompletedTask;
        }
        public async Task<BatchSettlement?> SettleAsync(BatchJob job, BatchLease lease, bool noInvocation, CancellationToken ct)
        {
            Assert.Equal(Local, noInvocation);
            Assert.Equal(1, job.CompletedCount + job.FailedCount);
            if (!Local)
            {
                var result = await _store.RecordItemAccountingAsync(lease, "a", .01m, null, ct);
                Assert.True(result is BatchWriteResult.Applied or BatchWriteResult.AlreadyApplied);
            }
            if (++_settlements == 1 && scenario == "expiry") throw new IOException("Interrupted settlement");
            return new(Local ? 0m : scenario == "mismatched-settlement" ? .02m : .01m, job.CompletedAt!.Value);
        }
    }
}
#endif
