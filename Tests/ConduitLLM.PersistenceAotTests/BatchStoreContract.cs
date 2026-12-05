using System.Text.Json;

using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;
using Npgsql;

// Linked into the managed PostgreSQL suite and compiled directly into the native probe.
// Use database time for expiry boundaries so these tests do not depend on client clock skew.
internal sealed partial class BatchStoreContract(IBatchRuntimeStore store, NpgsqlDataSource source, CancellationToken token)
{
    private const int Owner = 41, Other = 42;
    private const decimal Cost = 0.01234567m;
    private const string Fingerprint = "0123456789abcdef0123456789ABCDEF0123456789abcdef0123456789ABCDEF";
    private static readonly DateTime Created = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Duration = TimeSpan.FromMinutes(5);

    internal async Task RunAsync()
    {
        await SeedBillingOwnersAsync();
        await AdmissionAsync();
        var lease = await ClaimsAsync();
        await FinalizeAsync(lease);
        await PaginationAndCancellationAsync();
        await BillingAsync();
        await ExecutionAsync();
        await QuotasAsync();
        await OrphansAsync();
        await LegacyRouteAsync();
    }

    private async Task AdmissionAsync()
    {
        await FileAsync("input");
        await FileAsync("foreign", Other);
        await FileAsync("output", purpose: BatchFilePurpose.Output);
        await FileAsync("error", purpose: BatchFilePurpose.Error);
        await FileAsync("foreign-output", Other, BatchFilePurpose.Output);
        var file = await store.GetFileAsync(Owner, "input", token);
        Check(file is { Purpose: BatchFilePurpose.Input, ObjectKey: "private/input", FileName: "input.jsonl",
            SizeBytes: 123, DeletedAt: null } && file.CreatedAt == Created, "file metadata");
        Check(await store.GetFileAsync(Other, "input", token) is null, "foreign file read");
        Check(!await store.TryDeleteFileAsync(Other, "input", token), "foreign file deletion");
        await RejectAsync<InvalidOperationException>(() => AdmitAsync("bad-owner", "foreign"));
        await RejectAsync<InvalidOperationException>(() => AdmitAsync("missing", "unknown"));
        await RejectAsync<InvalidOperationException>(() => AdmitAsync("wrong-purpose", "output"));
        await RejectAsync<ArgumentException>(() => store.CreateJobAsync(Job("duplicate", "input"),
            [Item("duplicate", "a", 1), Item("duplicate", "a", 2)], token));
        await RejectAsync<ArgumentException>(() => store.CreateJobAsync(Job("duplicate", "input"),
            [Item("duplicate", "a", 1), Item("duplicate", "b", 1)], token));
        await RejectPartialManifestAsync();
        foreach (var invalid in new[]
        {
            Job("invalid", "input", fingerprint: null, maximum: null, fallback: null),
            Job("invalid", "input", fingerprint: null),
            Job("invalid", "input", fingerprint: Fingerprint[..63]),
            Job("invalid", "input", fingerprint: new string('g', 64)),
            Job("invalid", "input", maximum: null),
            Job("invalid", "input", fallback: null),
            Job("invalid", "input", maximum: 0),
            Job("invalid", "input", fallback: 0),
            Job("invalid", "input", maximum: 511)
        })
            await RejectAsync<ArgumentException>(() => store.CreateJobAsync(invalid, [Item("invalid", "a", 1)], token));
        Check((await store.ListJobsAsync(Owner, null, 10, token)).Count == 0, "rejected admissions leave no jobs");

        await AdmitAsync("batch", "input");
        Check(await store.GetJobAsync(Other, "batch", token) is null, "foreign job read");
        Check((await store.ListItemsAsync(Other, "batch", 0, 10, token)).Count == 0, "foreign manifest read");
        Check(!await store.RequestCancellationAsync(Other, "batch", token), "foreign cancellation");
        var job = await ReadAsync();
        Check(job is { State: BatchJobState.Ready, TotalCount: 2, CompletedCount: 0, FailedCount: 0,
            CancellationRequestedAt: null, LeaseToken: null, NextActionAt: not null }, "atomic ready admission");
        Check(!await store.TryDeleteFileAsync(Owner, "input", token), "live input retained");
        await UpdateOneAsync("""UPDATE "BatchFiles" SET "ExpiresAt" = now() - interval '1 day' WHERE "Id" = 'input'""");
        Check(await store.GetFileAsync(Owner, "input", token) is null, "expired input hidden");
        Check(!await store.TryDeleteFileAsync(Owner, "input", token), "active job pins expired input");
        Check(!await store.IsObjectDeletedAsync("private/input", token), "expiry alone cannot authorize object deletion");
        Check((await store.ListExpiredFilesAsync(10, token)).Count == 0, "pinned input excluded from cleanup");
        Check((await store.TombstoneOrphansAsync(["private/input"], token)).Count == 0, "cleanup cannot orphan a pinned file");
        await FileAsync("expired-free");
        await UpdateOneAsync("""UPDATE "BatchFiles" SET "ExpiresAt" = now() - interval '1 hour' WHERE "Id" = 'expired-free'""");
        Check((await store.ListExpiredFilesAsync(1, token)).Single().Id == "expired-free", "pinned older file never starves cleanup");
        Check(await store.TryDeleteFileAsync(Owner, "expired-free", token), "remove unpinned expired file");
        await RejectAsync<InvalidOperationException>(() => AdmitAsync("expired", "input"));
    }

