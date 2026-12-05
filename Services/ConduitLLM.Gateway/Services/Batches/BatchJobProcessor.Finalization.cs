using System.Net;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Providers.Batches;

namespace ConduitLLM.Gateway.Services.Batches;

internal sealed partial class BatchJobProcessor
{
    private static BatchJobState? RecordedTerminal(BatchJob job, BatchProgress progress) =>
        string.IsNullOrWhiteSpace(job.ProviderJobId) ? null : progress.TerminalStatus switch
        {
            "completed" => BatchJobState.Completed,
            "failed" => BatchJobState.Failed,
            "cancelled" => BatchJobState.Cancelled,
            "expired" => BatchJobState.Expired,
            _ => null
        };

    // Older workers suspended the entire job even after observing a terminal provider
    // response. Restore that outcome locally so an operator can account for missing rows
    // even if the upstream job and files have since expired.
    internal static async Task<(BatchJob Job, BatchLease Lease)> RestoreTerminalAsync(
        IBatchRuntimeStore store, BatchJob job, BatchLease lease, CancellationToken ct)
    {
        if (job.State != BatchJobState.NeedsReconciliation ||
            RecordedTerminal(job, BatchProgress.FromJob(job)) is not { } terminal) return (job, lease);
        if (lease.JobId != job.Id || lease.Token != job.LeaseToken ||
            !await store.CheckpointAsync(lease, new(terminal, null, Settlement: BatchSettlementState.NeedsReconciliation), ct))
            throw new BatchLeaseLostException();

        // Checkpoint releases the lease. A racing operator may have already taken over.
        var restored = await store.TryClaimReconciliationAsync(job.Id, "batch-accounting-recovery", TimeSpan.FromMinutes(1), ct);
        if (restored?.LeaseToken is not { } token || restored.VirtualKeyId != job.VirtualKeyId ||
            restored.State != terminal || restored.Settlement != BatchSettlementState.NeedsReconciliation)
            throw new BatchLeaseLostException();
        return (restored, new(restored.Id, token));
    }

    private async Task FinalizeAsync(BatchJob job, BatchLease lease, BatchProgress progress, CancellationToken ct)
    {
        if (!await AllowProviderAsync(job, lease, false, ct)) return;
        var terminal = RecordedTerminal(job, progress) ?? throw new InvalidDataException("Missing provider outcome.");
        var client = await clients.CreateForJobAsync(job, ct);
        var result = await results.IngestAsync(job, lease, client, progress, ct);
        var updated = progress with { Errors = result.Errors, Attempts = 0 };
        if (result.NeedsReconciliation) updated = await CaptureAsync(job, lease, updated, ct);
        await SaveAsync(lease, new(terminal, result.NeedsReconciliation ? null : Now,
            Settlement: result.NeedsReconciliation ? BatchSettlementState.NeedsReconciliation : null,
            OutputFile: result.OutputFile, ErrorFile: result.ErrorFile, ProgressJson: updated.Serialize()), ct);
    }

    private async Task SettleAsync(BatchJob job, BatchLease lease, BatchProgress progress, CancellationToken ct)
    {
        if (progress.NoInvocation)
        {
            // Finalize the manifest even for local cancellation. Interrupted passes skip
            // durable outcomes, and the billing implementation releases any uncheckpointed hold.
            int line = 0;
            while (true)
            {
                var items = await store.ListItemsAsync(job.VirtualKeyId, job.Id, line, 1000, ct);
                if (items.Count == 0) break;
                foreach (var item in items)
                {
                    line = item.LineNumber;
                    if (item.Outcome != BatchItemOutcome.Pending) continue;
                    item.Outcome = job.State == BatchJobState.Cancelled ? BatchItemOutcome.Cancelled : BatchItemOutcome.Failed;
                    var written = await store.RecordItemAsync(lease, item, ct);
                    BatchWorkerMetrics.Item(job.ProviderType, item.Outcome, written);
                    if (written == BatchWriteResult.LeaseLost) throw new BatchLeaseLostException();
                    if (written is not (BatchWriteResult.Applied or BatchWriteResult.AlreadyApplied))
                        throw new InvalidDataException("Conflicting batch item.");
                }
            }
        }
        var current = await store.GetJobAsync(job.VirtualKeyId, job.Id, ct);
        if (current?.LeaseToken != lease.Token) throw new BatchLeaseLostException();
        var settlement = await billing.SettleAsync(current, lease, progress.NoInvocation, ct);
        if (settlement == null)
        {
            await SuspendAsync(job, lease, progress, ct);
            return;
        }
        var cleanup = options.Value.DeleteProviderFiles && job.AccountFingerprint != null && job.ProviderInputFileId != null &&
            BatchProviderCatalog.Get(job.ProviderType).SupportsFileDeletion;
        DateTime? due = cleanup ? (job.CompletedAt ?? Now).AddHours(options.Value.ProviderRetentionHours) : null;
        await SaveAsync(lease, new(job.State, due, Settlement: BatchSettlementState.Settled,
            SettledAmount: settlement.Amount, BilledAt: settlement.BilledAt, CancellationObserved: true,
            ProgressJson: (progress with { Attempts = 0 }).Serialize()), ct);
    }

