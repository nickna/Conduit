using ConduitLLM.Configuration.Entities;

using Npgsql;

namespace ConduitLLM.Admin.Services;

internal enum BatchCancelResult { Missing, Terminal, Requested }
internal interface IAdminBatchActions
{
    Task<BatchCancelResult> CancelAsync(string id, CancellationToken ct);
    Task<string?> FindDownloadAsync(string id, BatchFilePurpose purpose, CancellationToken ct);
}

internal sealed class AdminBatchActions(NpgsqlDataSource source) : IAdminBatchActions
{
    public async Task<BatchCancelResult> CancelAsync(string id, CancellationToken ct)
    {
        // This uses the same flag and wake-up as virtual-key cancellation. Suspended jobs
        // stay suspended and only the current worker can contact the original provider.
        await using var cmd = source.CreateCommand("""
            WITH requested AS (
                UPDATE "BatchJobs" SET "CancellationRequestedAt" = COALESCE("CancellationRequestedAt", now()),
                    "UpdatedAt" = CASE WHEN "CancellationRequestedAt" IS NULL THEN now() ELSE "UpdatedAt" END,
                    "NextActionAt" = CASE WHEN "CancellationRequestedAt" IS NULL AND "NextActionAt" IS NOT NULL
                        THEN now() ELSE "NextActionAt" END
                WHERE "Id" = @id AND "CompletedAt" IS NULL
                RETURNING "Id"
            )
            SELECT CASE WHEN EXISTS (SELECT 1 FROM requested) THEN 2
                WHEN EXISTS (SELECT 1 FROM "BatchJobs" WHERE "Id" = @id) THEN 1 ELSE 0 END
            """);
        cmd.Parameters.AddWithValue("id", id);
        return (BatchCancelResult)(int)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<string?> FindDownloadAsync(string id, BatchFilePurpose purpose, CancellationToken ct)
    {
        // The caller can select a role, never an object key, file id, or tenant. Check
        // the recorded relationship, owning key, purpose and expiry in one statement.
        await using var cmd = source.CreateCommand("""
            SELECT f."ObjectKey" FROM "BatchJobs" j
            JOIN "BatchFiles" f ON f."Id" = CASE @purpose WHEN 0 THEN j."InputFileId"
                WHEN 1 THEN j."OutputFileId" WHEN 2 THEN j."ErrorFileId" END
                AND f."VirtualKeyId" = j."VirtualKeyId" AND f."Purpose" = @purpose
            WHERE j."Id" = @id AND f."DeletedAt" IS NULL AND f."ExpiresAt" > clock_timestamp()
            """);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("purpose", (int)purpose);
        return (string?)await cmd.ExecuteScalarAsync(ct);
    }
}
