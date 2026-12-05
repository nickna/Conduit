using ConduitLLM.Configuration.Entities;
using ConduitLLM.Persistence.Interfaces;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;

namespace ConduitLLM.Persistence.Npgsql;

public sealed class NpgsqlBatchRuntimeStore(NpgsqlDataSource source, IOptions<BatchAdmissionLimits>? options = null) : IBatchRuntimeStore
{
    private readonly BatchAdmission _admission = new(options?.Value ?? new());

    public async Task CreateFileAsync(BatchFile file, CancellationToken cancellationToken = default)
    {
        if (!await TryCreateFileAsync(file, long.MaxValue, int.MaxValue, cancellationToken))
            throw new InvalidOperationException("Batch file quota exceeded.");
    }

    public Task<bool> TryCreateFileAsync(BatchFile file, long maxStoredBytes, int maxOutstandingFiles,
        CancellationToken cancellationToken = default) =>
        RunAsync(c => _admission.TryCreateFileAsync(c, file, maxStoredBytes, maxOutstandingFiles, cancellationToken), cancellationToken);

    public async Task CreateJobAsync(BatchJob job, IReadOnlyList<BatchItem> items, CancellationToken cancellationToken = default)
    {
        if (!await TryCreateJobAsync(job, items, int.MaxValue, cancellationToken))
            throw new InvalidOperationException("Outstanding batch job quota exceeded or idempotency key already used.");
    }

