using System.Runtime.CompilerServices;
using System.Text.Json;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Services;
using ConduitLLM.Gateway.Billing;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;

namespace ConduitLLM.Gateway.Services.Batches;

/// <summary>Workers alone own batch reservations and charges. No HTTP usage middleware participates.</summary>
internal sealed class BatchBilling(IBatchRuntimeStore store, IBatchJobSpendService spend) : IBatchBilling
{
    internal static DateTime BillingTime(BatchJob job)
    {
        var time = job.BilledAt ?? BatchProgress.FromJob(job).FinalizingAt ?? job.CompletedAt ?? job.CreatedAt;
        // Pin at PostgreSQL timestamp precision before crossing either persistence boundary.
        return new DateTime(time.Ticks - time.Ticks % TimeSpan.TicksPerMicrosecond, DateTimeKind.Utc);
    }

    internal static BatchPricingSnapshot FrozenPricing(BatchJob job) =>
        JsonSerializer.Deserialize(job.PricingJson, BatchAccountingJsonContext.Default.BatchPricingSnapshot)
        ?? throw new InvalidDataException("Missing batch pricing.");

    public async Task CheckAvailableAsync(int owner, int group, decimal maximum, CancellationToken ct)
    {
        bool available;
        try { available = await spend.CheckAvailableAsync(owner, group, maximum, ct); }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            throw new BatchRoutingException(503, "Batch budget verification is unavailable.");
        }
        if (!available) throw new BatchRoutingException(402, "Available group balance does not cover the batch maximum.");
    }

    public Task<IBatchReservation> BeginAsync(BatchJob job, BatchLease lease, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (job.Id != lease.JobId) throw new BatchLeaseLostException();
        return Task.FromResult<IBatchReservation>(new Reservation(job, lease, store, spend));
    }

    private sealed class Reservation(BatchJob job, BatchLease lease, IBatchRuntimeStore store,
        IBatchJobSpendService spend) : IBatchReservation
    {
        private int _rows;
        private decimal _maximum;

        public ValueTask ObserveAsync(BatchRewriteItem item, BatchPricingSnapshot prices, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            _maximum += ChatSpendEstimator.EstimateBatchMaximum(item, prices);
            if (_maximum > BatchAmountLimits.MaxTotal) throw new BatchDispatchDeniedException();
            _rows++;
            return ValueTask.CompletedTask;
        }

        public async Task<decimal> ReserveAsync(CancellationToken ct)
        {
            if (_rows != job.TotalCount || _maximum <= 0m) throw new BatchDispatchDeniedException();
            if (!await store.RenewAsync(lease, TimeSpan.FromMinutes(1), ct)) throw new BatchLeaseLostException();
            if (!await spend.ReserveAsync(job, _maximum, ct)) throw new BatchDispatchDeniedException();
            return _maximum;
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    public async Task MarkStartedAsync(BatchJob job, BatchLease lease, CancellationToken ct)
    {
        if (job.Id != lease.JobId || !await store.RenewAsync(lease, TimeSpan.FromMinutes(1), ct))
            throw new BatchLeaseLostException();
        if (!await spend.MarkStartedAsync(job, ct)) throw new BatchDispatchDeniedException();
    }

    public async Task<BatchSettlement?> SettleAsync(BatchJob job, BatchLease lease, bool noInvocation, CancellationToken ct)
    {
        if (noInvocation && job.ProviderJobId != null) return null;
        var time = BillingTime(job);
        var (known, complete) = await RecordEvidenceAsync(job, lease, noInvocation, time, ct);
        if (!complete) return null;
        if (!await store.RenewAsync(lease, TimeSpan.FromMinutes(1), ct)) throw new BatchLeaseLostException();
        if (noInvocation)
        {
            if (known != 0 || !await spend.ReleaseAsync(job, ct)) return null;
        }
        else
        {
            if (known > job.ReservedAmount) return null;
            var payment = await spend.SettleAsync(job, known, time, ct);
            if (!Matches(payment, known)) return null;
        }
        return new(known, time);
    }

    public async Task<decimal> CaptureUncertainAsync(BatchJob job, BatchLease lease, CancellationToken ct)
    {
        var (known, _) = await RecordEvidenceAsync(job, lease, false, BillingTime(job), ct);
        if (!await store.RenewAsync(lease, TimeSpan.FromMinutes(1), ct)) throw new BatchLeaseLostException();
        if (!await spend.HoldAsync(job, known, ct))
            throw new BatchHoldConflictException(known);
        return known;
    }

    internal static bool Matches(SpendReservationSettlementResult result, decimal total) =>
        result.Status is SpendReservationSettlementStatus.Settled or SpendReservationSettlementStatus.AlreadySettled
        && result.ActualAmount == total;

    private async Task<(decimal Total, bool Complete)> RecordEvidenceAsync(BatchJob job, BatchLease lease,
        bool noInvocation, DateTime time, CancellationToken ct)
    {
        var pricing = noInvocation ? null : FrozenPricing(job);
        decimal total = 0;
        int seen = 0;
        bool complete = true;
        await foreach (var item in ManifestAsync(store, job, ct))
        {
            seen++;
            var cost = Price(item, pricing, noInvocation);
            if (!cost.HasValue) { complete = false; continue; }
            var write = await store.RecordBilledItemAsync(lease, item.CustomId, cost.Value, time, ct);
            if (write == BatchWriteResult.LeaseLost) throw new BatchLeaseLostException();
            if (write is not (BatchWriteResult.Applied or BatchWriteResult.AlreadyApplied))
            {
                complete = false;
                continue;
            }
            total += cost.Value;
        }
        return (total, complete && seen == job.TotalCount);
    }

    internal static decimal? Price(BatchItem item, BatchPricingSnapshot? prices, bool noInvocation)
    {
        if (item.Outcome == BatchItemOutcome.Pending) return null;
        if (noInvocation && item.Outcome is not (BatchItemOutcome.Failed or BatchItemOutcome.Cancelled)) return null;
        if (item.UsageJson == null) return noInvocation ? 0m : null;
        try
        {
            var usage = JsonSerializer.Deserialize(item.UsageJson, BatchAccountingJsonContext.Default.BatchItemUsage);
            if (usage == null) return null;
            if (noInvocation)
                return usage.InputTokens == 0 && usage.OutputTokens == 0 && usage.CachedInputTokens == 0 &&
                    usage.CacheWriteTokens == 0 && usage.ReasoningTokens is null or 0 &&
                    usage.ProviderReportedCost is null or 0 ? 0m : null;
            if (prices == null) return null;
            if (prices.TrustProviderCost && usage.ProviderReportedCost is { } reported &&
                (decimal.Round(reported, 8, MidpointRounding.AwayFromZero) > BatchAmountLimits.MaxProviderEvidence ||
                 decimal.Round(prices.ProviderCostMarkup, 8, MidpointRounding.AwayFromZero) > BatchAmountLimits.MaxProviderEvidence))
                return null;
            return decimal.Round(CostCalculationService.CalculateBatchCost(prices, usage), 8, MidpointRounding.AwayFromZero);
        }
        catch (Exception ex) when (ex is InvalidDataException or OverflowException or JsonException)
        {
            return null;
        }
    }

    internal static async IAsyncEnumerable<BatchItem> ManifestAsync(IBatchRuntimeStore store, BatchJob job,
        [EnumeratorCancellation] CancellationToken ct)
    {
        int line = 0;
        while (true)
        {
            var page = await store.ListItemsAsync(job.VirtualKeyId, job.Id, line, 1000, ct);
            if (page.Count == 0) yield break;
            foreach (var item in page)
            {
                if (item.JobId != job.Id || item.LineNumber <= line)
                    throw new InvalidDataException("Invalid persisted batch manifest.");
                line = item.LineNumber;
                yield return item;
            }
        }
    }
}

internal sealed class BatchHoldConflictException(decimal known) : Exception
{
    public decimal Known { get; } = known;
}
