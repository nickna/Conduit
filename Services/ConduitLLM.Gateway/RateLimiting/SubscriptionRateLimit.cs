using ConduitLLM.Core.Constants;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Services;
using ConduitLLM.Gateway.Metrics;

namespace ConduitLLM.Gateway.RateLimiting;

/// <summary>Only new, funded work consumes this group-wide subscription allowance.</summary>
internal static class SubscriptionRateLimit
{
    private const string Scope = "subscription:rpm";

    public static async Task<IResult?> AdmitAsync(HttpContext http, int groupId, SubscriptionTierPolicy policy)
    {
        // Operator-defined key and group windows have already run in the middleware. A separate
        // partition counts this request once per subscription, even across key and tier changes.
        var window = new RateLimitWindow(RedisKeys.RateLimit.SubscriptionRpm(groupId), Scope, 60_000, policy.RequestsPerMinute);
        var limiter = http.RequestServices.GetRequiredService<ISlidingWindowRateLimiter>();
        var result = await limiter.CheckAsync([window], DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            .WaitAsync(http.RequestAborted);
        if (result.Degraded || result.Windows.Count != 1 ||
            result.Windows[0].Limit != window.Limit || result.Windows[0].Scope != Scope ||
            (result.IsAllowed && result.EntryId is null))
        {
            GatewayRateLimitMetrics.RecordDegraded(Scope, "closed");
            return RateLimitResponse.DegradedResult(http, Scope);
        }

        var state = result.Windows[0];
        if (!result.IsAllowed)
        {
            GatewayRateLimitMetrics.RecordRejected(Scope);
            RateLimitResponse.SetHeaders(http, state.Limit, 0, state.ResetsAt, Scope);
            return RateLimitResponse.AsResult(http, Scope, state.Limit, state.ResetsAt);
        }

        GatewayRateLimitMetrics.RecordAllowed(Scope);
        if (!long.TryParse(http.Response.Headers["X-RateLimit-Remaining"], out var remaining) || remaining > state.Remaining)
            RateLimitResponse.SetHeaders(http, state.Limit, state.Remaining, state.ResetsAt, Scope);

        http.Features.Set(policy);
        return null;
    }
}
