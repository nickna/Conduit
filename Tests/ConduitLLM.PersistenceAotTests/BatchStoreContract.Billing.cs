using System.Text.Json;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;
using Npgsql;

internal sealed partial class BatchStoreContract
{
    private async Task SeedBillingOwnersAsync()
    {
        await using var seed = source.CreateCommand("""
            INSERT INTO "VirtualKeyGroups" ("Id", "GroupName", "Balance", "LifetimeCreditsAdded", "LifetimeSpent", "CreatedAt", "UpdatedAt")
            SELECT id, 'billing-' || id, 100, 100, 0, now(), now() FROM unnest(ARRAY[9,10,11]) id;
            INSERT INTO "VirtualKeys" ("Id", "KeyName", "KeyHash", "VirtualKeyGroupId", "IsEnabled", "CreatedAt", "UpdatedAt")
            SELECT id, 'key-' || id, 'hash-' || id, CASE WHEN id = 71 THEN 10 ELSE 9 END, true, now(), now()
            FROM unnest(ARRAY[41,42,51,52,61,62,71,72,73,74]) id;
            """);
        await seed.ExecuteNonQueryAsync(token);
    }

    private async Task BillingAsync()
    {
        const string id = "charged";
        const decimal raw = 0.000000025m, rounded = 0.00000003m;
        var at = Created.AddHours(4);
        await FileAsync("bill-in", 71);
        await RejectAsync<InvalidOperationException>(() => AdmitAsync("wrong-group", "bill-in", 71));
        await store.CreateJobAsync(Job(id, "bill-in", 71, group: 10, trustCost: true),
            [Item(id, "a", 1), Item(id, "b", 2)], token);
        await BlockDeleteAsync("""DELETE FROM "VirtualKeys" WHERE "Id" = 71""", "FK_BatchBillingOwners_Key");
        var submit = await ClaimAsync();
        Check(await store.CheckpointAsync(submit, new(BatchJobState.Submitting, Created, ProviderInputFileId: "uploaded",
            Settlement: BatchSettlementState.Reserved, ReservedAmount: 1), token), "reserve charged job");
        Check(await store.CheckpointAsync(submit, new(BatchJobState.Finalizing, Created, ProviderJobId: "bill-remote"), token),
            "finalize charged job");
        await UpdateOneAsync("""UPDATE "VirtualKeys" SET "VirtualKeyGroupId" = 11, "IsEnabled" = false WHERE "Id" = 71""");
        await BlockDeleteAsync("""DELETE FROM "VirtualKeyGroups" WHERE "Id" = 10""", "FK_BatchBillingOwners_Group");
        var lease = await ClaimAsync();
        Check(await store.RecordBilledItemAsync(submit, "a", raw, at, token) == BatchWriteResult.LeaseLost,
            "billing checks the current fence");
        Check(await store.RecordBilledItemAsync(lease, "missing", raw, at, token) == BatchWriteResult.Missing &&
            await store.RecordBilledItemAsync(lease, "a", raw, at, token) == BatchWriteResult.Conflict,
            "only recorded outcomes can be billed");
        var success = Item(id, "a", 1);
        success.Outcome = BatchItemOutcome.Succeeded;
        success.UsageJson = JsonSerializer.Serialize(new BatchItemUsage(10, 3, 2, 1, 0.00000002m),
            BatchAccountingJsonContext.Default.BatchItemUsage);
        Check(await store.RecordItemAsync(lease, success, token) == BatchWriteResult.Applied, "persist billable usage");
        await RejectLogAttachmentAsync(lease, at);
        var writes = await RaceAsync(_ => store.RecordBilledItemAsync(lease, "a", raw, at, token));
        Check(writes.Count(x => x == BatchWriteResult.Applied) == 1 &&
            writes.Count(x => x == BatchWriteResult.AlreadyApplied) == 3, "one atomic request log under contention");
        Check(await store.RecordBilledItemAsync(lease, "a", 1, at, token) == BatchWriteResult.Conflict,
            "different charge cannot replace evidence");
        var failed = Item(id, "b", 2);
        failed.Outcome = BatchItemOutcome.Failed;
        Check(await store.RecordItemAsync(lease, failed, token) == BatchWriteResult.Applied, "persist failed outcome");
        Check(await store.CheckpointAsync(lease, new(BatchJobState.Expired, Created), token), "expired batch awaiting settlement");
        var retry = await ClaimAsync();
        Check(await store.RecordBilledItemAsync(retry, "a", rounded, at.AddDays(1), token) == BatchWriteResult.AlreadyApplied &&
            await store.RecordBilledItemAsync(retry, "b", 0, at.AddDays(1), token) == BatchWriteResult.Applied,
            "recovery reuses the first billing window even for zero cost");
        var settled = new BatchCheckpoint(BatchJobState.Expired, null, Settlement: BatchSettlementState.Settled,
            SettledAmount: rounded, BilledAt: at);
        await using (var receipt = source.CreateCommand("""
            INSERT INTO "VirtualKeyGroupTransactions" ("VirtualKeyGroupId", "TransactionType", "Amount", "BalanceAfter",
                "ReferenceType", "ReferenceId", "InitiatedBy", "IdempotencyKey", "BillingWindowStartUtc", "CreatedAt", "IsDeleted")
            VALUES (10, 2, 0.00000003, 99, 3, 'bill-charged', 'System', 'batch-job:bill-charged', @at, @at, false);
            UPDATE "BatchItems" SET "RequestLogId" = NULL WHERE "JobId" = 'charged'
            """))
        {
            receipt.Parameters.AddWithValue("at", at);
            await receipt.ExecuteNonQueryAsync(token);
            Check(!await store.CheckpointAsync(retry, settled, token), "a receipt alone cannot finalize missing request logs");
            receipt.CommandText = """
                UPDATE "BatchItems" i SET "RequestLogId" = r."Id" FROM "RequestLogs" r
                WHERE i."JobId" = 'charged' AND r."Metadata"->>'batch_id' = i."JobId"
                    AND r."Metadata"->>'custom_id' = i."CustomId"
                """;
            Check(await receipt.ExecuteNonQueryAsync(token) == 2, "restore both correlations");
        }
        Check(await store.CheckpointAsync(retry, settled, token), "settle exact logged sum");
        await using var evidence = source.CreateCommand("""
            SELECT count(*), sum(r."Cost"), bool_and(
                r."VirtualKeyId" = 71 AND r."BillingVirtualKeyGroupId" = 10 AND r."BilledAtUtc" = @at AND r."Timestamp" = @at
                AND r."ModelName" = 'alias' AND r."ProviderId" = 4 AND r."ModelProviderMappingId" = 3
                AND r."Metadata"->>'billing_request_id' = 'bill-charged' AND r."Metadata"->>'custom_id' = i."CustomId"
                AND r."Metadata"->>'spend_handled' = 'true' AND i."Cost" = r."Cost"
                AND CASE WHEN i."CustomId" = 'a' THEN
                    r."InputTokens" = 10 AND r."OutputTokens" = 3 AND r."CachedInputTokens" = 2 AND r."CachedWriteTokens" = 1
                    AND r."BillingMethod" = 1 AND r."ProviderReportedCostUsd" = 0.00000002 AND r."ProviderCostMarkupMultiplier" = 1.25
                    ELSE r."Cost" = 0 AND r."Metadata"->>'usage_missing' = 'true' END)
            FROM "RequestLogs" r LEFT JOIN "BatchItems" i ON i."RequestLogId" = r."Id"
            WHERE r."Metadata"->>'batch_id' = 'charged'
            """);
        evidence.Parameters.AddWithValue("at", at);
        await using (var reader = await evidence.ExecuteReaderAsync(token))
            Check(await reader.ReadAsync(token) && reader.GetInt64(0) == 2 && reader.GetDecimal(1) == rounded &&
                reader.GetBoolean(2), "pinned owner, usage, provider pricing, time, amount and correlation survive replay");
        await BlockDeleteAsync("""DELETE FROM "VirtualKeyGroups" WHERE "Id" = 10""", "FK_RequestLogs_BillingGroup");
        await ReleaseUnbilledOwnerAsync();
        await LegacyNonInvocationAsync();
        await BillingLimitsAsync();
    }