    private async Task RejectPartialManifestAsync()
    {
        // Fail inside PostgreSQL after admission validation, when the parent job has been inserted.
        await using var fault = source.CreateCommand("""
            ALTER TABLE "BatchItems" ADD CONSTRAINT reject_probe_line CHECK ("CustomId" <> 'reject-me')
            """);
        await fault.ExecuteNonQueryAsync(token);
        try
        {
            await store.CreateJobAsync(Job("rollback", "input"),
                [Item("rollback", "first", 1), Item("rollback", "reject-me", 2)], token);
            throw new InvalidOperationException("Expected the manifest constraint to reject the second row.");
        }
        catch (Exception ex) when (ex.GetBaseException() is PostgresException
            { SqlState: PostgresErrorCodes.CheckViolation, ConstraintName: "reject_probe_line" }) { }
        finally
        {
            fault.CommandText = """ALTER TABLE "BatchItems" DROP CONSTRAINT reject_probe_line""";
            await fault.ExecuteNonQueryAsync(token);
        }
    }

    private async Task<BatchLease> ClaimsAsync()
    {
        var contenders = await RaceAsync(i => store.TryClaimAsync($"worker-{i}", Duration, token));
        var winner = contenders.OfType<BatchJob>().Single();
        var original = Lease(winner);
        Check(winner.Id == "batch" && winner.LeaseOwner is not null, "one due claim");
        Check(winner is { AccountFingerprint: Fingerprint, MaximumOutputTokens: 4096, DefaultOutputTokens: 512 },
            "worker receives admitted route snapshot");
        Check(await store.RenewAsync(original, Duration + Duration, token), "live renewal");
        Check((await ReadAsync()).LeaseExpiresAt > winner.LeaseExpiresAt, "renewal extends deadline");
        Check((await store.GetLeasedFileAsync(original, "input", token))?.ObjectKey == "private/input",
            "live worker can read its retained input after public expiry");
        Check(await store.GetLeasedFileAsync(original, "output", token) is null, "unattached same-owner file hidden");
        Check(await store.GetLeasedFileAsync(original, "foreign", token) is null, "foreign file hidden from worker");
        await ExpireDuringRenewalAsync(original);
        Check(await store.GetLeasedFileAsync(original, "input", token) is null, "expired lease cannot read pinned input");
        var submit = new BatchCheckpoint(BatchJobState.Submitting, DateTime.UtcNow.AddDays(1),
            ProviderInputFileId: "up-input", Settlement: BatchSettlementState.Reserved, ReservedAmount: 1.25m);
        Check(!await store.RenewAsync(original, Duration, token), "expired renewal before reclaim");
        Check(!await store.CheckpointAsync(original, submit, token), "expired checkpoint before reclaim");
        var reclaimed = await ClaimAsync(winner.LeaseOwner!);
        Check(reclaimed.Token != original.Token, "same worker receives a fresh fence");
        Check(await store.GetLeasedFileAsync(original, "input", token) is null, "superseded lease cannot read retained input");
        Check(!await store.RenewAsync(original, Duration, token), "stale renewal after reclaim");
        Check(!await store.CheckpointAsync(original, submit, token), "stale checkpoint after reclaim");
        Check(!await store.CheckpointAsync(reclaimed, new(BatchJobState.Completed, null), token),
            "illegal ready-to-completed transition");
        var submissions = await RaceAsync(_ => store.CheckpointAsync(reclaimed, submit, token));
        Check(submissions.Count(x => x) == 1, "only one worker receives permission to submit");
        Check(await store.TryClaimAsync("early", Duration, token) is null, "submitter retains its lease");
        await ExpireLeaseAsync();

        var recovery = await ReconcileSubmissionAsync();
        var transitions = await RaceAsync(i => store.CheckpointAsync(recovery,
            new(BatchJobState.Polling, Created, ProviderJobId: $"up-job-{i}"), token));
        var index = Enumerable.Range(0, transitions.Length).Single(i => transitions[i]);
        var polling = await ReadAsync();
        Check(polling.State == BatchJobState.Polling && polling.ProviderJobId == $"up-job-{index}" &&
            polling.ProviderInputFileId == "up-input" && polling.LeaseOwner is null &&
            polling.LeaseToken is null && polling.LeaseExpiresAt is null, "only winning checkpoint persisted");
        Check((await store.ListReconciliationAsync(10, token)).Count == 0, "recovered job leaves reconciliation");
        var poll = await ClaimAsync();
        Check(await store.CheckpointAsync(poll, new(BatchJobState.Finalizing, Created,
            ProviderOutputFileId: "up-output", ProviderErrorFileId: "up-error", BilledAt: Created.AddTicks(7)), token), "begin finalization");
        var stale = await ClaimAsync();
        await ExpireLeaseAsync();
        var live = await ClaimAsync();
        Check(await store.RecordItemAsync(stale, Success(), token) == BatchWriteResult.LeaseLost, "stale item rejected");
        return live;
    }

