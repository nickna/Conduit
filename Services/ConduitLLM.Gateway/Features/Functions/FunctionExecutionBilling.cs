using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Functions.Exceptions;
using ConduitLLM.Functions.Interfaces;

namespace ConduitLLM.Gateway.Billing;

/// <summary>Adapts direct function execution to the shared spend-reservation lifecycle.</summary>
internal sealed class FunctionExecutionBilling(ISpendReservationService reservations, bool replayOnly = false,
    SubscriptionTierPolicy? subscription = null)
    : IFunctionExecutionBilling
{
    public bool ReplayOnly { get; } = replayOnly;

    public decimal PriceEstimate(decimal amount) => subscription?.Reserve(amount) ?? amount;
    public decimal PriceActual(decimal amount) => subscription?.Apply(amount) ?? amount;

    public async Task ReserveAsync(int virtualKeyId, Guid executionId, decimal estimatedCost)
    {
        var result = await reservations.ReserveAsync(
            virtualKeyId,
            ReservationId(executionId),
            estimatedCost);
        if (result.Outcome == SpendReservationOutcome.Reserved)
        {
            return;
        }

        throw result.Outcome == SpendReservationOutcome.InsufficientBalance
            ? new FunctionBillingException(
                StatusCodes.Status402PaymentRequired,
                "insufficient_balance",
                "Insufficient balance for the estimated function cost.",
                canAbandonClaim: true)
            : new FunctionBillingException(
                StatusCodes.Status503ServiceUnavailable,
                "billing_unavailable",
                "Billing admission is temporarily unavailable.",
                canAbandonClaim: true);
    }

    public async Task MarkInvocationStartedAsync(int virtualKeyId, Guid executionId)
    {
        try
        {
            if (await reservations.MarkInvocationStartedAsync(virtualKeyId, ReservationId(executionId)))
            {
                return;
            }
        }
        catch (Exception ex)
        {
            throw new FunctionBillingException(
                StatusCodes.Status503ServiceUnavailable,
                "billing_unavailable",
                "Billing admission is temporarily unavailable.",
                canAbandonClaim: false,
                ex);
        }

        throw new FunctionBillingException(
            StatusCodes.Status503ServiceUnavailable,
            "billing_unavailable",
            "Billing admission is temporarily unavailable.",
            canAbandonClaim: false);
    }

    public async Task<bool> SettleAsync(int virtualKeyId, Guid executionId, decimal actualCost)
    {
        var result = await reservations.SettleAsync(
            virtualKeyId,
            ReservationId(executionId),
            actualCost);
        return result.Status switch
        {
            SpendReservationSettlementStatus.Settled or
            SpendReservationSettlementStatus.AlreadySettled or
            SpendReservationSettlementStatus.SettledOverEstimate => true,
            SpendReservationSettlementStatus.Missing => false,
            _ => throw new InvalidOperationException(
                $"Function spend reservation settlement returned {result.Status}.")
        };
    }

    public Task ReleaseAsync(int virtualKeyId, Guid executionId) =>
        reservations.ReleaseAsync(virtualKeyId, ReservationId(executionId));

    public async Task MarkIndeterminateAsync(
        int virtualKeyId,
        Guid executionId,
        decimal? knownCost,
        string reason)
    {
        if (knownCost.HasValue)
        {
            var result = await reservations.RecordKnownIndeterminateSpendAsync(
                virtualKeyId,
                ReservationId(executionId),
                knownCost.Value,
                reason);
            if (result.Status is SpendReservationSettlementStatus.Settled or
                SpendReservationSettlementStatus.AlreadySettled)
            {
                return;
            }

            throw new InvalidOperationException(
                $"Function indeterminate spend persistence returned {result.Status}.");
        }

        await reservations.MarkIndeterminateAsync(
            virtualKeyId,
            ReservationId(executionId),
            reason);
    }

    private static string ReservationId(Guid executionId) =>
        $"function-execution:{executionId:N}";
}