    public async Task<bool> TryCreateJobAsync(BatchJob job, IReadOnlyList<BatchItem> items, int maxOutstandingJobs,
        CancellationToken cancellationToken = default)
    {
        BatchOperations.ValidateAdmission(job, items);
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var tx = await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken);
        if (!await _admission.CanAdmitJobAsync(connection, job, maxOutstandingJobs, cancellationToken))
            return false;
        if (!await BatchOperations.LockFileAsync(connection, job.VirtualKeyId, job.InputFileId, BatchFilePurpose.Input, cancellationToken))
            throw new InvalidOperationException("Batch input file is unavailable.");
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO "BatchJobs" (
                "Id", "VirtualKeyId", "VirtualKeyGroupId", "InputFileId", "ModelAlias", "MappingId",
                "ProviderId", "ProviderType", "ProviderAccountGroup", "ProviderKeyCredentialId",
                "AccountFingerprint", "MaximumOutputTokens", "DefaultOutputTokens",
                "ProviderModel", "Endpoint", "CompletionWindow", "PricingJson", "BillingRequestId",
                "IdempotencyKeyHash", "PayloadHash", "MetadataJson", "ProgressJson",
                "State", "Settlement", "ReservedAmount", "TotalCount", "CompletedCount", "FailedCount",
                "CreatedAt", "UpdatedAt", "NextActionAt")
            VALUES (@id, @owner, @group, @input, @alias, @mapping, @provider, @type, @account, @credential,
                @fingerprint, @maximum, @fallback,
                @model, @endpoint, @window, @pricing, @billing, @key, @payload, @metadata, @progress,
                0, 0, 0, @count, 0, 0, @created, @created, @due)
            """, connection);
        cmd.Parameters.AddWithValue("id", job.Id);
        cmd.Parameters.AddWithValue("owner", job.VirtualKeyId);
        cmd.Parameters.AddWithValue("group", job.VirtualKeyGroupId);
        cmd.Parameters.AddWithValue("input", job.InputFileId);
        cmd.Parameters.AddWithValue("alias", job.ModelAlias);
        cmd.Parameters.AddWithValue("mapping", job.MappingId);
        cmd.Parameters.AddWithValue("provider", job.ProviderId);
        cmd.Parameters.AddWithValue("type", (int)job.ProviderType);
        cmd.Parameters.AddWithValue("account", job.ProviderAccountGroup);
        cmd.Parameters.AddWithValue("credential", job.ProviderKeyCredentialId);
        cmd.Parameters.AddWithValue("fingerprint", job.AccountFingerprint!);
        cmd.Parameters.AddWithValue("maximum", job.MaximumOutputTokens!.Value);
        cmd.Parameters.AddWithValue("fallback", job.DefaultOutputTokens!.Value);
        cmd.Parameters.AddWithValue("model", job.ProviderModel);
        cmd.Parameters.AddWithValue("endpoint", job.Endpoint);
        cmd.Parameters.AddWithValue("window", job.CompletionWindow);
        cmd.Parameters.AddWithValue("pricing", NpgsqlDbType.Jsonb, job.PricingJson);
        cmd.Parameters.AddWithValue("billing", job.BillingRequestId);
        BatchOperations.Add(cmd, "key", NpgsqlDbType.Text, job.IdempotencyKeyHash);
        BatchOperations.Add(cmd, "payload", NpgsqlDbType.Text, job.PayloadHash);
        BatchOperations.Add(cmd, "metadata", NpgsqlDbType.Jsonb, job.MetadataJson);
        BatchOperations.Add(cmd, "progress", NpgsqlDbType.Jsonb, job.ProgressJson);
        cmd.Parameters.AddWithValue("count", items.Count);
        cmd.Parameters.AddWithValue("created", job.CreatedAt);
        cmd.Parameters.AddWithValue("due", job.NextActionAt!.Value);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
        await BatchBilling.ProtectOwnerAsync(connection, job, cancellationToken);
        await BatchOperations.InsertManifestAsync(connection, job.Id, items, cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return true;
    }

    private const string VisibleFiles = """
        SELECT * FROM "BatchFiles" WHERE "VirtualKeyId" = @owner AND "DeletedAt" IS NULL AND "ExpiresAt" > now()
        """;
    private const string OwnedJobs = """SELECT * FROM "BatchJobs" WHERE "VirtualKeyId" = @owner""";

    public Task<BatchFile?> GetFileAsync(int owner, string id, CancellationToken cancellationToken = default) =>
        GetAsync(VisibleFiles, owner, id, BatchRows.File, cancellationToken);

    public Task<BatchJob?> GetJobAsync(int owner, string id, CancellationToken cancellationToken = default) =>
        GetAsync(OwnedJobs, owner, id, BatchRows.Job, cancellationToken);

    public async Task<BatchJob?> GetByIdempotencyKeyAsync(int owner, string hash, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hash);
        await using var cmd = source.CreateCommand(OwnedJobs + " AND \"IdempotencyKeyHash\" = @hash");
        cmd.Parameters.AddWithValue("owner", owner);
        cmd.Parameters.AddWithValue("hash", hash);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? BatchRows.Job(reader) : null;
    }

    public Task<bool> TryAcquireProviderSlotAsync(int providerId, DateTime? blockedUntil, int minimumIntervalMilliseconds,
        CancellationToken ct = default) =>
        RunAsync(c => BatchAdmission.TryAcquireProviderSlotAsync(c, providerId, blockedUntil, minimumIntervalMilliseconds, ct), ct);

    private async Task<T?> GetAsync<T>(string query, int owner, string id, Func<NpgsqlDataReader, T> map, CancellationToken ct) where T : class
    {
        await using var cmd = source.CreateCommand(query + " AND \"Id\" = @id");
        cmd.Parameters.AddWithValue("owner", owner);
        cmd.Parameters.AddWithValue("id", id);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? map(reader) : null;
    }

    public Task<IReadOnlyList<BatchFile>> ListFilesAsync(int owner, BatchCursor? after, int limit, CancellationToken cancellationToken = default) =>
        ListFilesAsync(owner, after, limit, false, null, cancellationToken);

    public Task<IReadOnlyList<BatchFile>> ListFilesAsync(int owner, BatchCursor? after, int limit, bool ascending,
        bool? inputs, CancellationToken cancellationToken = default)
    {
        var filter = inputs switch
        {
            true => " AND \"Purpose\" = 0",
            false => " AND \"Purpose\" IN (1, 2)",
            null => ""
        };
        return PageAsync(VisibleFiles + filter, owner, after, BatchOperations.FilePageSize(limit), ascending, BatchRows.File, cancellationToken);
    }

    public Task<IReadOnlyList<BatchJob>> ListJobsAsync(int owner, BatchCursor? after, int limit, CancellationToken cancellationToken = default) =>
        PageAsync(OwnedJobs, owner, after, BatchOperations.PageSize(limit), false, BatchRows.Job, cancellationToken);

    private async Task<IReadOnlyList<T>> PageAsync<T>(string query, int owner, BatchCursor? after, int limit, bool ascending,
        Func<NpgsqlDataReader, T> map, CancellationToken ct)
    {
        await using var cmd = source.CreateCommand(query);
        cmd.Parameters.AddWithValue("owner", owner);
        if (after is { } cursor)
        {
            cmd.CommandText += ascending
                ? " AND (\"CreatedAt\", \"Id\") > (@created, @id)"
                : " AND (\"CreatedAt\", \"Id\") < (@created, @id)";
            cmd.Parameters.AddWithValue("created", cursor.CreatedAt);
            cmd.Parameters.AddWithValue("id", cursor.Id);
        }
        cmd.CommandText += ascending
            ? " ORDER BY \"CreatedAt\", \"Id\" LIMIT @limit"
            : " ORDER BY \"CreatedAt\" DESC, \"Id\" DESC LIMIT @limit";
        cmd.Parameters.AddWithValue("limit", limit);
        return await ReadAsync(cmd, map, ct);
    }

    public async Task<IReadOnlyList<BatchItem>> ListItemsAsync(int owner, string jobId, int afterLine, int limit, CancellationToken cancellationToken = default)
    {
        await using var cmd = source.CreateCommand("""
            SELECT i.* FROM "BatchItems" i JOIN "BatchJobs" j ON j."Id" = i."JobId"
            WHERE j."VirtualKeyId" = @owner AND i."JobId" = @id AND i."LineNumber" > @line
            ORDER BY i."LineNumber" LIMIT @limit
            """);
        cmd.Parameters.AddWithValue("owner", owner);
        cmd.Parameters.AddWithValue("id", jobId);
        cmd.Parameters.AddWithValue("line", afterLine);
        cmd.Parameters.AddWithValue("limit", BatchOperations.PageSize(limit));
        return await ReadAsync(cmd, BatchRows.Item, cancellationToken);
    }

    public async Task<IReadOnlyList<BatchFile>> ListExpiredFilesAsync(int limit, CancellationToken cancellationToken = default)
    {
        await using var cmd = source.CreateCommand($"""
            SELECT f.* FROM "BatchFiles" f WHERE "DeletedAt" IS NULL AND "ExpiresAt" <= now()
                AND {BatchOperations.Unreferenced} ORDER BY "ExpiresAt", "Id" LIMIT @limit
            """);
        cmd.Parameters.AddWithValue("limit", BatchOperations.PageSize(limit));
        return await ReadAsync(cmd, BatchRows.File, cancellationToken);
    }

    public async Task<IReadOnlyList<BatchJob>> ListReconciliationAsync(int limit, CancellationToken cancellationToken = default)
    {
        await using var cmd = source.CreateCommand($"""
            SELECT * FROM "BatchJobs" WHERE {BatchOperations.Reconciliation} ORDER BY "UpdatedAt", "Id" LIMIT @limit
            """);
        cmd.Parameters.AddWithValue("limit", BatchOperations.PageSize(limit));
        return await ReadAsync(cmd, BatchRows.Job, cancellationToken);
    }

    private static async Task<IReadOnlyList<T>> ReadAsync<T>(NpgsqlCommand cmd, Func<NpgsqlDataReader, T> map, CancellationToken ct)
    {
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var rows = new List<T>();
        while (await reader.ReadAsync(ct)) rows.Add(map(reader));
        return rows;
    }

    private async Task<T> RunAsync<T>(Func<NpgsqlConnection, Task<T>> action, CancellationToken ct)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        return await action(connection);
    }

    public Task<bool> TryDeleteFileAsync(int owner, string id, CancellationToken cancellationToken = default) =>
        RunAsync(c => BatchOperations.DeleteAsync(c, owner, id, cancellationToken), cancellationToken);

    public Task<IReadOnlyList<string>> TombstoneOrphansAsync(IReadOnlyList<string> objectKeys, CancellationToken cancellationToken = default) =>
        RunAsync(c => BatchAdmission.TombstoneOrphansAsync(c, objectKeys, cancellationToken), cancellationToken);

    public async Task<bool> IsObjectDeletedAsync(string objectKey, CancellationToken cancellationToken = default)
    {
        await using var cmd = source.CreateCommand("""
            SELECT 1 FROM "BatchFiles" WHERE "ObjectKey" = @key AND "DeletedAt" IS NOT NULL
            """);
        cmd.Parameters.AddWithValue("key", objectKey);
        return await cmd.ExecuteScalarAsync(cancellationToken) != null;
    }

    public Task<bool> RequestCancellationAsync(int owner, string id, CancellationToken cancellationToken = default) =>
        RunAsync(c => BatchOperations.CancelAsync(c, owner, id, cancellationToken), cancellationToken);

    public Task<BatchJob?> TryClaimAsync(string worker, TimeSpan duration, CancellationToken cancellationToken = default) =>
        RunAsync(c => BatchOperations.ClaimAsync(c, worker, duration, cancellationToken), cancellationToken);

    public Task<BatchJob?> TryClaimReconciliationAsync(string id, string worker, TimeSpan duration, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return RunAsync(c => BatchOperations.ClaimAsync(c, worker, duration, cancellationToken, id), cancellationToken);
    }

    public Task<BatchFile?> GetLeasedFileAsync(BatchLease lease, string id, CancellationToken cancellationToken = default) =>
        RunAsync(c => BatchOperations.GetLeasedFileAsync(c, lease, id, cancellationToken), cancellationToken);

    public Task<bool> RenewAsync(BatchLease lease, TimeSpan duration, CancellationToken cancellationToken = default) =>
        RunAsync(c => BatchOperations.RenewAsync(c, lease, duration, cancellationToken), cancellationToken);

    public Task<bool> CheckpointAsync(BatchLease lease, BatchCheckpoint update, CancellationToken cancellationToken = default) =>
        RunAsync(c => BatchOperations.CheckpointAsync(c, lease, update, cancellationToken), cancellationToken);

    public Task<BatchWriteResult> RecordItemAsync(BatchLease lease, BatchItem result, CancellationToken cancellationToken = default) =>
        RunAsync(c => BatchOperations.RecordAsync(c, lease, result, cancellationToken), cancellationToken);

    public Task<BatchWriteResult> RecordItemAccountingAsync(BatchLease lease, string customId, decimal cost, int? requestLogId,
        CancellationToken cancellationToken = default) =>
        RunAsync(c => BatchOperations.RecordAccountingAsync(c, lease, customId, cost, requestLogId, cancellationToken), cancellationToken);

    public Task<BatchWriteResult> RecordBilledItemAsync(BatchLease lease, string customId, decimal cost, DateTime billedAt,
        CancellationToken ct = default) =>
        RunAsync(c => BatchBilling.RecordAsync(c, lease, customId, cost, billedAt, ct), ct);
}