    private async Task<BatchLease> ReconcileSubmissionAsync()
    {
        // A remote create may have succeeded even though no provider ID was committed.
        var uncertain = await ClaimAsync();
        Check(await store.CheckpointAsync(uncertain, new(BatchJobState.NeedsReconciliation, null), token),
            "suspend uncertain submission");
        var suspended = (await store.ListReconciliationAsync(10, token)).Single();
        Check(suspended is { Id: "batch", State: BatchJobState.NeedsReconciliation, NextActionAt: null, ProviderJobId: null },
            "uncertain submission visible for manual recovery");
        Check(await store.TryClaimAsync("scheduler", Duration, token) is null, "no automated resubmission");
        Check(!await store.TryDeleteFileAsync(Owner, "input", token), "reconciliation pins input");
        var claimed = await store.TryClaimReconciliationAsync("batch", "operator", Duration, token);
        var recovery = Lease(claimed ?? throw new InvalidOperationException("Expected manual claim."));
        Check(await store.TryClaimReconciliationAsync("batch", "other-operator", Duration, token) is null,
            "manual claim is exclusive");
        Check(!await store.CheckpointAsync(recovery, new(BatchJobState.Submitting, Created), token),
            "uncertain submission cannot be resubmitted");
        Check(!await store.CheckpointAsync(recovery, new(BatchJobState.Polling, Created), token),
            "recovery requires confirmed upstream ID");
        return recovery;
    }

