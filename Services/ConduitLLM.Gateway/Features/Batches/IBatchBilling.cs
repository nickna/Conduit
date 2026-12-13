using ConduitLLM.Configuration.Entities;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;

namespace ConduitLLM.Gateway.Services.Batches;

/// <summary>
/// Every operation must be replay-safe by the original BillingRequestId, group and item identity, including an interrupted
/// reservation whose amount hasn't reached the job checkpoint yet.
/// </summary>
internal interface IBatchBilling
{
    Task CheckAvailableAsync(int owner, int group, decimal maximum, CancellationToken ct);
    Task<IBatchReservation> BeginAsync(BatchJob job, BatchLease lease, CancellationToken ct);

    // Revalidate the hold and durably mark invocation started before allowing the remote create.
    // A denial must guarantee that no inference was dispatched.
    Task MarkStartedAsync(BatchJob job, BatchLease lease, CancellationToken ct);

    // Release any hold for a confirmed non-invocation. Otherwise price persisted evidence, attach
    // item costs/logs and settle exactly once. Null means the job requires reconciliation.
    Task<BatchSettlement?> SettleAsync(BatchJob job, BatchLease lease, bool noInvocation, CancellationToken ct);
    Task<decimal> CaptureUncertainAsync(BatchJob job, BatchLease lease, CancellationToken ct);
}

internal interface IBatchReservation : IAsyncDisposable
{
    ValueTask ObserveAsync(BatchRewriteItem item, BatchPricingSnapshot prices, CancellationToken ct);
    Task<decimal> ReserveAsync(CancellationToken ct);
}

internal sealed record BatchSettlement(decimal Amount, DateTime BilledAt);
internal sealed class BatchDispatchDeniedException : Exception;
internal sealed class BatchLeaseLostException : Exception;
