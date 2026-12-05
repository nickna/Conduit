using ConduitLLM.Configuration.Entities;
using ConduitLLM.Persistence.Interfaces;

internal sealed partial class BatchStoreContract
{
    private const string Payload = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private async Task ExecutionAsync()
    {
        await ProviderThrottleAsync();
        await KeyedAdmissionAsync();
        var lease = await SubmissionCapacityAsync();
        await PublishResultsAsync(lease);
    }

    private async Task ProviderThrottleAsync()
    {
        var slots = await RaceAsync(_ => store.TryAcquireProviderSlotAsync(77, null, 60_000, token), throttle: true);
        Check(slots.Count(x => x) == 1, "one replica acquires a provider slot");
        Check(await store.TryAcquireProviderSlotAsync(78, null, 0, token), "independent provider slot");
        Check(!await store.TryAcquireProviderSlotAsync(78, DateTime.UtcNow.AddHours(1), 0, token), "extend cooldown");
        Check(!await store.TryAcquireProviderSlotAsync(78, Created, 0, token), "a shorter cooldown never grants a slot");
        Check(!await store.TryAcquireProviderSlotAsync(78, null, 0, token), "provider cooldown cannot move backwards");
        await UpdateOneAsync("""
            UPDATE "BatchProviderThrottles" SET "NextAllowedAt" = now() - interval '1 second' WHERE "ProviderId" = 78
            """);
        Check(await store.TryAcquireProviderSlotAsync(78, null, 0, token), "expired cooldown permits acquisition");
    }

    private async Task KeyedAdmissionAsync()
    {
        const int owner = 61, other = 62;
        await FileAsync("keyed-in", owner);
        await FileAsync("other-in", other);
        Task<bool> Submit(string id, int who, string input, string? payload) =>
            store.TryCreateJobAsync(Job(id, input, who, key: Fingerprint, payload: payload, provider: 77),
                [Item(id, "one", 1), Item(id, "two", 2)], 2, token);

        await RejectAsync<ArgumentException>(() => Submit("no-payload", owner, "keyed-in", null));
        var winners = await RaceAsync(i => Submit($"keyed-{i}", owner, "keyed-in", Payload));
        var winner = Array.IndexOf(winners, true);
        Check(winners.Count(x => x) == 1, "one concurrent submission per owner and key");
        Check(!await Submit("different", owner, "missing", Fingerprint), "duplicate detected before revalidating input");
        var job = await store.GetByIdempotencyKeyAsync(owner, Fingerprint, token);
        Check(job is { IdempotencyKeyHash: Fingerprint, PayloadHash: Payload } && job.Id == $"keyed-{winner}" &&
            JsonNumber(job.MetadataJson!, "admitted") == 1 && JsonNumber(job.ProgressJson!, "step") == 0,
            "replay can compare the original payload and recover the same job");
        Check((await store.ListJobsAsync(owner, null, 10, token)).Count == 1, "duplicate admission leaves no other job");
        Check(await store.GetByIdempotencyKeyAsync(other, Fingerprint, token) == null, "key lookup isolates owners");
        Check(await Submit("other-keyed", other, "other-in", Fingerprint), "independent owner may reuse the same key");
    }

    private async Task<BatchLease> SubmissionCapacityAsync()
    {
        var leases = new[] { await ClaimAsync(), await ClaimAsync() };
        var submit = new BatchCheckpoint(BatchJobState.Submitting, Created, ProviderInputFileId: "upstream-input",
            Settlement: BatchSettlementState.Reserved, ReservedAmount: 1m, MaxConcurrentSubmissions: 1);
        var results = await RaceAsync(i => store.CheckpointAsync(leases[i % 2], submit, token));
        Check(results.Count(x => x) == 1, "only one provider submission can enter the final slot");
        var index = Array.IndexOf(results, true) % 2;
        var waiting = leases[1 - index];
        Check(await store.CheckpointAsync(leases[index], new(BatchJobState.Polling, Created,
            ProviderJobId: "remote-keyed", ProgressJson: """{"step":1}"""), token), "persist remote job");
        Check(!await store.CheckpointAsync(waiting, submit, token), "polling holds capacity");
        Check(await store.CheckpointAsync(await ClaimAsync(), new(BatchJobState.NeedsReconciliation, null), token),
            "suspend ambiguous provider work");
        Check(!await store.CheckpointAsync(waiting, submit, token), "ambiguous work holds capacity");
        var recovery = await store.TryClaimReconciliationAsync(leases[index].JobId, "operator", Duration, token);
        Check(await store.CheckpointAsync(Lease(recovery!), new(BatchJobState.Finalizing, Created), token),
            "confirmed completion releases provider capacity");
        Check(await store.CheckpointAsync(waiting, submit, token), "same waiting lease can retry after capacity frees");
        return await ClaimAsync();
    }