    private async Task FinalizeAsync(BatchLease lease)
    {
        Check(await store.RecordItemAsync(lease, Success("missing"), token) == BatchWriteResult.Missing, "unknown item");
        var writes = await RaceAsync(_ => store.RecordItemAsync(lease, Success(), token));
        Check(writes.Count(r => r == BatchWriteResult.Applied) == 1 &&
            writes.Count(r => r == BatchWriteResult.AlreadyApplied) == writes.Length - 1, "one accounting write under contention");
        Check(await store.RecordItemAsync(lease, Success(cost: Cost + 1), token) == BatchWriteResult.Conflict,
            "conflicting replay cannot replace cost");
        var failure = Item("batch", "b", 2);
        failure.Outcome = BatchItemOutcome.Failed;
        failure.RequestLogId = 123;
        Check(await store.RecordItemAsync(lease, failure, token) == BatchWriteResult.Conflict, "log identity cannot be reused");
        failure.RequestLogId = null;
        Check(await store.RecordItemAsync(lease, failure, token) == BatchWriteResult.Applied, "failure recorded");
        await ExpireLeaseAsync();
        var resumed = await ClaimAsync();
        Check(await store.RecordItemAsync(resumed, Success(), token) == BatchWriteResult.AlreadyApplied,
            "replay after ownership transfer");
        var first = (await store.ListItemsAsync(Owner, "batch", 0, 1, token)).Single();
        var second = (await store.ListItemsAsync(Owner, "batch", first.LineNumber, 1, token)).Single();
        Check(first is { CustomId: "A", LineNumber: 1, Outcome: BatchItemOutcome.Succeeded, Cost: Cost, RequestLogId: 123 }
            && JsonNumber(first.UsageJson!, "inputTokens") == 7, "original item accounting preserved");
        Check(second is { CustomId: "b", LineNumber: 2, Outcome: BatchItemOutcome.Failed }, "line cursor");
        await using (var count = source.CreateCommand("""
            SELECT count(*), sum("Cost"), count("RequestLogId") FROM "BatchItems" WHERE "JobId" = 'batch'
            """))
        await using (var rows = await count.ExecuteReaderAsync(token))
            Check(await rows.ReadAsync(token) && rows.GetInt64(0) == 2 && rows.GetDecimal(1) == Cost && rows.GetInt64(2) == 1,
                "database holds exactly one charge and one request log identity");

        var complete = new BatchCheckpoint(BatchJobState.Completed, null, OutputFileId: "output", ErrorFileId: "error",
            Settlement: BatchSettlementState.Settled, SettledAmount: Cost, BilledAt: Created.AddTicks(7));
        Check(!await store.CheckpointAsync(resumed, complete with { SettledAmount = Cost + 0.00000001m }, token),
            "settlement must match the exact sum of item costs");
        Check(!await store.CheckpointAsync(resumed, complete with { OutputFileId = "foreign-output" }, token),
            "foreign output rejected");
        Check(!await store.CheckpointAsync(resumed, complete with { OutputFileId = "error" }, token),
            "wrong output purpose rejected");
        Check(await store.CheckpointAsync(resumed, complete with { NextActionAt = Created }, token),
            "settled job can schedule upstream cleanup");
        Check(!await store.CheckpointAsync(resumed, complete with { SettledAmount = 1m }, token), "settlement replay fenced");
        var cleanup = await ClaimAsync();
        Check(!await store.CheckpointAsync(cleanup, complete with { SettledAmount = 1m }, token),
            "cleanup cannot replace committed settlement");
        Check(await store.CheckpointAsync(cleanup, new(BatchJobState.Completed, null), token),
            "cleanup can finish without repeating billing evidence");
        var job = await ReadAsync();
        Check(job is { State: BatchJobState.Completed, Settlement: BatchSettlementState.Settled,
            ReservedAmount: 1.25m, SettledAmount: Cost, CompletedCount: 1, FailedCount: 1, TotalCount: 2,
            CompletedAt: not null, NextActionAt: null, LeaseToken: null, OutputFileId: "output", ErrorFileId: "error",
            ProviderInputFileId: "up-input", ProviderJobId: not null, ProviderOutputFileId: "up-output",
            ProviderErrorFileId: "up-error" } && job.BilledAt == Created, "durable terminal counts, files and settlement");
        Check(job is { VirtualKeyId: Owner, VirtualKeyGroupId: 9, MappingId: 3, ProviderId: 4,
            ProviderType: ProviderType.OpenAI, ProviderAccountGroup: 2, ProviderKeyCredentialId: 5,
            AccountFingerprint: Fingerprint, MaximumOutputTokens: 4096, DefaultOutputTokens: 512,
            ModelAlias: "alias", ProviderModel: "up-model", Endpoint: "/v1/chat/completions", CompletionWindow: "24h",
            BillingRequestId: "bill-batch" } && JsonNumber(job.PricingJson, "multiplier") == 0.5m, "immutable route and pricing");
        Check(await store.TryClaimAsync("terminal", Duration, token) is null, "terminal job unscheduled");
        Check((await store.ListExpiredFilesAsync(1, token)).Single().Id == "input", "settled input eligible for cleanup");
        Check(await store.TryDeleteFileAsync(Owner, "input", token), "delete expired input");
        Check(!await store.TryDeleteFileAsync(Owner, "input", token), "no second cleanup");
        Check(await store.IsObjectDeletedAsync("private/input", token), "storage cleanup can retry after a crash");
        Check(!await store.IsObjectDeletedAsync("private/unknown", token), "unregistered uploads have no tombstone");
        Check((await store.ListExpiredFilesAsync(10, token)).Count == 0, "tombstone excluded from cleanup");
        Check((await ReadAsync()).InputFileId == "input", "history survives cleanup");
    }

