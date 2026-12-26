namespace ConduitLLM.Core.Models;

/// <summary>
/// Version 1 of the customer rate agreed at admission. Persist this alongside queued work.
/// Provider usage and provider invoices are independent of subscription entitlements.
/// </summary>
public sealed record SubscriptionTierPolicy
{
    public string Tier { get; }
    public int UsageDiscountPct { get; }
    public int RequestsPerMinute { get; }

    public SubscriptionTierPolicy(string tier, int usageDiscountPct, int requestsPerMinute)
    {
        if ((tier, usageDiscountPct, requestsPerMinute) is not
            (("FREE", 0, 60) or ("PRO", 10, 300) or ("ENTERPRISE", 25, 2000)))
            throw new InvalidDataException("Invalid version 1 subscription rate.");
        Tier = tier;
        UsageDiscountPct = usageDiscountPct;
        RequestsPerMinute = requestsPerMinute;
    }

    /// <summary>Round one complete customer charge to the ledger's eight places.</summary>
    public decimal Apply(decimal basePrice) =>
        decimal.Round(ApplyUnrounded(basePrice), 8, MidpointRounding.AwayFromZero);

    /// <summary>Never round a positive maximum down below the final charge.</summary>
    public decimal Reserve(decimal maximum) =>
        decimal.Round(ApplyUnrounded(maximum), 8, MidpointRounding.ToPositiveInfinity);

    /// <summary>Scale a component for per-route analytics. Round only the complete request amount.</summary>
    public decimal ApplyUnrounded(decimal amount) => DiscountV1(amount, UsageDiscountPct);

    internal static decimal DiscountV1(decimal amount, int percent)
    {
        if (percent is not (0 or 10 or 25))
            throw new InvalidDataException("Invalid frozen subscription discount.");
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        return amount * ((100m - percent) / 100m);
    }
}
