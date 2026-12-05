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
    private static async Task LockOwnerAsync(NpgsqlConnection connection, int owner, CancellationToken ct)
    {
        const int batchNamespace = 0x42415443; // BATC
        await using var cmd = new NpgsqlCommand("SELECT pg_advisory_xact_lock(@scope, @owner)", connection);
        cmd.Parameters.AddWithValue("scope", batchNamespace);
        cmd.Parameters.AddWithValue("owner", owner);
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
        await LockOwnerAsync(connection, file.VirtualKeyId, ct);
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

        // Another owner or the orphan collector can race on either unique identity.
        cmd.CommandText = """
            INSERT INTO "BatchFiles" ("Id", "VirtualKeyId", "Purpose", "ObjectKey", "FileName", "SizeBytes", "CreatedAt", "ExpiresAt")
            VALUES (@id, @owner, @purpose, @key, @name, @size, @created, @expires)
            ON CONFLICT DO NOTHING
            """;
        cmd.Parameters.AddWithValue("purpose", (int)file.Purpose);
        cmd.Parameters.AddWithValue("name", file.FileName);
        cmd.Parameters.AddWithValue("created", file.CreatedAt);
        cmd.Parameters.AddWithValue("expires", file.ExpiresAt);
        if (await cmd.ExecuteNonQueryAsync(ct) != 1) throw DuplicateFile();
        await tx.CommitAsync(ct);
        return true;
    }

    private static InvalidOperationException DuplicateFile() => new("Batch file ID or private object key already used.");

    // The caller holds the READ COMMITTED transaction through the job and manifest inserts.
    internal async Task<bool> HasJobCapacityAsync(NpgsqlConnection connection, int owner, int maxOutstandingJobs, CancellationToken ct)
    {
        var jobs = Math.Min(maxOutstandingJobs, limits.MaxOutstandingJobsPerKey);
        ArgumentOutOfRangeException.ThrowIfNegative(jobs);
        await LockOwnerAsync(connection, owner, ct);
        await using var cmd = new NpgsqlCommand("""
            SELECT count(*) < @jobs FROM "BatchJobs"
            WHERE "VirtualKeyId" = @owner AND ("CompletedAt" IS NULL OR "Settlement" <> @settled)
            """, connection);
        cmd.Parameters.AddWithValue("owner", owner);
        cmd.Parameters.AddWithValue("jobs", jobs);
        cmd.Parameters.AddWithValue("settled", (int)BatchSettlementState.Settled);
        return await cmd.ExecuteScalarAsync(ct) is true;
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