    private async Task PaginationAndCancellationAsync()
    {
        await FileAsync("new");
        await FileAsync("remove");
        Check(await store.TryDeleteFileAsync(Owner, "remove", token), "unreferenced live deletion");
        Check(await store.GetFileAsync(Owner, "remove", token) is null, "tombstone hidden");
        await RejectAsync<InvalidOperationException>(() => AdmitAsync("removed", "remove"));
        var files = await store.ListFilesAsync(Owner, null, 2, token);
        Check(files.Select(f => f.Id).SequenceEqual(["output", "new"]), "file ordering and owner isolation");
        var next = await store.ListFilesAsync(Owner, new(files[1].CreatedAt, files[1].Id), 10, token);
        Check(next.Single().Id == "error", "file cursor skips expired and deleted rows");
        await FilteredPagesAsync();
        Check(await TryAdmitAsync("second", "new", Owner, 1), "settled jobs release outstanding capacity");
        var submitter = await ClaimAsync();
        Check(await store.CheckpointAsync(submitter, new(BatchJobState.Submitting, Created, ProviderInputFileId: "up-second-input",
            Settlement: BatchSettlementState.Reserved, ReservedAmount: 1m), token), "normal submission");
        var later = DateTime.UtcNow.AddDays(1);
        Check(await store.CheckpointAsync(submitter, new(BatchJobState.Polling, later,
            ProviderJobId: "up-second"), token), "normal polling");
        Check(await store.TryClaimAsync("early", Duration, token) is null, "future work cannot be claimed");
        await AdmitAsync("other-job", "foreign", Other);
        var head = (await store.ListJobsAsync(Owner, null, 1, token)).Single();
        Check(head is { Id: "second", AccountFingerprint: Fingerprint, MaximumOutputTokens: 4096, DefaultOutputTokens: 512 },
            "job tie-break order and admitted route");
        Check((await store.ListJobsAsync(Owner, new(head.CreatedAt, head.Id), 10, token)).Single().Id == "batch",
            "job cursor isolates owner");
        Check(await store.RequestCancellationAsync(Owner, "second", token), "owner cancellation accepted");
        var cancelled = await store.GetJobAsync(Owner, "second", token);
        Check(cancelled?.CancellationRequestedAt is not null && cancelled.NextActionAt < later.AddHours(-1),
            "cancellation intent wakes deferred work");
        Check((await store.GetJobAsync(Other, "other-job", token))?.CancellationRequestedAt is null, "unrelated job unaffected");
        var beforeSubmit = await ClaimAsync();
        Check(beforeSubmit.JobId == "other-job", "oldest due job claimed first");
        Check(await store.RequestCancellationAsync(Other, "other-job", token), "cancel while claimed");
        Check(!await store.CheckpointAsync(beforeSubmit, new(BatchJobState.Submitting, Created,
            ProviderInputFileId: "unused", Settlement: BatchSettlementState.Reserved, ReservedAmount: 1m), token),
            "cancellation wins before submission");
        Check(await store.CheckpointAsync(beforeSubmit, new(BatchJobState.Cancelled, Created), token),
            "terminal outcome can precede settlement");
        Check(!await TryAdmitAsync("unsettled", "foreign", Other, 1), "unsettled terminal job still occupies capacity");
        var settle = await ClaimAsync();
        foreach (var item in await store.ListItemsAsync(Other, "other-job", 0, 10, token))
        {
            item.Outcome = BatchItemOutcome.Cancelled;
            Check(await store.RecordItemAsync(settle, item, token) == BatchWriteResult.Applied, "cancel unprocessed line");
        }
        Check(await store.CheckpointAsync(settle, new(BatchJobState.Cancelled, null,
            Settlement: BatchSettlementState.Settled, SettledAmount: 0, BilledAt: Created), token), "zero-cost settlement");
        var poll = await ClaimAsync();
        Check(poll.JobId == "second", "cancelled remote work remains due");
        Check(await store.CheckpointAsync(poll, new(BatchJobState.Polling, later), token), "save concurrent poll");
        Check(await store.CheckpointAsync(await ClaimAsync(), new(BatchJobState.Polling, later, CancellationObserved: true), token),
            "only an acknowledged cancellation can defer polling");
        Check(await store.TryClaimAsync("early", Duration, token) is null, "acknowledged cancellation respects poll interval");
    }

