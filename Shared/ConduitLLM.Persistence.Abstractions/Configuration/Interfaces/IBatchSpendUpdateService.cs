namespace ConduitLLM.Configuration.Interfaces
{
    public enum SpendReservationSettlementStatus
    {
        Missing,
        Settled,
        AlreadySettled,
        SettledOverEstimate,
        Conflict
    }

    public sealed record SpendReservationSettlementResult(
        SpendReservationSettlementStatus Status,
        decimal ActualAmount);

    public enum SpendReservationOwnerRecoveryStatus
    {
        Missing,
        Recovered,
        AlreadyRecovered,
        Conflict
    }

    public enum SpendReconciliationDisposition
    {
        AuthoritativeProviderCost,
        ProviderCostWaived
    }

    public sealed record SpendReservationReconciliation(
        string BillingRequestId,
        int VirtualKeyId,
        decimal KnownAmount,
        decimal HeldAmount,
        DateTime BillingWindowStartUtc,
        string Reason,
        bool Resolved,
        decimal? ProviderAmount,
        string? Disposition,
        string? AuditActor,
        string? AuditNote);

    /// <summary>
    /// Interface for batch spend update service
    /// </summary>
    public interface IBatchSpendUpdateService
    {
        /// <summary>
        /// Gets whether the service is healthy and able to accept updates
        /// </summary>
        bool IsHealthy { get; }

        /// <summary>
        /// Event raised after successful batch spend updates with the key hashes that were updated
        /// </summary>
        event Func<string[], CancellationToken, Task>? SpendUpdatesCompleted;

        /// <summary>
        /// Queues a spend update to Redis for batch processing.
        /// Throws on failure so the caller can fall back to alternative paths.
        /// </summary>
        Task QueueSpendUpdateAsync(int virtualKeyId, decimal cost, DateTime? billedAtUtc = null);

        /// <summary>
        /// Gets spend that has not yet been reflected in the group's database balance,
        /// including active reservations.
        /// </summary>
        Task<decimal> GetPendingSpendAsync(int virtualKeyId);

        /// <summary>
        /// Reads pending spend and active reservations for a group resolved from a fresh
        /// persisted key snapshot. Callers must not supply cached, claimed or client-provided
        /// group IDs. This does not replace key validation or fresh reservation admission.
        /// </summary>
        Task<decimal> GetPendingSpendForGroupAsync(int virtualKeyGroupId);

        /// <summary>
        /// Atomically reserves part of a virtual key group's available balance. Replays require
        /// the same owner and original maximum amount, including after a hold is reduced or settled.
        /// Legacy records whose original maximum is unknown reject reservation replays.
        /// Concurrent media workers supply distinct attempt IDs to share one hold safely.
        /// </summary>
        Task<bool> TryReserveSpendAsync(int virtualKeyId, decimal amount, string reservationId, string? attemptId = null);

        /// <summary>Captures the workers currently sharing a media hold for scoped cleanup after a terminal commit.</summary>
        Task<string[]> GetSpendReservationAttemptsAsync(int virtualKeyId, string reservationId);

        /// <summary>
        /// Moves a reservation into the invocation-started state. Started reservations
        /// are not eligible for automatic expiry or ordinary release.
        /// </summary>
        Task<bool> MarkSpendReservationInvocationStartedAsync(int virtualKeyId, string reservationId);

        /// <summary>
        /// Atomically replaces a reservation with actual pending spend.
        /// </summary>
        Task<SpendReservationSettlementResult> SettleSpendReservationAsync(
            int virtualKeyId,
            string reservationId,
            decimal actualAmount,
            DateTime? billedAtUtc = null);

        /// <summary>
        /// Releases the calling attempt's share of a reservation. Omit the attempt ID to
        /// release the entire hold, including after a durable spend debit.
        /// </summary>
        Task ReleaseSpendReservationAsync(int virtualKeyId, string reservationId, string? attemptId = null);

        /// <summary>
        /// Binds an outstanding legacy reservation to an owner verified from request audit evidence.
        /// Restricted operator tooling must provide the operator identity and evidence note.
        /// Ordinary lifecycle operations reject legacy reservations with no owner metadata.
        /// </summary>
        Task<SpendReservationOwnerRecoveryStatus> RecoverLegacySpendReservationOwnerAsync(
            int virtualKeyId, string reservationId, string auditActor, string auditNote);

        /// <summary>
        /// Durably marks unresolved provider accounting and atomically queues cumulative known
        /// spend once, retaining the unconsumed reservation hold. Null leaves known spend unchanged.
        /// </summary>
        Task<SpendReservationSettlementResult> RecordIndeterminateSpendReservationAsync(
            int virtualKeyId, string reservationId, decimal? knownAmount, string reason,
            DateTime? billedAtUtc = null);

        Task<SpendReservationReconciliation?> GetSpendReservationReconciliationAsync(
            int virtualKeyId, string reservationId);

        /// <summary>
        /// Resolves only the provider portion from authoritative cost or an audited waiver,
        /// queues any confirmed cost once in the original billing window, and releases the hold.
        /// </summary>
        Task<SpendReservationSettlementResult> ReconcileSpendReservationAsync(
            int virtualKeyId, string reservationId, decimal providerAmount,
            SpendReconciliationDisposition disposition, string auditActor, string auditNote);

        /// <summary>
        /// Queues a spend update to an in-memory fallback queue.
        /// Used as a last resort when both Redis and direct DB writes fail.
        /// Updates are drained on the next successful flush cycle.
        /// </summary>
        void QueueFallbackUpdate(int virtualKeyId, decimal cost, DateTime? billedAtUtc = null);

        /// <summary>
        /// Queues a failed direct debit with its original ledger idempotency key so
        /// recovery cannot repeat a debit whose commit acknowledgement was lost.
        /// </summary>
        void QueueFallbackUpdate(int virtualKeyId, decimal cost, DateTime? billedAtUtc, string idempotencyKey);
    }
}
