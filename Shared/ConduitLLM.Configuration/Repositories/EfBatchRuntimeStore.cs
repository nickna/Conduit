using ConduitLLM.Configuration.Entities;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ConduitLLM.Configuration.Repositories;

/// <summary>EF reference store. Share PostgreSQL locking and fencing with the native worker.</summary>
public sealed class EfBatchRuntimeStore(IDbContextFactory<ConduitDbContext> factory, IOptions<BatchAdmissionLimits>? options = null) : IBatchRuntimeStore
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
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken);
            var connection = (NpgsqlConnection)db.Database.GetDbConnection();
            if (!await _admission.CanAdmitJobAsync(connection, job, maxOutstandingJobs, cancellationToken))
                return false;
            if (!await BatchOperations.LockFileAsync(connection, job.VirtualKeyId, job.InputFileId, BatchFilePurpose.Input, cancellationToken))
                throw new InvalidOperationException("Batch input file is unavailable.");
            db.Add(job);
            await db.SaveChangesAsync(cancellationToken);
            await BatchBilling.ProtectOwnerAsync(connection, job, cancellationToken);
            await BatchOperations.InsertManifestAsync(connection, job.Id, items, cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return true;
        });
    }

    private static IQueryable<BatchFile> VisibleFiles(ConduitDbContext db, int owner) =>
        db.Set<BatchFile>().AsNoTracking().Where(f => f.VirtualKeyId == owner && f.DeletedAt == null && f.ExpiresAt > DateTime.UtcNow);

    public async Task<BatchFile?> GetFileAsync(int owner, string id, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return await VisibleFiles(db, owner).SingleOrDefaultAsync(f => f.Id == id, cancellationToken);
    }

    public async Task<BatchJob?> GetJobAsync(int owner, string id, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return await db.Set<BatchJob>().AsNoTracking().SingleOrDefaultAsync(j => j.VirtualKeyId == owner && j.Id == id, cancellationToken);
    }

    public async Task<BatchJob?> GetByIdempotencyKeyAsync(int owner, string hash, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hash);
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.BatchJobs.AsNoTracking().SingleOrDefaultAsync(j => j.VirtualKeyId == owner && j.IdempotencyKeyHash == hash, ct);
    }

    public Task<bool> TryAcquireProviderSlotAsync(int providerId, DateTime? blockedUntil, int minimumIntervalMilliseconds,
        CancellationToken ct = default) =>
        RunAsync(c => BatchAdmission.TryAcquireProviderSlotAsync(c, providerId, blockedUntil, minimumIntervalMilliseconds, ct), ct);

    public Task<IReadOnlyList<BatchFile>> ListFilesAsync(int owner, BatchCursor? after, int limit, CancellationToken cancellationToken = default) =>
        ListFilesAsync(owner, after, limit, false, null, cancellationToken);

    public async Task<IReadOnlyList<BatchFile>> ListFilesAsync(int owner, BatchCursor? after, int limit, bool ascending,
        bool? inputs, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var query = VisibleFiles(db, owner);
        if (inputs is { } input)
            query = input ? query.Where(f => f.Purpose == BatchFilePurpose.Input)
                : query.Where(f => f.Purpose == BatchFilePurpose.Output || f.Purpose == BatchFilePurpose.Error);
        if (after is { } cursor)
            query = ascending
                ? query.Where(f => f.CreatedAt > cursor.CreatedAt || (f.CreatedAt == cursor.CreatedAt && f.Id.CompareTo(cursor.Id) > 0))
                : query.Where(f => f.CreatedAt < cursor.CreatedAt || (f.CreatedAt == cursor.CreatedAt && f.Id.CompareTo(cursor.Id) < 0));
        var ordered = ascending ? query.OrderBy(f => f.CreatedAt).ThenBy(f => f.Id)
            : query.OrderByDescending(f => f.CreatedAt).ThenByDescending(f => f.Id);
        return await ordered.Take(BatchOperations.FilePageSize(limit)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<BatchJob>> ListJobsAsync(int owner, BatchCursor? after, int limit, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var query = db.Set<BatchJob>().AsNoTracking().Where(j => j.VirtualKeyId == owner);
        if (after is { } cursor)
            query = query.Where(j => j.CreatedAt < cursor.CreatedAt || (j.CreatedAt == cursor.CreatedAt && j.Id.CompareTo(cursor.Id) < 0));
        return await query.OrderByDescending(j => j.CreatedAt).ThenByDescending(j => j.Id)
            .Take(BatchOperations.PageSize(limit)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<BatchItem>> ListItemsAsync(int owner, string jobId, int afterLine, int limit, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return await db.Set<BatchItem>().AsNoTracking()
            .Where(i => i.JobId == jobId && i.LineNumber > afterLine &&
                db.Set<BatchJob>().Any(j => j.Id == i.JobId && j.VirtualKeyId == owner))
            .OrderBy(i => i.LineNumber).Take(BatchOperations.PageSize(limit)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<BatchFile>> ListExpiredFilesAsync(int limit, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return await db.Set<BatchFile>().AsNoTracking()
            .Where(f => f.DeletedAt == null && f.ExpiresAt <= DateTime.UtcNow &&
                !db.Set<BatchJob>().Any(j => j.VirtualKeyId == f.VirtualKeyId &&
                    (j.InputFileId == f.Id || j.OutputFileId == f.Id || j.ErrorFileId == f.Id) &&
                    (j.CompletedAt == null || j.Settlement != BatchSettlementState.Settled)))
            .OrderBy(f => f.ExpiresAt).ThenBy(f => f.Id).Take(BatchOperations.PageSize(limit)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<BatchJob>> ListReconciliationAsync(int limit, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return await db.Set<BatchJob>().AsNoTracking()
            .Where(j => j.State == BatchJobState.NeedsReconciliation || j.Settlement == BatchSettlementState.NeedsReconciliation)
            .OrderBy(j => j.UpdatedAt).ThenBy(j => j.Id).Take(BatchOperations.PageSize(limit)).ToListAsync(cancellationToken);
    }

    private async Task<T> RunAsync<T>(Func<NpgsqlConnection, Task<T>> action, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Database.OpenConnectionAsync(ct);
        return await action((NpgsqlConnection)db.Database.GetDbConnection());
    }

    public Task<bool> TryDeleteFileAsync(int owner, string id, CancellationToken cancellationToken = default) =>
        RunAsync(c => BatchOperations.DeleteAsync(c, owner, id, cancellationToken), cancellationToken);

    public Task<IReadOnlyList<string>> TombstoneOrphansAsync(IReadOnlyList<string> objectKeys, CancellationToken cancellationToken = default) =>
        RunAsync(c => BatchAdmission.TombstoneOrphansAsync(c, objectKeys, cancellationToken), cancellationToken);

    public async Task<bool> IsObjectDeletedAsync(string objectKey, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return await db.BatchFiles.AnyAsync(f => f.ObjectKey == objectKey && f.DeletedAt != null, cancellationToken);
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
