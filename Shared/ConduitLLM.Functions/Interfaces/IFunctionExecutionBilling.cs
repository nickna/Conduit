namespace ConduitLLM.Functions.Interfaces;

/// <summary>
/// Coordinates spend authorization for a direct function execution. Implementations must use
/// the execution ID as the durable reservation identity so retries can recover the same hold.
/// </summary>
public interface IFunctionExecutionBilling
{
    /// <summary>Admission covered a previous operation only. A new dispatch requires a fresh request.</summary>
    bool ReplayOnly => false;

    /// <summary>Convert newly calculated list prices before recording the durable execution.
    /// Replays use the stored customer amounts directly.</summary>
    decimal PriceEstimate(decimal amount) => amount;

    decimal PriceActual(decimal amount) => amount;

    /// <summary>Atomically reserves the conservative estimate before provider dispatch.</summary>
    Task ReserveAsync(int virtualKeyId, Guid executionId, decimal estimatedCost);

    /// <summary>Durably records that provider dispatch is about to begin.</summary>
    Task MarkInvocationStartedAsync(int virtualKeyId, Guid executionId);

    /// <summary>
    /// Replaces the reservation with actual spend. Returns false only when no reservation exists,
    /// allowing legacy completed idempotency claims to use their original settlement path.
    /// </summary>
    Task<bool> SettleAsync(int virtualKeyId, Guid executionId, decimal actualCost);

    /// <summary>Releases a reservation when provider dispatch never started.</summary>
    Task ReleaseAsync(int virtualKeyId, Guid executionId);

    /// <summary>
    /// Retains a started hold for reconciliation, recording known spend when it is available.
    /// </summary>
    Task MarkIndeterminateAsync(
        int virtualKeyId,
        Guid executionId,
        decimal? knownCost,
        string reason);
}
