using System.Text.Json;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Persistence.Interfaces;
using Npgsql;
using NpgsqlTypes;

namespace ConduitLLM.Persistence;

// Shared by the EF and typed adapters. PostgreSQL owns the clock, row locks and
// fencing checks so both runtimes can safely work the same queue during rollout.
internal static class BatchOperations
{
    internal static int PageSize(int limit) => limit is >= 1 and <= 1000
        ? limit : throw new ArgumentOutOfRangeException(nameof(limit));

    // OpenAI Files allows 10,000 results. The extra row determines has_more.
    internal static int FilePageSize(int limit) => limit is >= 1 and <= 10_001
        ? limit : throw new ArgumentOutOfRangeException(nameof(limit));

    private static bool IsDigest(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigit);

    internal static void ValidateAdmission(BatchJob job, IReadOnlyList<BatchItem> items)
    {
        if (job.IdempotencyKeyHash != null && (!IsDigest(job.IdempotencyKeyHash) || job.PayloadHash == null) ||
            job.PayloadHash != null && !IsDigest(job.PayloadHash))
            throw new ArgumentException("Expected a SHA-256 payload hash for keyed submissions.", nameof(job));
        if (!IsDigest(job.AccountFingerprint) ||
            job.MaximumOutputTokens is not > 0 || job.DefaultOutputTokens is not > 0 ||
            job.DefaultOutputTokens > job.MaximumOutputTokens)
            throw new ArgumentException("A new batch requires a SHA-256 account fingerprint and valid output token limits.", nameof(job));
        var pricing = JsonSerializer.Deserialize(job.PricingJson, BatchAccountingJsonContext.Default.BatchPricingSnapshot);
        if (pricing is null || pricing.InputPerMillion < 0 || pricing.OutputPerMillion < 0 ||
            pricing.Multiplier is < 0 or > 1 || pricing.CachedInputPerMillion < 0 ||
            pricing.CacheWritePerMillion < 0 || pricing.ProviderCostMarkup < 0)
            throw new ArgumentException("Invalid batch pricing snapshot.", nameof(job));
        if (job.State != BatchJobState.Ready || job.Settlement != BatchSettlementState.Pending ||
            job.LeaseToken != null || job.LeaseOwner != null || job.LeaseExpiresAt != null ||
            job.CompletedAt != null || job.CancellationRequestedAt != null || job.BilledAt != null ||
            job.SettledAmount != null || job.ReservedAmount != 0 || job.CompletedCount != 0 || job.FailedCount != 0 ||
            job.OutputFileId != null || job.ErrorFileId != null || job.ProviderJobId != null ||
            job.ProviderInputFileId != null || job.ProviderOutputFileId != null || job.ProviderErrorFileId != null)
            throw new ArgumentException("A new job must be ready and have no prior execution or accounting state.", nameof(job));

        if (items.Count is < 1 or > 50_000)
            throw new ArgumentOutOfRangeException(nameof(items));
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var lines = new HashSet<int>();
        foreach (var item in items)
        {
            if (item.JobId != job.Id || string.IsNullOrWhiteSpace(item.CustomId) || !ids.Add(item.CustomId) ||
                item.LineNumber <= 0 || !lines.Add(item.LineNumber) || item.Outcome != BatchItemOutcome.Pending ||
                item.UsageJson != null || item.ResultDigest != null || item.Cost != null || item.RequestLogId != null)
                throw new ArgumentException("Expected distinct pending manifest entries for this job.", nameof(items));
        }
        job.TotalCount = items.Count;
        job.UpdatedAt = job.CreatedAt;
        job.NextActionAt ??= job.CreatedAt;
    }