    private async Task LegacyNonInvocationAsync()
    {
        const string id = "legacy-no-invocation";
        await FileAsync("legacy-in", 74);
        await store.CreateJobAsync(Job(id, "legacy-in", 74), [Item(id, "row", 1)], token);
        await UpdateOneAsync("""
            UPDATE "BatchJobs" SET "PricingJson" = '{}', "AccountFingerprint" = NULL,
                "MaximumOutputTokens" = NULL, "DefaultOutputTokens" = NULL WHERE "Id" = 'legacy-no-invocation'
            """);
        Check(await store.CheckpointAsync(await ClaimAsync(), new(BatchJobState.Failed, null,
            Settlement: BatchSettlementState.NeedsReconciliation,
            ProgressJson: "{\"Resolution\":{\"Digest\":\"" + Payload + "\"}}"), token), "review historical non-invocation");
        var lease = Lease((await store.TryClaimReconciliationAsync(id, "operator", Duration, token))!);
        var item = Item(id, "row", 1);
        item.Outcome = BatchItemOutcome.Failed;
        Check(await store.RecordItemAsync(lease, item, token) == BatchWriteResult.Applied &&
            await store.RecordBilledItemAsync(lease, "row", 0, Created, token) == BatchWriteResult.Applied &&
            await store.CheckpointAsync(lease, new(BatchJobState.Failed, null, Settlement: BatchSettlementState.Settled,
                SettledAmount: 0, BilledAt: Created), token), "settle confirmed non-invocation without old pricing");
    }

