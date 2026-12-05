using System.Data;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Persistence.Interfaces;
using Npgsql;
using NpgsqlTypes;

namespace ConduitLLM.Persistence;

/// <summary>Admission and cleanup arbitration shared by both PostgreSQL adapters.</summary>
internal sealed class BatchAdmission(BatchAdmissionLimits limits)
{
    // The two-int advisory namespace is separate from the session locks used for
    // distributed leadership. Hold this transaction lock through commit, including
    // for the first admission when there is no owner row to lock in the batch tables.
    private const int OwnerScope = 0x42415443; // BATC
    private const int ProviderScope = 0x42415450; // BATP

    private static async Task LockAsync(NpgsqlConnection connection, int scope, int id, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT pg_advisory_xact_lock(@scope, @id)", connection);
        cmd.Parameters.AddWithValue("scope", scope);
        cmd.Parameters.AddWithValue("id", id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    internal async Task<bool> TryCreateFileAsync(NpgsqlConnection connection, BatchFile file,
        long maxStoredBytes, int maxOutstandingFiles, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(file.ObjectKey);
        if (file.VirtualKeyId <= 0 || file.DeletedAt != null || file.SizeBytes < 0 || !Enum.IsDefined(file.Purpose))
            throw new ArgumentException("Expected a live batch file with a valid owner, purpose and size.", nameof(file));
        var bytes = Math.Min(maxStoredBytes, limits.MaxStoredBytesPerKey);
        var files = Math.Min(maxOutstandingFiles, limits.MaxFilesPerKey);
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        ArgumentOutOfRangeException.ThrowIfNegative(files);

        await using var tx = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await LockAsync(connection, OwnerScope, file.VirtualKeyId, ct);
        // Use a new statement snapshot after acquiring the lock. PostgreSQL sums
        // bigint sizes as numeric, so this comparison cannot overflow a CLR long.
        await using var cmd = new NpgsqlCommand("""
            SELECT EXISTS (SELECT 1 FROM "BatchFiles" WHERE "Id" = @id OR "ObjectKey" = @key),
                @result OR (SELECT count(*) < @files AND COALESCE(sum("SizeBytes"), 0) + @size <= @bytes
                            FROM "BatchFiles" WHERE "VirtualKeyId" = @owner AND "DeletedAt" IS NULL)
            """, connection);
        cmd.Parameters.AddWithValue("id", file.Id);
        cmd.Parameters.AddWithValue("key", file.ObjectKey);
        cmd.Parameters.AddWithValue("owner", file.VirtualKeyId);
        cmd.Parameters.AddWithValue("size", file.SizeBytes);
        cmd.Parameters.AddWithValue("result", file.Purpose != BatchFilePurpose.Input);
        cmd.Parameters.AddWithValue("files", files);
        cmd.Parameters.AddWithValue("bytes", bytes);
        await using (var row = await cmd.ExecuteReaderAsync(ct))
        {
            await row.ReadAsync(ct);
            if (row.GetBoolean(0)) throw DuplicateFile();
            if (!row.GetBoolean(1)) return false;
        }

        if (!await InsertFileAsync(connection, file, ct)) throw DuplicateFile();
        await tx.CommitAsync(ct);
        return true;
    }

    // Another owner or the orphan collector can race on either unique identity.
    private static async Task<bool> InsertFileAsync(NpgsqlConnection connection, BatchFile file, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO "BatchFiles" ("Id", "VirtualKeyId", "Purpose", "ObjectKey", "FileName", "SizeBytes", "CreatedAt", "ExpiresAt")
            VALUES (@id, @owner, @purpose, @key, @name, @size, @created, @expires)
            ON CONFLICT DO NOTHING
            """, connection);
        cmd.Parameters.AddWithValue("id", file.Id);
        cmd.Parameters.AddWithValue("key", file.ObjectKey);
        cmd.Parameters.AddWithValue("owner", file.VirtualKeyId);
        cmd.Parameters.AddWithValue("size", file.SizeBytes);
        cmd.Parameters.AddWithValue("purpose", (int)file.Purpose);
        cmd.Parameters.AddWithValue("name", file.FileName);
        cmd.Parameters.AddWithValue("created", file.CreatedAt);
        cmd.Parameters.AddWithValue("expires", file.ExpiresAt);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    // The checkpoint transaction owns both these inserts and the final fenced update.
    // Serialize retained-byte changes with input admission, even though results bypass quotas.
    internal static async Task<bool> RegisterResultsAsync(NpgsqlConnection connection, int owner,
        BatchFile? output, BatchFile? error, CancellationToken ct)
    {
        if (output == null && error == null) return true;
        if (output is { Purpose: not BatchFilePurpose.Output } || error is { Purpose: not BatchFilePurpose.Error }) return false;
        await LockAsync(connection, OwnerScope, owner, ct);
        foreach (var file in new[] { output, error }.OfType<BatchFile>().OrderBy(f => f.ObjectKey, StringComparer.Ordinal))
        {
            if (file.VirtualKeyId != owner || file.DeletedAt != null || file.SizeBytes < 0 ||
                string.IsNullOrWhiteSpace(file.Id) || string.IsNullOrWhiteSpace(file.ObjectKey) ||
                !await InsertFileAsync(connection, file, ct)) return false;
        }
        return true;
    }

    private static InvalidOperationException DuplicateFile() => new("Batch file ID or private object key already used.");

    // The caller holds the READ COMMITTED transaction through the job and manifest inserts.
    internal async Task<bool> CanAdmitJobAsync(NpgsqlConnection connection, BatchJob job, int maxOutstandingJobs, CancellationToken ct)
    {
        var jobs = Math.Min(maxOutstandingJobs, limits.MaxOutstandingJobsPerKey);
        ArgumentOutOfRangeException.ThrowIfNegative(jobs);
        await LockAsync(connection, OwnerScope, job.VirtualKeyId, ct);
        await using var cmd = new NpgsqlCommand("""
            SELECT NOT EXISTS (SELECT 1 FROM "BatchJobs" WHERE "VirtualKeyId" = @owner AND "IdempotencyKeyHash" = @key)
                AND (SELECT count(*) < @jobs FROM "BatchJobs"
                     WHERE "VirtualKeyId" = @owner AND ("CompletedAt" IS NULL OR "Settlement" <> @settled))
            """, connection);
        cmd.Parameters.AddWithValue("owner", job.VirtualKeyId);
        BatchOperations.Add(cmd, "key", NpgsqlDbType.Text, job.IdempotencyKeyHash);
        cmd.Parameters.AddWithValue("jobs", jobs);
        cmd.Parameters.AddWithValue("settled", (int)BatchSettlementState.Settled);
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    internal static async Task<bool> HasSubmissionCapacityAsync(NpgsqlConnection connection, int providerId, int limit,
        CancellationToken ct)
    {
        // Hold the provider lock through the Ready -> Submitting commit. Include
        // ambiguous submissions until reconciliation proves their remote outcome.
        await LockAsync(connection, ProviderScope, providerId, ct);
        await using var cmd = new NpgsqlCommand("""
            SELECT count(*) < @limit FROM "BatchJobs" WHERE "ProviderId" = @provider AND "State" IN (1, 2, 8)
            """, connection);
        cmd.Parameters.AddWithValue("provider", providerId);
        cmd.Parameters.AddWithValue("limit", limit);
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    internal static async Task<bool> TryAcquireProviderSlotAsync(NpgsqlConnection connection, int providerId,
        DateTime? blockedUntil, int minimumIntervalMilliseconds, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(providerId);
        ArgumentOutOfRangeException.ThrowIfNegative(minimumIntervalMilliseconds);
        await using var tx = await connection.BeginTransactionAsync(ct);
        // Sample the database clock only after competing callers have committed.
        await LockAsync(connection, ProviderScope, providerId, ct);
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO "BatchProviderThrottles" AS t ("ProviderId", "NextAllowedAt")
            VALUES (@provider, COALESCE(@until, clock_timestamp() + @spacing))
            ON CONFLICT ("ProviderId") DO UPDATE SET "NextAllowedAt" =
                CASE WHEN @until IS NULL THEN clock_timestamp() + @spacing
                     ELSE GREATEST(t."NextAllowedAt", @until) END
            WHERE @until IS NOT NULL OR t."NextAllowedAt" <= clock_timestamp()
            """, connection);
        cmd.Parameters.AddWithValue("provider", providerId);
        BatchOperations.Add(cmd, "until", NpgsqlDbType.TimestampTz, blockedUntil);
        cmd.Parameters.AddWithValue("spacing", NpgsqlDbType.Interval, TimeSpan.FromMilliseconds(minimumIntervalMilliseconds));
        var written = await cmd.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return blockedUntil == null && written == 1;
    }

    internal static async Task<IReadOnlyList<string>> TombstoneOrphansAsync(NpgsqlConnection connection,
        IReadOnlyList<string> objectKeys, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(objectKeys);
        if (objectKeys.Count > 500) throw new ArgumentOutOfRangeException(nameof(objectKeys));
        if (objectKeys.Count == 0) return [];
        var keys = objectKeys.Distinct(StringComparer.Ordinal).ToArray();
        foreach (var key in keys) ArgumentException.ThrowIfNullOrWhiteSpace(key);

        // One round trip. Skip registered objects entirely during insertion and
        // reserve missing keys in a stable order so overlapping sweeps cannot deadlock.
        // Owner zero belongs to no virtual key. The unique key fences late publishers.
        await using var batch = new NpgsqlBatch(connection);
        var reserve = new NpgsqlBatchCommand("""
            INSERT INTO "BatchFiles" ("Id", "VirtualKeyId", "Purpose", "ObjectKey", "FileName", "SizeBytes",
                "CreatedAt", "ExpiresAt", "DeletedAt")
            SELECT 'orphan-' || gen_random_uuid()::text, 0, 0, candidate.key, '', 0, now(), now(), now()
            FROM unnest(@keys) AS candidate(key)
            WHERE NOT EXISTS (SELECT 1 FROM "BatchFiles" f WHERE f."ObjectKey" = candidate.key)
            ORDER BY candidate.key
            ON CONFLICT ("ObjectKey") DO NOTHING
            """);
        reserve.Parameters.AddWithValue("keys", NpgsqlDbType.Array | NpgsqlDbType.Text, keys);
        batch.BatchCommands.Add(reserve);

        // The second statement sees this sweep's inserts and any conflicting rows
        // committed while it waited. Never infer permission to purge from absence.
        var read = new NpgsqlBatchCommand("""
            SELECT "ObjectKey" FROM "BatchFiles" WHERE "ObjectKey" = ANY(@keys) AND "DeletedAt" IS NOT NULL
            """);
        read.Parameters.AddWithValue("keys", NpgsqlDbType.Array | NpgsqlDbType.Text, keys);
        batch.BatchCommands.Add(read);
        var safe = new List<string>();
        await using var reader = await batch.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) safe.Add(reader.GetString(0));
        await reader.NextResultAsync(ct); // Observe completion of the implicit transaction before authorizing deletes.
        return safe;
    }
}
