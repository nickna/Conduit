using System.Data.Common;

using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Gateway.UsageTracking;

using StackExchange.Redis;

namespace ConduitLLM.Gateway.Billing;

internal enum SpendAdmissionFailure
{
    AdmissionUnavailable,
    PricingUnavailable,
    InsufficientBalance,
    ReservationUnavailable
}

/// <summary>
/// Shared admission policy for chat and translated Responses requests. The endpoint
/// decides when provider execution starts, which can be several times for agentic chat.
/// </summary>
internal sealed class ChatSpendAdmission(
    IChatSpendEstimator? estimator,
    ISpendReservationService? reservations,
    BillingAdmissionOptions? options,
    ILogger logger)
{
    private readonly BillingAdmissionOptions _options = options ?? new BillingAdmissionOptions();

    public async Task<SpendAdmissionFailure?> ReserveAsync(
        ChatCompletionRequest request,
        int? virtualKeyId,
        IRequestAccountingContext accounting,
        CancellationToken cancellationToken,
        SubscriptionTierPolicy? subscription = null)
    {
        if (_options.Mode == BillingAdmissionMode.Off)
            return null;

        if (!virtualKeyId.HasValue || estimator is null || reservations is null)
            return RejectIfEnforced(SpendAdmissionFailure.AdmissionUnavailable);

        ChatSpendEstimate estimate;
        try
        {
            estimate = await estimator.EstimateMaximumCostAsync(request, cancellationToken);
        }
        catch (Exception exception) when (exception is InvalidOperationException or OverflowException
            or DbException or RedisException or TimeoutException)
        {
            logger.LogError(exception, "Failed to estimate maximum spend in {Mode} mode", _options.Mode);
            return RejectIfEnforced(SpendAdmissionFailure.PricingUnavailable);
        }

        if (!estimate.Succeeded)
        {
            logger.LogError("Billing estimate failed in {Mode} mode: {FailureReason}",
                _options.Mode, estimate.FailureReason);
            return RejectIfEnforced(SpendAdmissionFailure.PricingUnavailable);
        }

        var maximum = subscription?.Reserve(estimate.Amount) ?? estimate.Amount;
        var reservation = await reservations.ReserveAsync(
            virtualKeyId.Value, accounting.BillingRequestId, maximum);
        if (reservation.Outcome == SpendReservationOutcome.Reserved)
        {
            accounting.RecordReservation(maximum);
            if (_options.Mode == BillingAdmissionMode.Enforce)
                request.ReservedOutputTokenLimit = estimate.MaximumOutputTokens;
            return null;
        }

        logger.LogWarning("Spend reservation failed in {Mode} mode with outcome {Outcome}",
            _options.Mode, reservation.Outcome);
        return RejectIfEnforced(reservation.Outcome == SpendReservationOutcome.InsufficientBalance
            ? SpendAdmissionFailure.InsufficientBalance
            : SpendAdmissionFailure.ReservationUnavailable);
    }

    public async Task<SpendAdmissionFailure?> MarkInvocationStartedAsync(
        int? virtualKeyId, IRequestAccountingContext accounting)
    {
        var snapshot = accounting.Snapshot();
        if (snapshot.Reservation is null || !virtualKeyId.HasValue || reservations is null)
            return null;

        bool started;
        try
        {
            started = await reservations.MarkInvocationStartedAsync(virtualKeyId.Value, accounting.BillingRequestId);
        }
        catch (Exception exception) when (exception is DbException or RedisException or TimeoutException)
        {
            logger.LogError(exception, "Failed to persist provider invocation start");
            started = false;
        }

        if (!started && _options.Mode == BillingAdmissionMode.Enforce)
            return SpendAdmissionFailure.ReservationUnavailable;

        accounting.MarkInvocationStarted();
        if (!started)
        {
            accounting.MarkIndeterminate(snapshot.Operation == RequestOperation.Responses
                ? "Responses provider invocation proceeded in shadow mode without a durable invocation-start transition"
                : "Provider invocation proceeded in shadow mode without a durable invocation-start transition");
        }
        return null;
    }

    private SpendAdmissionFailure? RejectIfEnforced(SpendAdmissionFailure failure) =>
        _options.Mode == BillingAdmissionMode.Enforce ? failure : null;
}
