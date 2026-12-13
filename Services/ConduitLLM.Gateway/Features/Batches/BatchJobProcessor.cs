using System.Data.Common;
using System.Text.Json;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models.Batches;
using ConduitLLM.Persistence.Interfaces;

using Microsoft.Extensions.Options;

namespace ConduitLLM.Gateway.Services.Batches;

/// <summary>One durable step. A worker may create inference only after winning Ready -> Submitting.</summary>
internal sealed partial class BatchJobProcessor(IBatchRuntimeStore store, IBatchProviderClientFactory clients,
    BatchRoutingService routing, BatchResultIngestor results, IBatchBilling billing, IOptions<BatchWorkerOptions> options,
    ILogger<BatchJobProcessor> logger, TimeProvider? clock = null)
{
    private DateTime Now => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public async Task ProcessAsync(BatchJob job, BatchLease lease, CancellationToken ct)
    {
        var progress = BatchProgress.FromJob(job);
        try
        {
            if ((job.AccountFingerprint == null || job.MaximumOutputTokens == null || job.DefaultOutputTokens == null) &&
                !(job.CompletedAt.HasValue && progress.NoInvocation && job.Settlement != BatchSettlementState.Settled))
            {
                // Pre-migration jobs cannot safely infer their original account or pricing context.
                await SuspendAsync(job, lease, progress, ct);
                return;
            }
            switch (job.State)
            {
                case BatchJobState.Ready:
                    await DispatchAsync(job, lease, progress, ct);
                    break;
                case BatchJobState.Submitting:
                    // The former worker may still be waiting for a response. Never create here.
                    if (job.ProviderJobId == null) await SuspendAsync(job, lease, progress, ct);
                    else await SaveAsync(lease, new(BatchJobState.Polling, Now), ct);
                    break;
                case BatchJobState.Polling:
                    await PollAsync(job, lease, progress, ct);
                    break;
                case BatchJobState.Finalizing:
                    await FinalizeAsync(job, lease, progress, ct);
                    break;
                case BatchJobState.Completed or BatchJobState.Failed or BatchJobState.Cancelled or BatchJobState.Expired:
                    if (job.Settlement == BatchSettlementState.Settled) await CleanupAsync(job, lease, progress, ct);
                    else await SettleAsync(job, lease, progress, ct);
                    break;
            }
        }
        catch (BatchLeaseLostException) { /* A newer claim owns recovery. */ }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // A checkpoint may have committed even when its acknowledgement was lost.
            // Always base recovery on the current fenced state, especially after create.
            var current = await store.GetJobAsync(job.VirtualKeyId, job.Id, ct);
            if (current?.LeaseToken != lease.Token) return;
            logger.LogWarning("Batch {BatchId} encountered {FailureType} in {State}", job.Id, ex.GetType().Name, current.State);
            await RecoverAsync(current, lease, BatchProgress.FromJob(current), ex, ct);
        }
    }

    private async Task SaveAsync(BatchLease lease, BatchCheckpoint checkpoint, CancellationToken ct)
    {
        if (await store.CheckpointAsync(lease, checkpoint, ct)) return;
        // A live claim can also be rejected for inconsistent file IDs, evidence or
        // settlement totals. Surface that conflict instead of replaying it forever.
        if (!await store.RenewAsync(lease, TimeSpan.FromMinutes(1), ct)) throw new BatchLeaseLostException();
        throw new InvalidDataException("The durable batch checkpoint conflicts with recorded evidence.");
    }

    private async Task SaveIdentityAsync(BatchLease lease, BatchCheckpoint checkpoint, CancellationToken ct)
    {
        // Keep a newly returned provider ID through a short database outage. Retry only
        // the fenced database write. If it already committed, the lease will be gone.
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                await SaveAsync(lease, checkpoint, ct);
                return;
            }
            catch (Exception ex) when (attempt < 3 && ex is DbException or IOException or TimeoutException)
            {
                await Task.Delay(TimeSpan.FromSeconds(1 << attempt), ct);
            }
        }
    }

    private async Task DispatchAsync(BatchJob job, BatchLease lease, BatchProgress progress, CancellationToken ct)
    {
        if (job.CancellationRequestedAt != null)
        {
            await StopBeforeInferenceAsync(lease, progress, true, ct);
            return;
        }
        if (!await AllowProviderAsync(job, lease, job.ProviderInputFileId != null, ct)) return;
        var client = await clients.CreateForJobAsync(job, ct);
        if (job.ProviderInputFileId == null)
        {
            await using var file = BatchTemporaryFile.Open();
            await using var hold = await billing.BeginAsync(job, lease, ct);
            var prepared = await routing.RewriteForWorkerAsync(job, lease, file, hold.ObserveAsync, ct);
            var amount = await hold.ReserveAsync(ct);
            file.Position = 0;
            var uploaded = await client.UploadAsync(file, prepared.File.Bytes, ct);
            await SaveIdentityAsync(lease, new(BatchJobState.Ready, Now, ProviderInputFileId: uploaded.Id,
                Settlement: BatchSettlementState.Reserved, ReservedAmount: amount,
                ProgressJson: (progress with { UploadBytes = prepared.File.Bytes, Attempts = 0 }).Serialize()), ct);
            return;
        }

        if (job.Settlement != BatchSettlementState.Reserved || progress.UploadBytes <= 0)
            throw new BatchDispatchDeniedException();
        var metadata = job.MetadataJson == null ? null :
            JsonSerializer.Deserialize(job.MetadataJson, BatchWorkerJsonContext.Default.DictionaryStringString);
        var submission = new BatchSubmission(job.ProviderInputFileId, job.ProviderModel, true, progress.UploadBytes,
            job.TotalCount, job.Endpoint, job.CompletionWindow, metadata);
        if (!await store.CheckpointAsync(lease, new(BatchJobState.Submitting, Now,
            MaxConcurrentSubmissions: client.Capabilities.MaxConcurrentBatches), ct))
        {
            // Capacity, a concurrent cancellation, or loss of the lease. Only the first
            // two can still write. A pending cancellation wakes this checkpoint immediately.
            await SaveAsync(lease, new(BatchJobState.Ready, Now.AddSeconds(15)), ct);
            return;
        }

        try { await billing.MarkStartedAsync(job, lease, ct); }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is not BatchLeaseLostException)
        {
            // We own this transition and have not called create. Even if Redis lost the
            // acknowledgement for its start marker, we have definitive non-invocation evidence.
            logger.LogWarning("Batch {BatchId} stopped before provider submission ({FailureType})", job.Id, ex.GetType().Name);
            await StopBeforeInferenceAsync(lease, progress, false, ct);
            return;
        }
        var current = await store.GetJobAsync(job.VirtualKeyId, job.Id, ct);
        if (current?.LeaseToken != lease.Token || !await store.RenewAsync(lease, TimeSpan.FromMinutes(1), ct))
            throw new BatchLeaseLostException();
        if (current.CancellationRequestedAt != null)
        {
            await StopBeforeInferenceAsync(lease, progress, true, ct);
            return;
        }

        BatchProviderJob remote;
        try { remote = await client.CreateAsync(submission, ct); }
        catch (BatchProviderException ex) when (ex.Kind == BatchFailureKind.Rejected)
        {
            await ThrottleAsync(job, ex, ct);
            await StopBeforeInferenceAsync(lease, progress, false, ct);
            return;
        }
        await SaveRemoteAsync(job, lease, progress, remote, ct);
    }

    private Task StopBeforeInferenceAsync(BatchLease lease, BatchProgress progress, bool cancelled, CancellationToken ct)
    {
        if (!cancelled) progress = progress.Error("submission_rejected", "The batch could not be submitted.");
        return SaveAsync(lease, new(cancelled ? BatchJobState.Cancelled : BatchJobState.Failed, Now,
            ProgressJson: (progress with { NoInvocation = true, Attempts = 0 }).Serialize()), ct);
    }

    private async Task PollAsync(BatchJob job, BatchLease lease, BatchProgress progress, CancellationToken ct)
    {
        if (!await AllowProviderAsync(job, lease, false, ct)) return;
        var client = await clients.CreateForJobAsync(job, ct);
        BatchProviderJob remote;
        if (job.CancellationRequestedAt != null && !progress.CancelSent)
        {
            try { remote = await client.CancelAsync(job.ProviderJobId!, ct); }
            catch (BatchProviderException ex)
            {
                // Cancellation can race completion or lose its acknowledgement. Poll before
                // trying again, even when the provider rejected the cancellation.
                await ThrottleAsync(job, ex, ct);
                await SaveAsync(lease, new(job.State, Now.AddSeconds(5), CancellationObserved: true,
                    ProgressJson: (progress with { CancelSent = true }).Serialize()), ct);
                return;
            }
            progress = progress with { CancelSent = true };
        }
        else
        {
            remote = await client.GetAsync(job.ProviderJobId!, ct);
            progress = progress with { CancelSent = remote.Status == BatchProviderStatus.Cancelling };
        }
        await SaveRemoteAsync(job, lease, progress, remote, ct);
    }

    private async Task SaveRemoteAsync(BatchJob job, BatchLease lease, BatchProgress progress, BatchProviderJob remote, CancellationToken ct)
    {
        if ((job.ProviderJobId != null && remote.Id != job.ProviderJobId) ||
            (remote.InputFileId != null && remote.InputFileId != job.ProviderInputFileId))
            throw new InvalidDataException("Provider returned an unrelated batch.");

        var now = Now;
        var status = remote.Status switch
        {
            BatchProviderStatus.Validating => "validating", BatchProviderStatus.InProgress => "in_progress",
            BatchProviderStatus.Finalizing => "finalizing", BatchProviderStatus.Cancelling => "cancelling",
            BatchProviderStatus.Completed => "completed", BatchProviderStatus.Failed => "failed",
            BatchProviderStatus.Cancelled => "cancelled", BatchProviderStatus.Expired => "expired",
            _ => null
        };
        var polls = status == progress.Status ? Math.Min(10, progress.Polls + 1) : 0;
        var updated = progress with
        {
            Status = status, TerminalStatus = remote.IsTerminal ? status : null, Attempts = 0, Polls = polls,
            InProgressAt = progress.InProgressAt ?? (status == "in_progress" ? now : null),
            FinalizingAt = progress.FinalizingAt ?? (remote.IsTerminal || status == "finalizing" ? now : null),
            CancellingAt = progress.CancellingAt ?? (status == "cancelling" ? now : null),
            ExpiresAt = remote.ExpiresAt?.UtcDateTime ?? progress.ExpiresAt,
            // Interim poll counts are not authoritative evidence when a terminal reply omits them.
            CompletedCount = remote.CompletedCount ?? (remote.IsTerminal ? null : progress.CompletedCount),
            FailedCount = remote.FailedCount ?? (remote.IsTerminal ? null : progress.FailedCount),
            Errors = progress.Errors.Concat(remote.Errors.Select(BatchResultIngestor.SafeError)).Distinct().ToArray()
        };
        var state = remote.IsTerminal ? BatchJobState.Finalizing : BatchJobState.Polling;
        DateTime? next = remote.IsTerminal ? now : now.AddSeconds(Math.Min(300, 5 << polls));
        if (status == null && polls >= 5)
        {
            state = BatchJobState.NeedsReconciliation;
            next = null;
            updated = updated.Error("unknown_status", "The provider repeatedly returned an unknown batch status.");
        }
        await SaveIdentityAsync(lease, new(state, next,
            ProviderJobId: remote.Id, ProviderOutputFileId: remote.OutputFileId, ProviderErrorFileId: remote.ErrorFileId,
            CancellationObserved: job.CancellationRequestedAt != null, ProgressJson: updated.Serialize()), ct);
        if (remote.Status == BatchProviderStatus.Failed) BatchWorkerMetrics.FailedJob(job.ProviderType);
    }
}
