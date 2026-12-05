using ConduitLLM.Configuration.Entities;

namespace ConduitLLM.Configuration.Interfaces;

public sealed record BatchJobSpendReceipt(string State, decimal? HeldAmount);

/// <summary>Spend ownership remains with the admitted job, independent of the current key assignment.</summary>
public interface IBatchJobSpendService
{
    /// <summary>Read the pinned receipt without expiring, reserving or settling any funds.</summary>
    Task<BatchJobSpendReceipt> InspectAsync(BatchJob job, CancellationToken ct);
    Task<bool> CheckAvailableAsync(int keyId, int groupId, decimal maximum, CancellationToken ct);
    Task<bool> ReserveAsync(BatchJob job, decimal maximum, CancellationToken ct);
    Task<bool> MarkStartedAsync(BatchJob job, CancellationToken ct);

    /// <summary>Call only with proof that no billable invocation occurred, including after a start marker.</summary>
    Task<bool> ReleaseAsync(BatchJob job, CancellationToken ct);

    /// <summary>Retain at least the original bound or confirmed subtotal pending audited resolution.</summary>
    Task<bool> HoldAsync(BatchJob job, decimal knownAmount, CancellationToken ct);

    /// <summary>Use reconciled only after durable operator approval of the final item charges.</summary>
    Task<SpendReservationSettlementResult> SettleAsync(
        BatchJob job, decimal actual, DateTime billedAtUtc, CancellationToken ct, bool reconciled = false);
}
