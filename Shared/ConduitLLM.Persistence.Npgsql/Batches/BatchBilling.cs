using System.Text.Json;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Enums;
using ConduitLLM.Persistence.Interfaces;
using Npgsql;
using NpgsqlTypes;

namespace ConduitLLM.Persistence;

internal static class BatchBilling
{
    // Take the references in the admission transaction. FOR SHARE orders admission
    // against reassignment. The two independent FKs allow reassignment afterwards.
    internal static async Task ProtectOwnerAsync(NpgsqlConnection connection, BatchJob job, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO "BatchBillingOwners" ("JobId", "VirtualKeyId", "VirtualKeyGroupId")
            SELECT @job, "Id", "VirtualKeyGroupId" FROM "VirtualKeys"
            WHERE "Id" = @key AND "VirtualKeyGroupId" = @group FOR SHARE
            """, connection);
        cmd.Parameters.AddWithValue("job", job.Id);
        cmd.Parameters.AddWithValue("key", job.VirtualKeyId);
        cmd.Parameters.AddWithValue("group", job.VirtualKeyGroupId);
        if (await cmd.ExecuteNonQueryAsync(ct) != 1)
            throw new InvalidOperationException("The virtual key or billing group changed during batch admission.");
    }

    internal static async Task<BatchWriteResult> RecordAsync(NpgsqlConnection connection, BatchLease lease,
        string customId, decimal cost, DateTime billedAt, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(customId);
        ArgumentOutOfRangeException.ThrowIfNegative(cost);
        if (billedAt.Kind != DateTimeKind.Utc) throw new ArgumentException("Expected UTC.", nameof(billedAt));
        cost = decimal.Round(cost, 8, MidpointRounding.AwayFromZero);
        if (cost > BatchAmountLimits.MaxItem) return BatchWriteResult.Conflict;

        // Acquire the same row lock used by ingestion and settlement before reading
        // the item. A fresh statement snapshot sees any preceding writer's commit.
        await using var tx = await connection.BeginTransactionAsync(ct);
        await using var cmd = BatchOperations.Fenced(connection, lease,
            $"SELECT * FROM \"BatchJobs\" WHERE {BatchOperations.Fence} FOR UPDATE");
        BatchJob job;
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct)) return BatchWriteResult.LeaseLost;
            job = BatchRows.Job(reader);
        }

        cmd.Parameters.AddWithValue("custom", customId);
        cmd.Parameters.AddWithValue("cost", cost);
        cmd.Parameters.AddWithValue("key", job.VirtualKeyId);
        cmd.Parameters.AddWithValue("group", job.VirtualKeyGroupId);
        cmd.Parameters.AddWithValue("time", job.BilledAt ?? billedAt);
        cmd.Parameters.AddWithValue("billing", job.BillingRequestId);
        cmd.CommandText = $"""
            SELECT i.*, EXISTS (SELECT 1 FROM "BatchBillingOwners" o
                WHERE o."JobId" = @id AND o."VirtualKeyId" = @key AND o."VirtualKeyGroupId" = @group) AS protected,
                EXISTS (SELECT 1 FROM "BatchJobs" WHERE {BatchOperations.Fence}) AS live,
                EXISTS (SELECT 1 FROM "RequestLogs" r WHERE r."Id" = i."RequestLogId"
                    AND r."VirtualKeyId" = @key AND r."BillingVirtualKeyGroupId" = @group
                    AND r."Cost" = @cost AND r."BilledAtUtc" = @time
                    AND r."Metadata"->>'batch_id' = @id AND r."Metadata"->>'custom_id' = @custom
                    AND r."Metadata"->>'billing_request_id' = @billing) AS logged
            FROM "BatchItems" i WHERE i."JobId" = @id AND i."CustomId" = @custom
            """;
        BatchItem item;
        await using (var row = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await row.ReadAsync(ct)) return BatchWriteResult.Missing;
            if (!row.GetBoolean(row.GetOrdinal("live"))) return BatchWriteResult.LeaseLost;
            item = BatchRows.Item(row);
            if (item.Outcome == BatchItemOutcome.Pending || item.Cost != null && item.Cost != cost)
                return BatchWriteResult.Conflict;
            if (item.RequestLogId != null)
                return item.Cost == cost && row.GetBoolean(row.GetOrdinal("logged"))
                    ? BatchWriteResult.AlreadyApplied : BatchWriteResult.Conflict;
            if (job.Settlement == BatchSettlementState.Settled || !row.GetBoolean(row.GetOrdinal("protected")))
                return BatchWriteResult.Conflict;
        }

        if (!TryAddEvidence(cmd, job, item)) return BatchWriteResult.Conflict;
        // The batch ledger owns the debit. Write the log directly, without the
        // synchronous usage publisher. Keep only correlation and normalized evidence.
        // If a lock wait outlasts the lease the final update rolls everything back.
        cmd.CommandText = """
            WITH logged AS (
                INSERT INTO "RequestLogs" (
                    "VirtualKeyId", "BillingVirtualKeyGroupId", "ModelName", "ProviderId", "ProviderType",
                    "ModelProviderMappingId", "PromptCachingEligible", "PromptCachingPolicyApplied", "CachedReadSavings",
                    "CacheWritePremium", "RoutingAffinityUsed", "RoutingFailoverCount", "RequestType", "InputTokens",
                    "OutputTokens", "CachedInputTokens", "CachedWriteTokens", "Cost", "BillingMethod",
                    "ProviderReportedCostUsd", "ProviderCostMarkupMultiplier", "BilledAtUtc", "Timestamp",
                    "ResponseTimeMs", "RequestPath", "StatusCode", "Metadata")
                VALUES (@key, @group, @model, @provider, @type, @mapping, false, false, 0, 0, false, 0,
                    'batch', @input, @output, @cached, @write, @cost, @method, @reported, @markup, @time, @time,
                    0, '/v1/batches', @status, jsonb_build_object('batch_id', @id, 'custom_id', @custom,
                        'billing_request_id', @billing, 'virtual_key_group_id', @group, 'is_batch', true,
                        'spend_handled', true, 'usage_missing', @missing, 'outcome', @outcome, 'reasoning_tokens', @reasoning,
                        'resolution_digest', @resolution, 'provider_evidence_overflow', @overflow))
                RETURNING "Id"
            )
            UPDATE "BatchItems" SET "Cost" = @cost, "RequestLogId" = logged."Id" FROM logged
            WHERE "JobId" = @id AND "CustomId" = @custom AND "RequestLogId" IS NULL
            """;
        if (await cmd.ExecuteNonQueryAsync(ct) != 1) return BatchWriteResult.Conflict;
        cmd.CommandText = $"""
            UPDATE "BatchJobs" SET "BilledAt" = COALESCE("BilledAt", @time), "UpdatedAt" = clock_timestamp()
            WHERE {BatchOperations.Fence}
            """;
        if (await cmd.ExecuteNonQueryAsync(ct) != 1) return BatchWriteResult.LeaseLost;
        await tx.CommitAsync(ct);
        return BatchWriteResult.Applied;
    }

    private static bool TryAddEvidence(NpgsqlCommand cmd, BatchJob job, BatchItem item)
    {
        var usage = item.UsageJson == null ? null :
            JsonSerializer.Deserialize(item.UsageJson, BatchAccountingJsonContext.Default.BatchItemUsage);
        // A confirmed non-invocation has no provider cost to interpret. Historical
        // jobs can lack a usable pricing snapshot and still need a zero-cost log.
        decimal? reported = null, markup = null;
        if (usage != null)
        {
            var prices = JsonSerializer.Deserialize(job.PricingJson, BatchAccountingJsonContext.Default.BatchPricingSnapshot)
                ?? throw new InvalidDataException("Missing batch pricing.");
            if (prices.TrustProviderCost && usage.ProviderReportedCost is { } charge)
            {
                reported = charge;
                markup = prices.ProviderCostMarkup;
            }
        }
        var resolution = ResolutionDigest(job.ProgressJson);
        var costOverflow = reported is { } providerCost &&
            decimal.Round(providerCost, 8, MidpointRounding.AwayFromZero) > BatchAmountLimits.MaxProviderEvidence;
        var markupOverflow = markup is { } multiplier &&
            decimal.Round(multiplier, 8, MidpointRounding.AwayFromZero) > BatchAmountLimits.MaxProviderEvidence;
        // Only an approved, durably recorded operator decision may price a row
        // whose provider evidence cannot fit the request log. Retain the exact
        // values in the original item usage and job pricing snapshots.
        if ((costOverflow || markupOverflow) && resolution == null) return false;
        var method = reported.HasValue ? RequestBillingMethod.ProviderReportedCost : RequestBillingMethod.ModelCost;
        cmd.Parameters.AddWithValue("model", job.ModelAlias);
        cmd.Parameters.AddWithValue("provider", job.ProviderId);
        cmd.Parameters.AddWithValue("type", job.ProviderType.ToString());
        cmd.Parameters.AddWithValue("mapping", job.MappingId);
        cmd.Parameters.AddWithValue("input", usage?.InputTokens ?? 0);
        cmd.Parameters.AddWithValue("output", usage?.OutputTokens ?? 0);
        cmd.Parameters.AddWithValue("missing", usage == null);
        cmd.Parameters.AddWithValue("outcome", item.Outcome.ToString());
        cmd.Parameters.AddWithValue("method", (int)method);
        BatchOperations.Add(cmd, "cached", NpgsqlDbType.Integer, usage?.CachedInputTokens);
        BatchOperations.Add(cmd, "write", NpgsqlDbType.Integer, usage?.CacheWriteTokens);
        BatchOperations.Add(cmd, "reasoning", NpgsqlDbType.Integer, usage?.ReasoningTokens);
        cmd.Parameters.AddWithValue("overflow", costOverflow || markupOverflow);
        BatchOperations.Add(cmd, "resolution", NpgsqlDbType.Text, resolution);
        BatchOperations.Add(cmd, "reported", NpgsqlDbType.Numeric, costOverflow ? null : reported);
        BatchOperations.Add(cmd, "markup", NpgsqlDbType.Numeric, markupOverflow ? null : markup);
        BatchOperations.Add(cmd, "status", NpgsqlDbType.Integer, item.Outcome == BatchItemOutcome.Succeeded ? 200 : null);
        return true;
    }

    private static string? ResolutionDigest(string? progress)
    {
        if (progress == null) return null;
        using var json = JsonDocument.Parse(progress);
        if (json.RootElement.ValueKind != JsonValueKind.Object ||
            !json.RootElement.TryGetProperty("Resolution", out var plan) || plan.ValueKind != JsonValueKind.Object ||
            !plan.TryGetProperty("Digest", out var value) || value.ValueKind != JsonValueKind.String)
            return null;
        var digest = value.GetString();
        return digest is { Length: 64 } && digest.All(char.IsAsciiHexDigit) ? digest : null;
    }

    // Called with the job locked. Legacy accounting can lack per-row logs. Once
    // an actual batch receipt or a pinned log exists, require a matching log for
    // every outcome, including zero-cost rows, before releasing the billing owner.
    internal static async Task<bool> CanSettleAsync(NpgsqlConnection connection, BatchJob job, decimal total, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            SELECT count(*) = @count AND COALESCE(sum(i."Cost"), 0) = @total
                AND count(*) FILTER (WHERE i."Outcome" = 0 OR (i."Outcome" = 1 AND i."Cost" IS NULL)) = 0
                AND (
                    (count(r."BillingVirtualKeyGroupId") = 0 AND NOT EXISTS (
                        SELECT 1 FROM "VirtualKeyGroupTransactions" WHERE "IdempotencyKey" = @receipt))
                    OR count(*) FILTER (WHERE r."Id" IS NOT NULL AND r."Cost" = i."Cost"
                        AND r."VirtualKeyId" = @key AND r."BillingVirtualKeyGroupId" = @group
                        AND r."BilledAtUtc" = @time AND r."Metadata"->>'batch_id' = @id
                        AND r."Metadata"->>'custom_id' = i."CustomId"
                        AND r."Metadata"->>'billing_request_id' = @billing) = @count)
            FROM "BatchItems" i LEFT JOIN "RequestLogs" r ON r."Id" = i."RequestLogId"
            WHERE i."JobId" = @id
            """, connection);
        cmd.Parameters.AddWithValue("id", job.Id);
        cmd.Parameters.AddWithValue("count", job.TotalCount);
        cmd.Parameters.AddWithValue("total", total);
        cmd.Parameters.AddWithValue("key", job.VirtualKeyId);
        cmd.Parameters.AddWithValue("group", job.VirtualKeyGroupId);
        cmd.Parameters.AddWithValue("billing", job.BillingRequestId);
        cmd.Parameters.AddWithValue("receipt", "batch-job:" + job.BillingRequestId);
        BatchOperations.Add(cmd, "time", NpgsqlDbType.TimestampTz, job.BilledAt);
        return await cmd.ExecuteScalarAsync(ct) is true;
    }
}