    private async Task BillingLimitsAsync()
    {
        const string id = "limits";
        await FileAsync("limits-in", 73);
        await store.CreateJobAsync(Job(id, "limits-in", 73, trustCost: true),
            [Item(id, "max", 1), Item(id, "overflow", 2)], token);
        Check(await store.CheckpointAsync(await ClaimAsync(), new(BatchJobState.Expired, Created), token),
            "finalize amounts at the request log limits");
        var lease = await ClaimAsync();
        foreach (var (name, line, reported) in new[]
        {
            ("max", 1, BatchAmountLimits.MaxProviderEvidence),
            ("overflow", 2, BatchAmountLimits.MaxProviderEvidence + 0.000000005m)
        })
        {
            var item = Item(id, name, line);
            item.Outcome = BatchItemOutcome.Succeeded;
            item.UsageJson = JsonSerializer.Serialize(new BatchItemUsage(1, 1, ProviderReportedCost: reported),
                BatchAccountingJsonContext.Default.BatchItemUsage);
            Check(await store.RecordItemAsync(lease, item, token) == BatchWriteResult.Applied, "retain raw provider evidence");
        }
        Check(await store.RecordBilledItemAsync(lease, "max", BatchAmountLimits.MaxItem + 0.000000005m, Created, token)
            == BatchWriteResult.Conflict, "rounding past numeric(12,8) requires reconciliation");
        Check(await store.RecordBilledItemAsync(lease, "overflow", 1, Created, token) == BatchWriteResult.Conflict,
            "rounding provider evidence past numeric(18,8) requires reconciliation");
        Check(await store.RecordBilledItemAsync(lease, "max", BatchAmountLimits.MaxItem, Created, token) == BatchWriteResult.Applied,
            "both request log numeric maxima are representable");
        Check(await store.CheckpointAsync(lease, new(BatchJobState.Expired, null,
            Settlement: BatchSettlementState.NeedsReconciliation), token), "suspend unrepresentable evidence");
        var review = Lease((await store.TryClaimReconciliationAsync(id, "review", Duration, token))!);
        Check(await store.CheckpointAsync(review, new(BatchJobState.Expired, null,
            ProgressJson: "{\"Resolution\":{\"Digest\":\"" + Payload + "\"}}"), token), "pin approved resolution");
        var approved = Lease((await store.TryClaimReconciliationAsync(id, "review", Duration, token))!);
        Check(await store.RecordBilledItemAsync(approved, "overflow", 1, Created.AddHours(1), token) == BatchWriteResult.Applied,
            "operator-approved representable charge can retain oversized raw evidence");
        Check(await store.RecordBilledItemAsync(approved, "overflow", 1, Created.AddDays(2), token) == BatchWriteResult.AlreadyApplied,
            "approved correction replay is stable");
        await using var audit = source.CreateCommand("""
            SELECT r."BilledAtUtc" = @time AND r."Cost" = 1 AND r."ProviderReportedCostUsd" IS NULL
                AND r."ProviderCostMarkupMultiplier" = 1.25 AND r."Metadata"->>'resolution_digest' = @digest
                AND r."Metadata"->>'provider_evidence_overflow' = 'true'
                AND (i."UsageJson"->>'providerReportedCost')::numeric = 9999999999.999999995
            FROM "BatchItems" i JOIN "RequestLogs" r ON r."Id" = i."RequestLogId"
            WHERE i."JobId" = 'limits' AND i."CustomId" = 'overflow'
            """);
        audit.Parameters.AddWithValue("time", Created);
        audit.Parameters.AddWithValue("digest", Payload);
        Check(await audit.ExecuteScalarAsync(token) is true, "corrected log records approval, overflow and original billing time");
    }