    private Task FileAsync(string id, int owner = Owner, BatchFilePurpose purpose = BatchFilePurpose.Input) =>
        store.CreateFileAsync(File(id, owner, purpose), token);

    private static BatchJob Job(string id, string input, int owner = Owner,
        string? fingerprint = Fingerprint, int? maximum = 4096, int? fallback = 512,
        string? key = null, string? payload = null, int provider = 4, int group = 9, bool trustCost = false) => new()
    {
        Id = id, VirtualKeyId = owner, VirtualKeyGroupId = group, InputFileId = input,
        ModelAlias = "alias", MappingId = 3, ProviderId = provider, ProviderType = ProviderType.OpenAI,
        IdempotencyKeyHash = key, PayloadHash = payload,
        MetadataJson = key == null ? null : """{"admitted":1}""",
        ProgressJson = key == null ? null : """{"step":0}""",
        ProviderAccountGroup = 2, ProviderKeyCredentialId = 5, ProviderModel = "up-model",
        AccountFingerprint = fingerprint, MaximumOutputTokens = maximum, DefaultOutputTokens = fallback,
        Endpoint = "/v1/chat/completions", CompletionWindow = "24h",
        PricingJson = JsonSerializer.Serialize(new BatchPricingSnapshot(1m, 2m, 0.5m,
            TrustProviderCost: trustCost, ProviderCostMarkup: trustCost ? 1.25m : 1m), BatchAccountingJsonContext.Default.BatchPricingSnapshot),
        BillingRequestId = $"bill-{id}", CreatedAt = Created
    };

    private Task AdmitAsync(string id, string input, int owner = Owner) =>
        store.CreateJobAsync(Job(id, input, owner), [Item(id, "A", 1), Item(id, "b", 2)], token);

    private static BatchItem Item(string job, string id, int line) => new() { JobId = job, CustomId = id, LineNumber = line };

    private static BatchItem Success(string id = "A", decimal cost = Cost) => new()
    {
        JobId = "batch", CustomId = id, LineNumber = 1, Outcome = BatchItemOutcome.Succeeded,
        Cost = cost, RequestLogId = 123,
        UsageJson = JsonSerializer.Serialize(new BatchItemUsage(7, 3), BatchAccountingJsonContext.Default.BatchItemUsage)
    };

    private async Task<BatchJob> ReadAsync() =>
        await store.GetJobAsync(Owner, "batch", token) ?? throw new InvalidOperationException("Lost batch.");

    private static BatchLease Lease(BatchJob job) =>
        new(job.Id, job.LeaseToken ?? throw new InvalidOperationException("Missing lease token."));

    private async Task<BatchLease> ClaimAsync(string worker = "worker") =>
        Lease(await store.TryClaimAsync(worker, Duration, token) ?? throw new InvalidOperationException("Expected due batch."));

