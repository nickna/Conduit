using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Persistence.Interfaces;

namespace ConduitLLM.Gateway.Services.Batches;

/// <summary>
/// Operator recovery after an ambiguous create. An upstream ID is a hint only. Require the
/// pinned account to confirm the exact uploaded file before restoring scheduled polling.
/// Never start a second inference operation, even when the lookup is inconclusive.
/// </summary>
internal sealed class BatchSubmissionRecovery(IBatchRuntimeStore store, IBatchProviderClientFactory clients,
    TimeProvider? clock = null)
{
    public async Task<bool> AttachAsync(string localId, string upstreamId, CancellationToken ct, BatchAttachment? audit = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(upstreamId);
        var job = await store.TryClaimReconciliationAsync(localId, "batch-recovery", TimeSpan.FromMinutes(1), ct);
        if (job == null) return false;
        var lease = new BatchLease(job.Id, job.LeaseToken!.Value);
        var attached = false;
        try
        {
            if (job.State != BatchJobState.NeedsReconciliation || job.ProviderInputFileId == null ||
                job.Settlement != BatchSettlementState.Reserved ||
                BatchProgress.FromJob(job).Resolution != null ||
                (job.ProviderJobId != null && job.ProviderJobId != upstreamId)) return false;
            var client = await clients.CreateForJobAsync(job, ct);
            var remote = await client.GetAsync(upstreamId, ct);
            if (remote.Id != upstreamId || remote.InputFileId != job.ProviderInputFileId ||
                (remote.Endpoint != null && remote.Endpoint != job.Endpoint) ||
                (remote.CompletionWindow != null && remote.CompletionWindow != job.CompletionWindow)) return false;

            var previous = BatchProgress.FromJob(job);
            var progress = previous with
            {
                Attempts = 0, Polls = 0, CancelSent = false,
                Attachment = audit ?? previous.Attachment,
                Errors = previous.Errors.Where(e => e.Code is not ("submission_unknown" or "unknown_status" or "reconciliation_required")).ToArray()
            };
            attached = await store.CheckpointAsync(lease, new(BatchJobState.Polling,
                (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime, ProviderJobId: upstreamId,
                ProgressJson: progress.Serialize()), ct);
            return attached;
        }
        finally
        {
            if (!attached && !ct.IsCancellationRequested)
                await store.CheckpointAsync(lease, new(job.State, null), ct);
        }
    }
}