    private async Task CleanupAsync(BatchJob job, BatchLease lease, BatchProgress progress, CancellationToken ct)
    {
        if (options.Value.DeleteProviderFiles && BatchProviderCatalog.Get(job.ProviderType).SupportsFileDeletion)
        {
            if (!await AllowProviderAsync(job, lease, false, ct)) return;
            var client = await clients.CreateForJobAsync(job, ct);
            var ids = new[] { job.ProviderInputFileId, job.ProviderOutputFileId, job.ProviderErrorFileId };
            foreach (var id in ids.OfType<string>().Distinct(StringComparer.Ordinal))
            {
                try { await client.DeleteFileAsync(id, ct); }
                catch (BatchProviderException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
                {
                    // A prior attempt may have removed the file before losing its lease.
                }
            }
        }
        await SaveAsync(lease, new(job.State, null, ProgressJson: progress.Serialize()), ct);
    }

    private async Task<bool> AllowProviderAsync(BatchJob job, BatchLease lease, bool creating, CancellationToken ct)
    {
        var hourly = BatchProviderCatalog.Get(job.ProviderType).MaxBatchesPerHour;
        int interval = creating && hourly is > 0 ? (int)Math.Ceiling(3_600_000d / hourly.Value) : 100;
        if (await store.TryAcquireProviderSlotAsync(job.ProviderId, null, interval, ct)) return true;
        await SaveAsync(lease, new(job.State, Now.AddSeconds(Random.Shared.Next(2, 6)), CancellationObserved: true), ct);
        return false;
    }

    private async Task ThrottleAsync(BatchJob job, BatchProviderException ex, CancellationToken ct)
    {
        BatchWorkerMetrics.FailedOperation(job.ProviderType, ex.Kind);
        if (ex.StatusCode != HttpStatusCode.TooManyRequests && ex.RetryAfter == null) return;
        await store.TryAcquireProviderSlotAsync(job.ProviderId, Now + (ex.RetryAfter ?? TimeSpan.FromSeconds(30)), 0, ct);
    }

    private async Task RecoverAsync(BatchJob job, BatchLease lease, BatchProgress progress, Exception failure, CancellationToken ct)
    {
        if (failure is BatchProviderException upstream) await ThrottleAsync(job, upstream, ct);
        if (failure is BatchDispatchDeniedException ||
            (job.State == BatchJobState.Ready && (progress.Attempts >= 9 ||
                failure is BatchInputException or InvalidDataException or BatchProviderException { Kind: BatchFailureKind.Rejected })))
        {
            await StopBeforeInferenceAsync(lease, progress, false, ct);
            return;
        }
        if (job.State == BatchJobState.Submitting ||
            (job.Settlement != BatchSettlementState.Settled &&
                (failure is InvalidDataException or BatchProviderException { Kind: BatchFailureKind.InvalidResponse } ||
                 progress.Attempts >= 9)))
        {
            await SuspendAsync(job, lease, progress, ct);
            return;
        }

        var attempts = Math.Min(10, progress.Attempts + 1);
        var delay = TimeSpan.FromSeconds(Math.Min(1800, 2 << attempts) + Random.Shared.Next(4));
        if (failure is BatchProviderException { RetryAfter: { } retry } && retry > delay) delay = retry;
        await SaveAsync(lease, new(job.State, Now + delay, CancellationObserved: job.CancellationRequestedAt != null,
            ProgressJson: (progress with { Attempts = attempts }).Serialize()), ct);
    }

    private async Task SuspendAsync(BatchJob job, BatchLease lease, BatchProgress progress, CancellationToken ct)
    {
        if (job.Settlement == BatchSettlementState.Reserved && job.AccountFingerprint != null && !progress.NoInvocation)
        {
            try { progress = await CaptureAsync(job, lease, progress, ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is not BatchLeaseLostException)
            {
                // Suspending must not depend on Redis being reachable. Keep the database
                // reservation and all evidence intact. Never release or invent a receipt.
                progress = progress.Error("batch_hold_unverified", "The batch reservation requires verification.");
            }
        }
        var uncertain = job.State == BatchJobState.Submitting;
        var error = uncertain
            ? progress.Error("submission_unknown", "The upstream submission could not be confirmed. Reconciliation is required.")
            : progress.Error("reconciliation_required", "The batch requires reconciliation.");
        var terminal = job.CompletedAt != null ? job.State :
            job.State == BatchJobState.Finalizing ? RecordedTerminal(job, progress) : null;
        await SaveAsync(lease, new(terminal ?? BatchJobState.NeedsReconciliation, null,
            Settlement: terminal.HasValue ? BatchSettlementState.NeedsReconciliation : null, ProgressJson: error.Serialize()), ct);
    }

    private async Task<BatchProgress> CaptureAsync(BatchJob job, BatchLease lease, BatchProgress progress, CancellationToken ct)
    {
        try { return progress with { ConfirmedCharge = await billing.CaptureUncertainAsync(job, lease, ct) }; }
        catch (BatchHoldConflictException ex)
        {
            return (progress with { ConfirmedCharge = ex.Known })
                .Error("batch_hold_unverified", "The batch reservation requires verification.");
        }
    }
}