    // Insert the manifest in one statement without tracking up to 50,000 entities
    // or exceeding PostgreSQL's parameter limit. The caller owns the admission transaction.
    internal static async Task InsertManifestAsync(NpgsqlConnection connection, string jobId, IReadOnlyList<BatchItem> items, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO "BatchItems" ("JobId", "CustomId", "LineNumber", "Outcome")
            SELECT @id, item.custom_id, item.line, 0 FROM unnest(@ids, @lines) AS item(custom_id, line)
            """, connection);
        cmd.Parameters.AddWithValue("id", jobId);
        cmd.Parameters.AddWithValue("ids", NpgsqlDbType.Array | NpgsqlDbType.Text, items.Select(i => i.CustomId).ToArray());
        cmd.Parameters.AddWithValue("lines", NpgsqlDbType.Array | NpgsqlDbType.Integer, items.Select(i => i.LineNumber).ToArray());
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // Hold file locks through admission/attachment. Deletion takes the conflicting
    // lock first and checks references in a fresh READ COMMITTED snapshot.
    internal static async Task<bool> LockFileAsync(NpgsqlConnection connection, int owner, string id,
        BatchFilePurpose purpose, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            SELECT 1 FROM "BatchFiles"
            WHERE "VirtualKeyId" = @owner AND "Id" = @id AND "Purpose" = @purpose
              AND "DeletedAt" IS NULL AND "ExpiresAt" > clock_timestamp()
            FOR SHARE
            """, connection);
        cmd.Parameters.AddWithValue("owner", owner);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("purpose", (int)purpose);
        return await cmd.ExecuteScalarAsync(ct) != null;
    }

    // A suspended job or an outstanding settlement still needs its artifacts.
    internal const string Unreferenced = """
        NOT EXISTS (SELECT 1 FROM "BatchJobs" j
            WHERE j."VirtualKeyId" = f."VirtualKeyId"
              AND (j."InputFileId" = f."Id" OR j."OutputFileId" = f."Id" OR j."ErrorFileId" = f."Id")
              AND (j."CompletedAt" IS NULL OR j."Settlement" <> 2))
        """;

    internal static async Task<bool> DeleteAsync(NpgsqlConnection connection, int owner, string id, CancellationToken ct)
    {
        await using var tx = await connection.BeginTransactionAsync(ct);
        await using var cmd = new NpgsqlCommand("""
            SELECT 1 FROM "BatchFiles" WHERE "VirtualKeyId" = @owner AND "Id" = @id AND "DeletedAt" IS NULL FOR UPDATE
            """, connection);
        cmd.Parameters.AddWithValue("owner", owner);
        cmd.Parameters.AddWithValue("id", id);
        if (await cmd.ExecuteScalarAsync(ct) == null) return false;
        cmd.CommandText = $"""
            UPDATE "BatchFiles" f SET "DeletedAt" = clock_timestamp()
            WHERE "VirtualKeyId" = @owner AND "Id" = @id AND {Unreferenced}
            """;
        if (await cmd.ExecuteNonQueryAsync(ct) != 1) return false;
        await tx.CommitAsync(ct);
        return true;
    }

    internal static async Task<bool> CancelAsync(NpgsqlConnection connection, int owner, string id, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            UPDATE "BatchJobs" SET "CancellationRequestedAt" = COALESCE("CancellationRequestedAt", now()),
                "UpdatedAt" = now(), "NextActionAt" = CASE WHEN "NextActionAt" IS NULL THEN NULL ELSE now() END
            WHERE "Id" = @id AND "VirtualKeyId" = @owner AND "CompletedAt" IS NULL
            """, connection);
        cmd.Parameters.AddWithValue("owner", owner);
        cmd.Parameters.AddWithValue("id", id);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    private static void AddDuration(NpgsqlCommand cmd, TimeSpan duration)
    {
        if (duration < TimeSpan.FromMilliseconds(1)) throw new ArgumentOutOfRangeException(nameof(duration));
        cmd.Parameters.AddWithValue("duration", NpgsqlDbType.Interval, duration);
    }

    internal const string Reconciliation = """("State" = 8 OR "Settlement" = 3)""";

    internal static async Task<BatchJob?> ClaimAsync(NpgsqlConnection connection, string worker, TimeSpan duration, CancellationToken ct, string? recoveryId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(worker);
        var eligible = recoveryId == null ? "\"NextActionAt\" <= now()" : $"\"Id\" = @recovery AND {Reconciliation}";
        await using var cmd = new NpgsqlCommand($"""
            WITH due AS (
                SELECT "Id" FROM "BatchJobs"
                WHERE {eligible} AND ("LeaseExpiresAt" IS NULL OR "LeaseExpiresAt" <= now())
                ORDER BY "NextActionAt", "Id"
                LIMIT 1 FOR UPDATE SKIP LOCKED
            )
            UPDATE "BatchJobs" j SET "LeaseOwner" = @worker, "LeaseToken" = @token,
                "LeaseExpiresAt" = clock_timestamp() + @duration, "UpdatedAt" = clock_timestamp()
            FROM due WHERE j."Id" = due."Id" RETURNING j.*
            """, connection);
        if (recoveryId != null) cmd.Parameters.AddWithValue("recovery", recoveryId);
        cmd.Parameters.AddWithValue("worker", worker);
        cmd.Parameters.AddWithValue("token", Guid.NewGuid());
        AddDuration(cmd, duration);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? BatchRows.Job(reader) : null;
    }

    internal const string Fence = """
        "Id" = @id AND "LeaseToken" = @token AND "LeaseExpiresAt" > clock_timestamp()
        """;

    internal static NpgsqlCommand Fenced(NpgsqlConnection connection, BatchLease lease, string sql)
    {
        var cmd = new NpgsqlCommand(sql, connection);
        cmd.Parameters.AddWithValue("id", lease.JobId);
        cmd.Parameters.AddWithValue("token", lease.Token);
        return cmd;
    }

    internal static async Task<BatchFile?> GetLeasedFileAsync(NpgsqlConnection connection, BatchLease lease, string id, CancellationToken ct)
    {
        await using var cmd = Fenced(connection, lease, $"""
            SELECT f.* FROM "BatchFiles" f
            JOIN (SELECT * FROM "BatchJobs" WHERE {Fence}) j ON j."VirtualKeyId" = f."VirtualKeyId"
            WHERE f."Id" = @file AND f."DeletedAt" IS NULL
              AND f."Id" IN (j."InputFileId", j."OutputFileId", j."ErrorFileId")
            """);
        cmd.Parameters.AddWithValue("file", id);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? BatchRows.File(reader) : null;
    }

    internal static async Task<bool> RenewAsync(NpgsqlConnection connection, BatchLease lease, TimeSpan duration, CancellationToken ct)
    {
        // A single UPDATE can evaluate expiry before waiting on an unchanged locked row.
        // Acquire the lock first, then recheck the deadline against the database clock.
        await using var tx = await connection.BeginTransactionAsync(ct);
        await using var cmd = Fenced(connection, lease, $"""SELECT 1 FROM "BatchJobs" WHERE {Fence} FOR UPDATE""");
        AddDuration(cmd, duration);
        if (await cmd.ExecuteScalarAsync(ct) == null) return false;
        cmd.CommandText = $"""
            UPDATE "BatchJobs" SET "LeaseExpiresAt" = GREATEST("LeaseExpiresAt", clock_timestamp() + @duration),
                "UpdatedAt" = clock_timestamp() WHERE {Fence}
            """;
        if (await cmd.ExecuteNonQueryAsync(ct) != 1) return false;
        await tx.CommitAsync(ct);
        return true;
    }

    private static bool Terminal(BatchJobState state) => state is BatchJobState.Completed or BatchJobState.Failed
        or BatchJobState.Cancelled or BatchJobState.Expired;

    private static bool CanAdvance(BatchJob job, BatchCheckpoint change)
    {
        var next = change.State;
        var settlement = change.Settlement ?? job.Settlement;
        if (!Enum.IsDefined(next) || !Enum.IsDefined(settlement)) return false;
        if (job.State == BatchJobState.NeedsReconciliation && Terminal(next) &&
            (job.ProviderJobId != null || next == BatchJobState.Completed || settlement == BatchSettlementState.NeedsReconciliation))
        {
            // Older workers suspended finalization after saving the upstream outcome.
            // Only restore that exact outcome under the row lock, preserving the original
            // evidence. A verified local non-invocation can still settle as failed below.
            if (string.IsNullOrWhiteSpace(job.ProviderJobId) || job.ProgressJson == null ||
                settlement != BatchSettlementState.NeedsReconciliation || change.ProgressJson != null) return false;
            using var progress = JsonDocument.Parse(job.ProgressJson);
            if (progress.RootElement.ValueKind != JsonValueKind.Object ||
                !progress.RootElement.TryGetProperty("TerminalStatus", out var status) ||
                status.ValueKind != JsonValueKind.String || status.GetString() != next.ToString().ToLowerInvariant())
                return false;
        }
        else if (!ValidTransition(job.State, next)) return false;
        if (next == BatchJobState.Submitting &&
            (job.State != BatchJobState.Ready || job.CancellationRequestedAt != null ||
             settlement != BatchSettlementState.Reserved || (job.ProviderInputFileId ?? change.ProviderInputFileId) == null ||
             job.ProviderJobId != null || change.ProviderJobId != null)) return false;
        if (next == BatchJobState.Polling && (job.ProviderJobId ?? change.ProviderJobId) == null) return false;
        if (next == BatchJobState.Completed && settlement != BatchSettlementState.NeedsReconciliation &&
            job.CompletedCount + job.FailedCount != job.TotalCount) return false;
        if (job.Settlement == BatchSettlementState.Settled && (settlement != job.Settlement ||
            change.SettledAmount != null && change.SettledAmount != job.SettledAmount)) return false;
        if (job.Settlement == BatchSettlementState.Reserved && settlement == BatchSettlementState.Pending) return false;
        if (change.ReservedAmount is { } amount && (amount < 0 ||
            (job.Settlement != BatchSettlementState.Pending && amount != job.ReservedAmount))) return false;
        if (settlement == BatchSettlementState.Settled)
        {
            if (!Terminal(next) || job.CompletedCount + job.FailedCount != job.TotalCount ||
                (change.SettledAmount ?? job.SettledAmount) is null or < 0 ||
                (change.BilledAt ?? job.BilledAt) == null) return false;
        }
        else if (change.SettledAmount != null) return false;

        var suspended = next == BatchJobState.NeedsReconciliation || settlement == BatchSettlementState.NeedsReconciliation;
        var finished = Terminal(next) && settlement == BatchSettlementState.Settled;
        if (!finished && change.NextActionAt.HasValue != !suspended) return false;

        return Compatible(job.ProviderInputFileId, change.ProviderInputFileId) &&
            Compatible(job.ProviderJobId, change.ProviderJobId) &&
            Compatible(job.ProviderOutputFileId, change.ProviderOutputFileId) &&
            Compatible(job.ProviderErrorFileId, change.ProviderErrorFileId) &&
            Compatible(job.OutputFileId, change.OutputFileId) && Compatible(job.ErrorFileId, change.ErrorFileId) &&
            // PostgreSQL timestamps have microsecond precision.
            (job.BilledAt == null || change.BilledAt == null ||
                job.BilledAt.Value.Ticks / TimeSpan.TicksPerMicrosecond == change.BilledAt.Value.Ticks / TimeSpan.TicksPerMicrosecond);
    }

    private static bool ValidTransition(BatchJobState current, BatchJobState next)
    {
        if (current == next) return true;
        if (Terminal(current)) return false;
        return next switch
        {
            BatchJobState.Submitting => current == BatchJobState.Ready,
            BatchJobState.Polling => current is BatchJobState.Submitting or BatchJobState.NeedsReconciliation,
            BatchJobState.Finalizing => current is BatchJobState.Submitting or BatchJobState.Polling or BatchJobState.NeedsReconciliation,
            BatchJobState.Completed => current == BatchJobState.Finalizing,
            BatchJobState.Failed or BatchJobState.Cancelled or BatchJobState.Expired or BatchJobState.NeedsReconciliation => true,
            _ => false
        };
    }

    private static bool Compatible(string? current, string? incoming) =>
        incoming == null || (!string.IsNullOrWhiteSpace(incoming) && (current == null || current == incoming));

    internal static async Task<bool> CheckpointAsync(NpgsqlConnection connection, BatchLease lease, BatchCheckpoint change, CancellationToken ct)
    {
        if (!Compatible(change.OutputFileId, change.OutputFile?.Id) ||
            !Compatible(change.ErrorFileId, change.ErrorFile?.Id)) return false;
        change = change with
        {
            OutputFileId = change.OutputFile?.Id ?? change.OutputFileId,
            ErrorFileId = change.ErrorFile?.Id ?? change.ErrorFileId
        };
        await using var tx = await connection.BeginTransactionAsync(ct);
        await using var cmd = Fenced(connection, lease, $"SELECT * FROM \"BatchJobs\" WHERE {Fence} FOR UPDATE");
        BatchJob job;
        await using (var reader = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct)) return false;
            job = BatchRows.Job(reader);
        }
        if (!CanAdvance(job, change)) return false;
        if (change.State == BatchJobState.Submitting && change.MaxConcurrentSubmissions is { } limit &&
            !await BatchAdmission.HasSubmissionCapacityAsync(connection, job.ProviderId, limit, ct)) return false;
        if (change.Settlement == BatchSettlementState.Settled && job.Settlement != BatchSettlementState.Settled)
        {
            if (!await BatchBilling.CanSettleAsync(connection, job, change.SettledAmount ?? job.SettledAmount!.Value, ct)) return false;
        }
        if (!await BatchAdmission.RegisterResultsAsync(connection, job.VirtualKeyId, change.OutputFile, change.ErrorFile, ct))
            return false;
        if (change.OutputFileId is { } output && job.OutputFileId == null &&
            !await LockFileAsync(connection, job.VirtualKeyId, output, BatchFilePurpose.Output, ct)) return false;
        if (change.ErrorFileId is { } error && job.ErrorFileId == null &&
            !await LockFileAsync(connection, job.VirtualKeyId, error, BatchFilePurpose.Error, ct)) return false;

        cmd.CommandText = $"""
            UPDATE "BatchJobs" SET "State" = @state, "Settlement" = COALESCE(@settlement, "Settlement"),
                "ProgressJson" = COALESCE(@progress, "ProgressJson"),
                "ReservedAmount" = COALESCE(@reserved, "ReservedAmount"), "SettledAmount" = COALESCE(@settled, "SettledAmount"),
                "BilledAt" = COALESCE("BilledAt", @billed), "UpdatedAt" = clock_timestamp(),
                "CompletedAt" = CASE WHEN @terminal THEN COALESCE("CompletedAt", clock_timestamp()) END,
                "ProviderInputFileId" = COALESCE("ProviderInputFileId", @input),
                "ProviderJobId" = COALESCE("ProviderJobId", @remote),
                "ProviderOutputFileId" = COALESCE("ProviderOutputFileId", @output),
                "ProviderErrorFileId" = COALESCE("ProviderErrorFileId", @error),
                "OutputFileId" = COALESCE("OutputFileId", @localOutput), "ErrorFileId" = COALESCE("ErrorFileId", @localError),
                "NextActionAt" = CASE WHEN @submitting THEN now()
                    WHEN @due IS NOT NULL AND "CancellationRequestedAt" IS NOT NULL
                    AND NOT @observed THEN LEAST(@due, now()) ELSE @due END,
                "LeaseOwner" = CASE WHEN @submitting THEN "LeaseOwner" END,
                "LeaseToken" = CASE WHEN @submitting THEN "LeaseToken" END,
                "LeaseExpiresAt" = CASE WHEN @submitting THEN "LeaseExpiresAt" END
            WHERE {Fence}
            """;
        cmd.Parameters.AddWithValue("state", (int)change.State);
        Add(cmd, "progress", NpgsqlDbType.Jsonb, change.ProgressJson);
        cmd.Parameters.AddWithValue("terminal", Terminal(change.State));
        cmd.Parameters.AddWithValue("observed", change.CancellationObserved);
        cmd.Parameters.AddWithValue("submitting", change.State == BatchJobState.Submitting);
        Add(cmd, "settlement", NpgsqlDbType.Integer, (int?)change.Settlement);
        Add(cmd, "reserved", NpgsqlDbType.Numeric, change.ReservedAmount);
        Add(cmd, "settled", NpgsqlDbType.Numeric, change.SettledAmount);
        Add(cmd, "billed", NpgsqlDbType.TimestampTz, change.BilledAt);
        Add(cmd, "due", NpgsqlDbType.TimestampTz, change.NextActionAt);
        Add(cmd, "input", NpgsqlDbType.Text, change.ProviderInputFileId);
        Add(cmd, "remote", NpgsqlDbType.Text, change.ProviderJobId);
        Add(cmd, "output", NpgsqlDbType.Text, change.ProviderOutputFileId);
        Add(cmd, "error", NpgsqlDbType.Text, change.ProviderErrorFileId);
        Add(cmd, "localOutput", NpgsqlDbType.Text, change.OutputFileId);
        Add(cmd, "localError", NpgsqlDbType.Text, change.ErrorFileId);
        if (await cmd.ExecuteNonQueryAsync(ct) != 1) return false;
        if (change.Settlement == BatchSettlementState.Settled && job.Settlement != BatchSettlementState.Settled)
        {
            cmd.CommandText = """DELETE FROM "BatchBillingOwners" WHERE "JobId" = @id""";
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return true;
    }

    internal static void Add(NpgsqlCommand cmd, string name, NpgsqlDbType type, object? value) =>
        cmd.Parameters.AddWithValue(name, type, value ?? DBNull.Value);

    internal static async Task<BatchWriteResult> RecordAsync(NpgsqlConnection connection, BatchLease lease, BatchItem result, CancellationToken ct)
    {
        if (result.UsageJson != null)
        {
            var usage = JsonSerializer.Deserialize(result.UsageJson, BatchAccountingJsonContext.Default.BatchItemUsage);
            if (usage is null || usage.InputTokens < 0 || usage.OutputTokens < 0 || usage.CachedInputTokens < 0 ||
                usage.CacheWriteTokens < 0 || (long)usage.CachedInputTokens + usage.CacheWriteTokens > usage.InputTokens ||
                usage.ReasoningTokens is < 0 || usage.ReasoningTokens > usage.OutputTokens || usage.ProviderReportedCost < 0)
                throw new ArgumentException("Invalid normalized batch usage.", nameof(result));
        }
        if (result.JobId != lease.JobId || result.Outcome == BatchItemOutcome.Pending || !Enum.IsDefined(result.Outcome) ||
            (result.ResultDigest != null && !IsDigest(result.ResultDigest)) ||
            result.Cost is < 0 || (result.Cost is decimal cost && decimal.Round(cost, 8) != cost))
            throw new ArgumentException("Expected a final item for the claimed job with cost at ledger precision.", nameof(result));

        await using var tx = await connection.BeginTransactionAsync(ct);
        await using var cmd = Fenced(connection, lease, $"SELECT \"State\" FROM \"BatchJobs\" WHERE {Fence} FOR UPDATE");
        if (await cmd.ExecuteScalarAsync(ct) is not int state) return BatchWriteResult.LeaseLost;
        if (!Terminal((BatchJobState)state) && (BatchJobState)state is not (BatchJobState.Finalizing or BatchJobState.NeedsReconciliation))
            return BatchWriteResult.Conflict;

        cmd.Parameters.AddWithValue("custom", result.CustomId);
        cmd.Parameters.AddWithValue("line", result.LineNumber);
        cmd.Parameters.AddWithValue("outcome", (int)result.Outcome);
        Add(cmd, "usage", NpgsqlDbType.Jsonb, result.UsageJson);
        Add(cmd, "digest", NpgsqlDbType.Text, result.ResultDigest);
        Add(cmd, "cost", NpgsqlDbType.Numeric, result.Cost);
        Add(cmd, "log", NpgsqlDbType.Integer, result.RequestLogId);
        cmd.CommandText = """
            UPDATE "BatchItems" SET "Outcome" = @outcome, "UsageJson" = @usage, "ResultDigest" = @digest,
                "Cost" = @cost, "RequestLogId" = @log
            WHERE "JobId" = @id AND "CustomId" = @custom AND "LineNumber" = @line AND "Outcome" = 0
            """;
        int written;
        try
        {
            written = await cmd.ExecuteNonQueryAsync(ct);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation &&
            ex.ConstraintName == "IX_BatchItems_RequestLogId")
        {
            return BatchWriteResult.Conflict;
        }
        if (written == 0)
        {
            // Accounting may have filled fields that were absent at ingestion.
            // Compare supplied evidence and the original JSONB and result digest.
            cmd.CommandText = """
                SELECT "LineNumber" = @line AND "Outcome" = @outcome AND "UsageJson" IS NOT DISTINCT FROM @usage
                    AND "ResultDigest" IS NOT DISTINCT FROM @digest
                    AND (@cost IS NULL OR "Cost" IS NOT DISTINCT FROM @cost)
                    AND (@log IS NULL OR "RequestLogId" IS NOT DISTINCT FROM @log)
                FROM "BatchItems" WHERE "JobId" = @id AND "CustomId" = @custom
                """;
            return await cmd.ExecuteScalarAsync(ct) switch
            {
                true => BatchWriteResult.AlreadyApplied,
                false => BatchWriteResult.Conflict,
                _ => BatchWriteResult.Missing
            };
        }

        cmd.Parameters.AddWithValue("success", result.Outcome == BatchItemOutcome.Succeeded ? 1 : 0);
        cmd.CommandText = $"""
            UPDATE "BatchJobs" SET "UpdatedAt" = clock_timestamp(), "CompletedCount" = "CompletedCount" + @success,
                "FailedCount" = "FailedCount" + (1 - @success) WHERE {Fence}
            """;
        if (await cmd.ExecuteNonQueryAsync(ct) != 1) return BatchWriteResult.LeaseLost;
        await tx.CommitAsync(ct);
        return BatchWriteResult.Applied;
    }

    internal static async Task<BatchWriteResult> RecordAccountingAsync(NpgsqlConnection connection, BatchLease lease,
        string customId, decimal cost, int? requestLogId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(customId);
        if (cost < 0 || decimal.Round(cost, 8) != cost) throw new ArgumentOutOfRangeException(nameof(cost));

        // The job lock serializes ingestion, settlement and all accounting changes.
        await using var tx = await connection.BeginTransactionAsync(ct);
        await using var cmd = Fenced(connection, lease, $"SELECT \"Settlement\" FROM \"BatchJobs\" WHERE {Fence} FOR UPDATE");
        if (await cmd.ExecuteScalarAsync(ct) is not int settlement) return BatchWriteResult.LeaseLost;
        cmd.Parameters.AddWithValue("custom", customId);
        cmd.CommandText = """
            SELECT "Outcome", "Cost", "RequestLogId" FROM "BatchItems" WHERE "JobId" = @id AND "CustomId" = @custom
            """;
        await using (var row = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await row.ReadAsync(ct)) return BatchWriteResult.Missing;
            if (row.GetInt32(0) == (int)BatchItemOutcome.Pending ||
                !row.IsDBNull(1) && row.GetDecimal(1) != cost ||
                requestLogId != null && !row.IsDBNull(2) && row.GetInt32(2) != requestLogId)
                return BatchWriteResult.Conflict;
            if (!row.IsDBNull(1) && (requestLogId == null || !row.IsDBNull(2))) return BatchWriteResult.AlreadyApplied;
        }
        if (settlement == (int)BatchSettlementState.Settled) return BatchWriteResult.Conflict;
        Add(cmd, "cost", NpgsqlDbType.Numeric, cost);
        Add(cmd, "log", NpgsqlDbType.Integer, requestLogId);
        cmd.CommandText = """
            UPDATE "BatchItems" SET "Cost" = COALESCE("Cost", @cost), "RequestLogId" = COALESCE("RequestLogId", @log)
            WHERE "JobId" = @id AND "CustomId" = @custom
            """;
        try
        {
            if (await cmd.ExecuteNonQueryAsync(ct) != 1) return BatchWriteResult.Missing;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation &&
            ex.ConstraintName == "IX_BatchItems_RequestLogId")
        {
            return BatchWriteResult.Conflict;
        }
        cmd.CommandText = $"UPDATE \"BatchJobs\" SET \"UpdatedAt\" = clock_timestamp() WHERE {Fence}";
        if (await cmd.ExecuteNonQueryAsync(ct) != 1) return BatchWriteResult.LeaseLost;
        await tx.CommitAsync(ct);
        return BatchWriteResult.Applied;
    }
}