    private async Task RejectLogAttachmentAsync(BatchLease lease, DateTime at)
    {
        await using var fault = source.CreateCommand("""
            ALTER TABLE "BatchItems" ADD CONSTRAINT reject_log CHECK ("JobId" <> 'charged' OR "RequestLogId" IS NULL)
            """);
        await fault.ExecuteNonQueryAsync(token);
        try
        {
            await store.RecordBilledItemAsync(lease, "a", 1, at.AddDays(-1), token);
            throw new InvalidOperationException("Expected the injected log attachment failure.");
        }
        catch (PostgresException e) when (e.ConstraintName == "reject_log") { }
        finally
        {
            fault.CommandText = """ALTER TABLE "BatchItems" DROP CONSTRAINT reject_log""";
            await fault.ExecuteNonQueryAsync(token);
        }
        Check((await store.GetJobAsync(71, lease.JobId, token))!.BilledAt == null, "failed log rolls back billing time");
    }

    private async Task ReleaseUnbilledOwnerAsync()
    {
        await FileAsync("release-in", 72);
        await store.CreateJobAsync(Job("release", "release-in", 72), [Item("release", "a", 1)], token);
        Check(await store.CheckpointAsync(await ClaimAsync(), new(BatchJobState.Cancelled, Created), token),
            "cancel without invocation");
        await BlockDeleteAsync("""DELETE FROM "VirtualKeys" WHERE "Id" = 72""", "FK_BatchBillingOwners_Key");
        var lease = await ClaimAsync();
        var cancelled = Item("release", "a", 1);
        cancelled.Outcome = BatchItemOutcome.Cancelled;
        Check(await store.RecordItemAsync(lease, cancelled, token) == BatchWriteResult.Applied &&
            await store.CheckpointAsync(lease, new(BatchJobState.Cancelled, null, Settlement: BatchSettlementState.Settled,
                SettledAmount: 0, BilledAt: Created), token), "release an unused reservation");
        await UpdateOneAsync("""DELETE FROM "VirtualKeys" WHERE "Id" = 72""");
    }

    private async Task BlockDeleteAsync(string sql, string constraint)
    {
        await using var cmd = source.CreateCommand(sql);
        try { await cmd.ExecuteNonQueryAsync(token); }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation && e.ConstraintName == constraint)
        {
            return;
        }
        throw new InvalidOperationException($"Expected deletion protection by {constraint}.");
    }
}
