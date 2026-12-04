using ConduitLLM.Configuration.Entities;
using ConduitLLM.Persistence.Interfaces;
using Npgsql;
using NpgsqlTypes;

namespace ConduitLLM.Persistence.Npgsql;

public sealed class NpgsqlBatchRuntimeStore(NpgsqlDataSource source) : IBatchRuntimeStore
{
    public async Task CreateFileAsync(BatchFile file, CancellationToken cancellationToken = default)
    {
        if (file.DeletedAt != null) throw new ArgumentException("Cannot create a deleted file.", nameof(file));
        await using var cmd = source.CreateCommand("""
            INSERT INTO "BatchFiles" ("Id", "VirtualKeyId", "Purpose", "ObjectKey", "FileName", "SizeBytes", "CreatedAt", "ExpiresAt")
            VALUES (@id, @owner, @purpose, @key, @name, @size, @created, @expires)
            """);
        cmd.Parameters.AddWithValue("id", file.Id);
        cmd.Parameters.AddWithValue("owner", file.VirtualKeyId);
        cmd.Parameters.AddWithValue("purpose", (int)file.Purpose);
        cmd.Parameters.AddWithValue("key", file.ObjectKey);
        cmd.Parameters.AddWithValue("name", file.FileName);
        cmd.Parameters.AddWithValue("size", file.SizeBytes);
        cmd.Parameters.AddWithValue("created", file.CreatedAt);
        cmd.Parameters.AddWithValue("expires", file.ExpiresAt);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task CreateJobAsync(BatchJob job, IReadOnlyList<BatchItem> items, CancellationToken cancellationToken = default)
    {
        BatchOperations.ValidateAdmission(job, items);
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken);
        if (!await BatchOperations.LockFileAsync(connection, job.VirtualKeyId, job.InputFileId, BatchFilePurpose.Input, cancellationToken))
            throw new InvalidOperationException("Batch input file is unavailable.");
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO "BatchJobs" (
                "Id", "VirtualKeyId", "VirtualKeyGroupId", "InputFileId", "ModelAlias", "MappingId",
                "ProviderId", "ProviderType", "ProviderAccountGroup", "ProviderKeyCredentialId",
                "ProviderModel", "Endpoint", "CompletionWindow", "PricingJson", "BillingRequestId",
                "State", "Settlement", "ReservedAmount", "TotalCount", "CompletedCount", "FailedCount",
                "CreatedAt", "UpdatedAt", "NextActionAt")
            VALUES (@id, @owner, @group, @input, @alias, @mapping, @provider, @type, @account, @credential,
                @model, @endpoint, @window, @pricing, @billing, 0, 0, 0, @count, 0, 0, @created, @created, @due)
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
        cmd.Parameters.AddWithValue("model", job.ProviderModel);
        cmd.Parameters.AddWithValue("endpoint", job.Endpoint);
        cmd.Parameters.AddWithValue("window", job.CompletionWindow);
        cmd.Parameters.AddWithValue("pricing", NpgsqlDbType.Jsonb, job.PricingJson);
        cmd.Parameters.AddWithValue("billing", job.BillingRequestId);
        cmd.Parameters.AddWithValue("count", items.Count);
        cmd.Parameters.AddWithValue("created", job.CreatedAt);
        cmd.Parameters.AddWithValue("due", job.NextActionAt!.Value);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
        await BatchOperations.InsertManifestAsync(connection, job.Id, items, cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }

    private const string VisibleFiles = """
        SELECT * FROM "BatchFiles" WHERE "VirtualKeyId" = @owner AND "DeletedAt" IS NULL AND "ExpiresAt" > now()
        """;
    private const string OwnedJobs = """SELECT * FROM "BatchJobs" WHERE "VirtualKeyId" = @owner""";

    public Task<BatchFile?> GetFileAsync(int owner, string id, CancellationToken cancellationToken = default) =>
        GetAsync(VisibleFiles, owner, id, BatchRows.File, cancellationToken);

    public Task<BatchJob?> GetJobAsync(int owner, string id, CancellationToken cancellationToken = default) =>
        GetAsync(OwnedJobs, owner, id, BatchRows.Job, cancellationToken);

    private async Task<T?> GetAsync<T>(string query, int owner, string id, Func<NpgsqlDataReader, T> map, CancellationToken ct) where T : class
    {
        await using var cmd = source.CreateCommand(query + " AND \"Id\" = @id");
        cmd.Parameters.AddWithValue("owner", owner);
        cmd.Parameters.AddWithValue("id", id);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? map(reader) : null;
    }

    public Task<IReadOnlyList<BatchFile>> ListFilesAsync(int owner, BatchCursor? after, int limit, CancellationToken cancellationToken = default) =>
        PageAsync(VisibleFiles, owner, after, limit, BatchRows.File, cancellationToken);

    public Task<IReadOnlyList<BatchJob>> ListJobsAsync(int owner, BatchCursor? after, int limit, CancellationToken cancellationToken = default) =>
        PageAsync(OwnedJobs, owner, after, limit, BatchRows.Job, cancellationToken);

    private async Task<IReadOnlyList<T>> PageAsync<T>(string query, int owner, BatchCursor? after, int limit,
        Func<NpgsqlDataReader, T> map, CancellationToken ct)
    {
        await using var cmd = source.CreateCommand(query);
        cmd.Parameters.AddWithValue("owner", owner);
        if (after is { } cursor)
        {
            cmd.CommandText += " AND (\"CreatedAt\", \"Id\") < (@created, @id)";
            cmd.Parameters.AddWithValue("created", cursor.CreatedAt);
            cmd.Parameters.AddWithValue("id", cursor.Id);
        }
        cmd.CommandText += " ORDER BY \"CreatedAt\" DESC, \"Id\" DESC LIMIT @limit";
        return await ReadAsync(cmd, limit, map, ct);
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
        return await ReadAsync(cmd, limit, BatchRows.Item, cancellationToken);
    }

    public async Task<IReadOnlyList<BatchFile>> ListExpiredFilesAsync(int limit, CancellationToken cancellationToken = default)
    {
        await using var cmd = source.CreateCommand($"""
            SELECT f.* FROM "BatchFiles" f WHERE "DeletedAt" IS NULL AND "ExpiresAt" <= now()
                AND {BatchOperations.Unreferenced} ORDER BY "ExpiresAt", "Id" LIMIT @limit
            """);
        return await ReadAsync(cmd, limit, BatchRows.File, cancellationToken);
    }

    public async Task<IReadOnlyList<BatchJob>> ListReconciliationAsync(int limit, CancellationToken cancellationToken = default)
    {
        await using var cmd = source.CreateCommand($"""
            SELECT * FROM "BatchJobs" WHERE {BatchOperations.Reconciliation} ORDER BY "UpdatedAt", "Id" LIMIT @limit
            """);
        return await ReadAsync(cmd, limit, BatchRows.Job, cancellationToken);
    }

    private static async Task<IReadOnlyList<T>> ReadAsync<T>(NpgsqlCommand cmd, int limit, Func<NpgsqlDataReader, T> map, CancellationToken ct)
    {
        cmd.Parameters.AddWithValue("limit", BatchOperations.PageSize(limit));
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
}