    private async Task ExpireDuringRenewalAsync(BatchLease lease)
    {
        await using var connection = await source.OpenConnectionAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE "BatchJobs" SET "LeaseExpiresAt" = clock_timestamp() + interval '3 seconds' WHERE "Id" = 'batch'
            """;
        Check(await command.ExecuteNonQueryAsync(token) == 1, "shorten lease for blocked renewal");
        await using var gate = await connection.BeginTransactionAsync(token);
        command.Transaction = gate;
        command.CommandText = """SELECT 1 FROM "BatchJobs" WHERE "Id" = 'batch' FOR UPDATE""";
        await command.ExecuteScalarAsync(token);
        var renewal = store.RenewAsync(lease, Duration, token);
        bool renewed;
        try
        {
            // Observe the waiter while the lease is still live. Release the unchanged
            // row only after PostgreSQL itself reports that the deadline has passed.
            command.CommandText = """
                SELECT CASE WHEN "LeaseExpiresAt" <= clock_timestamp() THEN 'expired'
                            WHEN EXISTS (SELECT 1 FROM pg_locks l WHERE NOT l.granted
                                AND pg_backend_pid() = ANY(pg_blocking_pids(l.pid))) THEN 'blocked'
                            ELSE 'waiting' END
                FROM "BatchJobs" WHERE "Id" = 'batch'
                """;
            while (true)
            {
                var state = (string?)await command.ExecuteScalarAsync(token);
                if (state == "blocked") break;
                Check(state == "waiting", "renewal waited on the row lock before expiry");
                await Task.Delay(25, token);
            }
            command.CommandText = """
                SELECT pg_sleep(GREATEST(0, EXTRACT(epoch FROM "LeaseExpiresAt" - clock_timestamp()))::double precision + 0.01)
                FROM "BatchJobs" WHERE "Id" = 'batch'
                """;
            await command.ExecuteNonQueryAsync(token);
        }
        finally
        {
            await gate.RollbackAsync(CancellationToken.None);
            renewed = await renewal;
        }
        Check(!renewed, "renewal cannot revive a lease that expired while waiting for a lock");
    }

    private Task ExpireLeaseAsync() =>
        UpdateOneAsync("""UPDATE "BatchJobs" SET "LeaseExpiresAt" = now() - interval '1 minute' WHERE "Id" = 'batch'""");

    private async Task UpdateOneAsync(string sql)
    {
        await using var command = source.CreateCommand(sql);
        Check(await command.ExecuteNonQueryAsync(token) == 1, "update exactly one fixture row");
    }

    private async Task<T[]> RaceAsync<T>(Func<int, Task<T>> action, bool files = false, bool throttle = false)
    {
        // A task barrier alone can pass with entirely serial database traffic. Hold the
        // isolated fixture table until at least two different backends are waiting for it.
        await using var connection = await source.OpenConnectionAsync(token);
        await using var gate = await connection.BeginTransactionAsync(token);
        await using var command = connection.CreateCommand();
        command.Transaction = gate;
        command.CommandText = throttle ? """LOCK TABLE "BatchProviderThrottles" IN ACCESS EXCLUSIVE MODE"""
            : files ? """LOCK TABLE "BatchFiles" IN ACCESS EXCLUSIVE MODE"""
            : """LOCK TABLE "BatchJobs" IN ACCESS EXCLUSIVE MODE""";
        await command.ExecuteNonQueryAsync(token);
        // Admission serializes on an owner lock before touching the table. Count
        // indirect waiters as well as the first session blocked on our table lock.
        command.CommandText = """
            WITH RECURSIVE blocked(pid) AS (
                SELECT pg_backend_pid()
                UNION
                SELECT l.pid FROM pg_locks l JOIN blocked b ON b.pid = ANY(pg_blocking_pids(l.pid))
                WHERE NOT l.granted
            )
            SELECT count(*) FROM blocked WHERE pid <> pg_backend_pid()
            """;
        var contenders = Task.WhenAll(Enumerable.Range(0, 4).Select(action));
        try
        {
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
            wait.CancelAfter(TimeSpan.FromSeconds(10));
            while ((long)(await command.ExecuteScalarAsync(wait.Token))! < 2)
            {
                if (contenders.IsCompleted)
                {
                    await contenders;
                    throw new InvalidOperationException("Expected competing PostgreSQL sessions.");
                }
                await Task.Delay(10, wait.Token);
            }
        }
        finally
        {
            await gate.RollbackAsync(CancellationToken.None);
            await contenders;
        }
        return await contenders;
    }

    private static decimal JsonNumber(string json, string name)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty(name).GetDecimal();
    }

    private static async Task RejectAsync<T>(Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected rejection with {typeof(T).Name}.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException($"Batch contract failed at {message}.");
    }
}
