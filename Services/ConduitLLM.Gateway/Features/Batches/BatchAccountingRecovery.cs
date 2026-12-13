using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;

using Microsoft.Extensions.Options;

namespace ConduitLLM.Gateway.Services.Batches;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record BatchResolutionPlan(string JobId, int VirtualKeyId, string Actor, string Evidence,
    decimal? Total, bool NoInvocation, BatchLineDecision[] Rows);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record BatchLineDecision(int Line, string Outcome, decimal Cost);
internal sealed record BatchResolutionIntent(string Digest, string Actor, string Executor, string Evidence,
    decimal Total, bool NoInvocation, DateTime ApprovedAt);
internal sealed record BatchAttachment(string Actor, string Evidence, DateTime VerifiedAt, string? Executor = null);

/// <summary>Local operator tooling only. Never accept a resolution plan from a virtual-key request.</summary>
internal sealed class BatchAccountingRecovery(IBatchRuntimeStore store, IBatchJobSpendService spend,
    IOptions<BatchWorkerOptions> options, TimeProvider? clock = null)
{
    private DateTime Now => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public async Task<BatchJob> ResolveAsync(BatchResolutionPlan plan, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(plan.JobId) || plan.VirtualKeyId <= 0 || !ValidText(plan.Actor, 128) ||
            !ValidText(plan.Evidence, 2048) || plan.Total == null || !Money(plan.Total.Value) ||
            plan.Rows == null || plan.Rows.Length > 50_000 ||
            plan.Rows.Any(r => r == null || r.Line <= 0 || !Money(r.Cost) || r.Cost > BatchAmountLimits.MaxItem) ||
            plan.Rows.Select(r => r.Line).Distinct().Count() != plan.Rows.Length)
            throw new InvalidDataException("Invalid operator identity, evidence, total or row decisions.");

        plan = plan with { Rows = plan.Rows.OrderBy(r => r.Line).ToArray() };
        var hash = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(plan,
            BatchWorkerJsonContext.Default.BatchResolutionPlan)));
        var existing = await store.GetJobAsync(plan.VirtualKeyId, plan.JobId, ct);
        if (existing == null) throw new InvalidOperationException("No batch for this virtual key.");
        if (existing.Settlement == BatchSettlementState.Settled)
        {
            if (BatchProgress.FromJob(existing).Resolution?.Digest == hash) return existing;
            throw new InvalidOperationException("The batch was already settled.");
        }

        var (job, lease) = await ClaimAsync(plan, ct);
        try
        {
            (job, lease) = await BatchJobProcessor.RestoreTerminalAsync(store, job, lease, ct);
            var progress = BatchProgress.FromJob(job);
            if (progress.Resolution is { } previous && previous.Digest != hash)
                throw new InvalidOperationException("A different resolution plan is already pinned. Replay the approved plan.");
            if (job.CompletedAt == null && (!plan.NoInvocation || job.State != BatchJobState.NeedsReconciliation))
                throw new InvalidOperationException("Verify and attach the provider job before settling its usage.");
            if (plan.NoInvocation && (plan.Total != 0 || plan.Rows.Length != 0 ||
                job.ProviderJobId != null || (job.CompletedAt != null && !progress.NoInvocation)))
                throw new InvalidOperationException("Non-invocation requires evidence of no remote job and a zero total.");
            if (!plan.NoInvocation && job.Settlement != BatchSettlementState.NeedsReconciliation)
                throw new InvalidOperationException("The batch does not need settlement reconciliation.");
            var prices = plan.NoInvocation ? null : BatchBilling.FrozenPricing(job);
            var rows = plan.Rows.ToDictionary(r => r.Line);
            var time = BatchBilling.BillingTime(job);

            // Validate every line and the exact cumulative debit before authorizing any change.
            await VisitAsync(job, lease, plan, prices, rows, time, apply: false, ct);
            if (progress.Resolution == null)
            {
                progress = progress with
                {
                    Resolution = new(hash, plan.Actor, Environment.UserName, plan.Evidence, plan.Total!.Value, plan.NoInvocation, Now)
                };
                if (!await store.CheckpointAsync(lease, new(job.State, null, ProgressJson: progress.Serialize()), ct))
                    throw new BatchLeaseLostException();
                (job, lease) = await ClaimAsync(plan, ct);
                progress = BatchProgress.FromJob(job);
                if (progress.Resolution?.Digest != hash) throw new InvalidOperationException("Resolution changed.");
            }
            await VisitAsync(job, lease, plan, prices, rows, time, apply: true, ct);
            if (!await store.RenewAsync(lease, TimeSpan.FromMinutes(1), ct)) throw new BatchLeaseLostException();
            decimal amount = plan.Total!.Value;
            if (plan.NoInvocation)
            {
                if (!await spend.ReleaseAsync(job, ct)) throw new InvalidOperationException("The original hold conflicts with this resolution.");
            }
            else if (!BatchBilling.Matches(await spend.SettleAsync(job, amount, time, ct, reconciled: true), amount))
                throw new InvalidOperationException("The ledger conflicts with the approved amount.");

            var state = job.CompletedAt == null ? BatchJobState.Failed : job.State;
            var cleanup = options.Value.DeleteProviderFiles && job.AccountFingerprint != null && job.ProviderInputFileId != null &&
                Providers.Batches.BatchProviderCatalog.Get(job.ProviderType).SupportsFileDeletion;
            var next = cleanup ? (job.CompletedAt ?? Now).AddHours(options.Value.ProviderRetentionHours) : (DateTime?)null;
            progress = progress with { ConfirmedCharge = amount, NoInvocation = plan.NoInvocation };
            if (!await store.CheckpointAsync(lease, new(state, next, Settlement: BatchSettlementState.Settled,
                SettledAmount: amount, BilledAt: time, CancellationObserved: true, ProgressJson: progress.Serialize()), ct))
                throw new InvalidOperationException("Resolution checkpoint was not confirmed. Replay the approved plan.");
            return (await store.GetJobAsync(job.VirtualKeyId, job.Id, ct))!;
        }
        finally
        {
            // Release a still-held operator claim on validation failure. A successful
            // checkpoint already released it and will reject this stale token.
            if (!ct.IsCancellationRequested) await store.CheckpointAsync(lease, new(job.State, null), ct);
        }
    }

    private async Task<(BatchJob, BatchLease)> ClaimAsync(BatchResolutionPlan plan, CancellationToken ct)
    {
        var job = await store.TryClaimReconciliationAsync(plan.JobId, "batch-accounting-recovery", TimeSpan.FromMinutes(1), ct);
        if (job?.VirtualKeyId != plan.VirtualKeyId) throw new InvalidOperationException("Batch unavailable for reconciliation.");
        return (job, new(job.Id, job.LeaseToken!.Value));
    }

    private async Task VisitAsync(BatchJob job, BatchLease lease, BatchResolutionPlan plan, BatchPricingSnapshot? prices,
        Dictionary<int, BatchLineDecision> rows, DateTime time, bool apply, CancellationToken ct)
    {
        decimal sum = 0;
        int count = 0, matched = 0;
        var renewAt = Now.AddSeconds(15);
        await foreach (var item in BatchBilling.ManifestAsync(store, job, ct))
        {
            if (Now >= renewAt)
            {
                if (!await store.RenewAsync(lease, TimeSpan.FromMinutes(1), ct)) throw new BatchLeaseLostException();
                renewAt = Now.AddSeconds(15);
            }
            count++;
            var known = BatchBilling.Price(item, prices, plan.NoInvocation);
            var outcome = item.Outcome;
            if (rows.TryGetValue(item.LineNumber, out var decision))
            {
                matched++;
                var decided = decision.Outcome switch
                {
                    "succeeded" => BatchItemOutcome.Succeeded, "failed" => BatchItemOutcome.Failed,
                    "cancelled" => BatchItemOutcome.Cancelled, "expired" => BatchItemOutcome.Expired,
                    _ => throw new InvalidDataException("Invalid row outcome.")
                };
                if ((outcome != BatchItemOutcome.Pending && decided != outcome) ||
                    (known.HasValue && known.Value != decision.Cost))
                    throw new InvalidDataException($"Resolution contradicts recorded evidence on line {item.LineNumber}.");
                known = decision.Cost;
                outcome = decided;
            }
            else if (plan.NoInvocation && outcome == BatchItemOutcome.Pending)
            {
                if (item.UsageJson != null)
                    throw new InvalidDataException($"Pending line {item.LineNumber} has usage that requires investigation.");
                outcome = BatchItemOutcome.Failed;
                known = 0m;
            }
            if (known == null || outcome == BatchItemOutcome.Pending ||
                (item.Cost.HasValue && item.Cost != known) || (plan.NoInvocation && (known != 0 || outcome == BatchItemOutcome.Succeeded)))
                throw new InvalidDataException($"Unresolved or contradictory evidence on line {item.LineNumber}.");
            sum += known.Value;
            if (!apply) continue;
            if (item.Outcome == BatchItemOutcome.Pending)
            {
                item.Outcome = outcome;
                var write = await store.RecordItemAsync(lease, item, ct);
                BatchWorkerMetrics.Item(job.ProviderType, item.Outcome, write);
                Check(write);
            }
            Check(await store.RecordBilledItemAsync(lease, item.CustomId, known.Value, time, ct));
        }
        if (count != job.TotalCount || matched != rows.Count || sum != plan.Total)
            throw new InvalidDataException("The manifest and its rounded row charges do not match the approved plan.");
    }

    private static void Check(BatchWriteResult result)
    {
        if (result == BatchWriteResult.LeaseLost) throw new BatchLeaseLostException();
        if (result is not (BatchWriteResult.Applied or BatchWriteResult.AlreadyApplied))
            throw new InvalidDataException("A row conflicts with the approved resolution.");
    }

    private static bool Money(decimal value) => value >= 0 && value <= BatchAmountLimits.MaxTotal && decimal.Round(value, 8) == value;
    internal static bool ValidText(string? value, int max) => !string.IsNullOrWhiteSpace(value) &&
        value.Length <= max && !value.Any(char.IsControl);
}
