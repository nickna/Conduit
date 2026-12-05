using ConduitLLM.Configuration.Entities;

namespace ConduitLLM.Persistence.Interfaces;

public readonly record struct BatchCursor(DateTime CreatedAt, string Id);
public readonly record struct BatchLease(string JobId, Guid Token);
public enum BatchWriteResult { Applied, AlreadyApplied, Conflict, LeaseLost, Missing }

/// <summary>Per-key admission ceilings. Outstanding jobs include terminal jobs awaiting settlement.</summary>
public sealed class BatchAdmissionLimits
{
    public long MaxStoredBytesPerKey { get; set; } = 1_000_000_000;
    public int MaxFilesPerKey { get; set; } = 100;
    public int MaxOutstandingJobsPerKey { get; set; } = 20;
}

/// <summary>
/// Changes permitted at a worker checkpoint. Null provider/file IDs preserve existing values.
/// NextActionAt is the durable dispatch schedule. A checkpoint releases the claim except
/// when entering Submitting. Only the worker that successfully commits that transition may
/// create a remote job, using the retained lease to record the response. A reclaimed
/// Submitting job must recover the remote identity or suspend for reconciliation.
/// Set CancellationObserved only after handling a pending cancellation request.
/// Null progress preserves the previous snapshot. New output and error files become
/// visible with their job references only if this checkpoint commits under the lease.
/// MaxConcurrentSubmissions limits the transition into Submitting across replicas.
/// Settled terminal jobs can remain scheduled until upstream cleanup finishes.
/// </summary>
public sealed record BatchCheckpoint(
    BatchJobState State, DateTime? NextActionAt,
    string? ProviderInputFileId = null, string? ProviderJobId = null,
    string? ProviderOutputFileId = null, string? ProviderErrorFileId = null,
    string? OutputFileId = null, string? ErrorFileId = null,
    BatchSettlementState? Settlement = null, decimal? ReservedAmount = null,
    decimal? SettledAmount = null, DateTime? BilledAt = null, bool CancellationObserved = false,
    string? ProgressJson = null, BatchFile? OutputFile = null, BatchFile? ErrorFile = null,
    int? MaxConcurrentSubmissions = null);

/// <summary>Owner-scoped reads and fenced worker operations for native inference batches.</summary>
public interface IBatchRuntimeStore
{
    Task CreateFileAsync(BatchFile file, CancellationToken cancellationToken = default);
    /// <summary>
    /// Return false when admitting an input would exceed either the supplied or configured limits.
    /// Count all retained files, including expired files. Server-generated output and error files
    /// can finish admitted work even at capacity and count toward later input admissions.
    /// Reusing a local ID or object key throws InvalidOperationException, including after deletion.
    /// </summary>
    Task<bool> TryCreateFileAsync(BatchFile file, long maxStoredBytes, int maxOutstandingFiles, CancellationToken cancellationToken = default);
    Task<BatchFile?> GetFileAsync(int owner, string id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<BatchFile>> ListFilesAsync(int owner, BatchCursor? after, int limit, CancellationToken cancellationToken = default);
    /// <summary>Use inputs=true for uploads, false for results and errors, or null for all visible files.</summary>
    Task<IReadOnlyList<BatchFile>> ListFilesAsync(int owner, BatchCursor? after, int limit, bool ascending, bool? inputs,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<BatchFile>> ListExpiredFilesAsync(int limit, CancellationToken cancellationToken = default);
    /// <summary>Commit a tombstone before deleting the private object. Active jobs block deletion.</summary>
    Task<bool> TryDeleteFileAsync(int owner, string id, CancellationToken cancellationToken = default);
    /// <summary>Storage cleanup can retry a failed purge by checking a listed object's permanent tombstone.</summary>
    Task<bool> IsObjectDeletedAsync(string objectKey, CancellationToken cancellationToken = default);
    /// <summary>
    /// Check up to 500 private objects after the upload grace period. Permanently fence
    /// unregistered keys against admission. Only returned keys are safe to delete.
    /// </summary>
    Task<IReadOnlyList<string>> TombstoneOrphansAsync(IReadOnlyList<string> objectKeys, CancellationToken cancellationToken = default);

    /// <summary>Atomically admit a ready job with its pending manifest and schedule its first claim.</summary>
    Task CreateJobAsync(BatchJob job, IReadOnlyList<BatchItem> items, CancellationToken cancellationToken = default);
    /// <summary>Return false at the job limit or on a duplicate owner-scoped key. Re-read the key to compare payloads.</summary>
    Task<bool> TryCreateJobAsync(BatchJob job, IReadOnlyList<BatchItem> items, int maxOutstandingJobs,
        CancellationToken cancellationToken = default);
    Task<BatchJob?> GetJobAsync(int owner, string id, CancellationToken cancellationToken = default);
    Task<BatchJob?> GetByIdempotencyKeyAsync(int owner, string hash, CancellationToken ct = default);
    /// <summary>Acquire a due provider slot, or extend its cooldown without acquiring when blockedUntil is supplied.</summary>
    Task<bool> TryAcquireProviderSlotAsync(int providerId, DateTime? blockedUntil, int minimumIntervalMilliseconds,
        CancellationToken ct = default);
    Task<IReadOnlyList<BatchJob>> ListJobsAsync(int owner, BatchCursor? after, int limit, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<BatchItem>> ListItemsAsync(int owner, string jobId, int afterLine, int limit, CancellationToken cancellationToken = default);
    Task<bool> RequestCancellationAsync(int owner, string id, CancellationToken cancellationToken = default);

    /// <summary>Claim one due job using database time. Every acquisition issues a fresh token, including recovery by the same worker.</summary>
    Task<BatchJob?> TryClaimAsync(string worker, TimeSpan duration, CancellationToken cancellationToken = default);
    /// <summary>Operator recovery for suspended jobs. Reuses the same fencing rules as scheduled work.</summary>
    Task<IReadOnlyList<BatchJob>> ListReconciliationAsync(int limit, CancellationToken cancellationToken = default);
    Task<BatchJob?> TryClaimReconciliationAsync(string id, string worker, TimeSpan duration, CancellationToken cancellationToken = default);
    /// <summary>Read a file pinned by this live claim, even after the public retention window expires.</summary>
    Task<BatchFile?> GetLeasedFileAsync(BatchLease lease, string id, CancellationToken cancellationToken = default);
    Task<bool> RenewAsync(BatchLease lease, TimeSpan duration, CancellationToken cancellationToken = default);
    Task<bool> CheckpointAsync(BatchLease lease, BatchCheckpoint update, CancellationToken cancellationToken = default);
    Task<BatchWriteResult> RecordItemAsync(BatchLease lease, BatchItem result, CancellationToken cancellationToken = default);
    /// <summary>Fill missing accounting evidence for a final item without replacing values or counting the item again.</summary>
    Task<BatchWriteResult> RecordItemAccountingAsync(BatchLease lease, string customId, decimal cost, int? requestLogId,
        CancellationToken cancellationToken = default);
    /// <summary>
    /// Atomically log a final item from its persisted evidence and attach its rounded charge.
    /// The first billing timestamp applies to every item and to subsequent settlement retries.
    /// </summary>
    Task<BatchWriteResult> RecordBilledItemAsync(BatchLease lease, string customId, decimal cost, DateTime billedAt,
        CancellationToken ct = default);
}