    private async Task PublishResultsAsync(BatchLease lease)
    {
        var job = await store.GetJobAsync(61, lease.JobId, token) ?? await store.GetJobAsync(62, lease.JobId, token)
            ?? throw new InvalidOperationException("Missing keyed job.");
        var owner = job.VirtualKeyId;
        Check(JsonNumber(job.ProgressJson!, "step") == 1, "null checkpoint progress preserves the previous snapshot");
        var result = Item(job.Id, "one", 1);
        result.Outcome = BatchItemOutcome.Succeeded;
        result.ResultDigest = Payload;
        Check(await store.RecordItemAsync(lease, result, token) == BatchWriteResult.Applied, "defer cost on success");
        Check(await store.RecordItemAsync(lease, result, token) == BatchWriteResult.AlreadyApplied, "identical result replay");
        result.ResultDigest = Fingerprint;
        Check(await store.RecordItemAsync(lease, result, token) == BatchWriteResult.Conflict, "changed body conflicts");
        Check((await store.ListItemsAsync(owner, job.Id, 0, 1, token)).Single() is { ResultDigest: Payload, Cost: null },
            "original digest retained before billing");

        var output = File("atomic-output", owner, BatchFilePurpose.Output, bytes: 1_001);
        var error = File("atomic-error", owner, BatchFilePurpose.Error);
        var publish = new BatchCheckpoint(BatchJobState.Completed, null, Settlement: BatchSettlementState.NeedsReconciliation,
            OutputFile: output, ErrorFile: error, ProgressJson: """{"step":2}""");
        Check(!await store.CheckpointAsync(new(lease.JobId, Guid.NewGuid()), publish, token), "stale publisher fenced");
        Check(!await store.CheckpointAsync(lease, publish with { OutputFileId = "different" }, token), "mismatched ID");
        Check(!await store.CheckpointAsync(lease, publish with { ErrorFile = File("foreign-error", 99, BatchFilePurpose.Error) }, token),
            "foreign result rejected");
        Check(!await store.CheckpointAsync(lease, publish with { ErrorFile = File("bad-purpose", owner) }, token),
            "incorrect result purpose rejected");
        // The output sorts first. A collision on the second insert must roll back both.
        Check(!await store.CheckpointAsync(lease, publish with
        {
            ErrorFile = File("input", owner, BatchFilePurpose.Error, objectKey: "private/zz-collision")
        }, token), "colliding result rejected");
        Check(await store.GetFileAsync(owner, output.Id, token) == null && await store.GetFileAsync(owner, error.Id, token) == null,
            "failed publication exposes neither file");
        Check(JsonNumber((await store.GetJobAsync(owner, job.Id, token))!.ProgressJson!, "step") == 1,
            "failed publication preserves progress");
        Check(await store.CheckpointAsync(lease, publish, token), "publish partial results for reconciliation");
        var published = await store.GetByIdempotencyKeyAsync(owner, Fingerprint, token);
        Check(published is { OutputFileId: "atomic-output", ErrorFileId: "atomic-error", CompletedCount: 1 } &&
            JsonNumber(published.ProgressJson!, "step") == 2 && JsonNumber(published.MetadataJson!, "admitted") == 1,
            "file IDs, counts and progress visible together");
        Check(await store.GetFileAsync(owner, output.Id, token) != null && await store.GetFileAsync(owner, error.Id, token) != null,
            "checkpoint results visible even at input quota");
        var recovery = await store.TryClaimReconciliationAsync(job.Id, "operator", Duration, token);
        var resumed = Lease(recovery!);
        Check(await store.RecordItemAccountingAsync(lease, "one", Cost, null, token) == BatchWriteResult.LeaseLost,
            "superseded accounting worker fenced");
        Check(await store.RecordItemAccountingAsync(resumed, "missing", Cost, null, token) == BatchWriteResult.Missing,
            "missing accounting item");
        Check(await store.RecordItemAccountingAsync(resumed, "two", 0, null, token) == BatchWriteResult.Conflict,
            "cannot bill pending item");
        var second = Item(job.Id, "two", 2);
        second.Outcome = BatchItemOutcome.Failed;
        Check(await store.RecordItemAsync(resumed, second, token) == BatchWriteResult.Applied, "reconcile missing row");
        Check(!await store.CheckpointAsync(resumed, new(BatchJobState.Completed, null,
            Settlement: BatchSettlementState.Settled, SettledAmount: 0, BilledAt: Created), token),
            "unknown success cost prevents settlement");
        var fills = await RaceAsync(_ => store.RecordItemAccountingAsync(resumed, "one", Cost, null, token));
        Check(fills.Count(r => r == BatchWriteResult.Applied) == 1 &&
            fills.Count(r => r == BatchWriteResult.AlreadyApplied) == 3, "concurrent cost fills apply once");
        Check(await store.RecordItemAccountingAsync(resumed, "one", Cost, 123, token) == BatchWriteResult.Conflict,
            "log identity already attached to another job");
        Check(await store.RecordItemAccountingAsync(resumed, "one", Cost, 456, token) == BatchWriteResult.Applied,
            "fill a missing log ID separately");
        Check(await store.RecordItemAccountingAsync(resumed, "one", Cost, null, token) == BatchWriteResult.AlreadyApplied,
            "a retry without a log ID preserves the original");
        Check(await store.RecordItemAccountingAsync(resumed, "one", Cost, 457, token) == BatchWriteResult.Conflict &&
            await store.RecordItemAccountingAsync(resumed, "one", Cost + 1, 456, token) == BatchWriteResult.Conflict,
            "cost and log identity are immutable");
        result.ResultDigest = Payload;
        Check(await store.RecordItemAsync(resumed, result, token) == BatchWriteResult.AlreadyApplied,
            "ingestion replay still matches after accounting");
        Check((await store.ListItemsAsync(owner, job.Id, 0, 1, token)).Single() is { Cost: Cost, RequestLogId: 456 },
            "persisted accounting evidence");
        Check(await store.CheckpointAsync(resumed, new(BatchJobState.Completed, null,
            Settlement: BatchSettlementState.Settled, SettledAmount: Cost, BilledAt: Created), token),
            "settlement uses filled cost and unchanged counts");
    }
}
