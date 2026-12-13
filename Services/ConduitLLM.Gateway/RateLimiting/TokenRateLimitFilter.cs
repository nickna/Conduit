using ConduitLLM.Core.Models.Responses;
using ConduitLLM.Gateway.Services;

namespace ConduitLLM.Gateway.RateLimiting;

/// <summary>
/// Enforces the rate limits that need the request body: token ceilings and per-model overrides.
/// </summary>
/// <remarks>
/// <para>
/// The bound request supplies the alias and prompt without buffering or parsing the body again.
/// The service requests a token count only when it has a weighted window to enforce.
/// Key and group request counts stay in <c>VirtualKeyRateLimitMiddleware</c>.
/// </para>
/// <para>
/// The 429 it produces is byte-identical to the middleware's, so a client cannot tell which
/// layer rejected it — only the <c>X-RateLimit-Scope</c> header distinguishes the reason.
/// </para>
/// </remarks>
public sealed class TokenRateLimitFilter : IEndpointFilter
{
    private readonly ITokenRateLimitService _tokenRateLimitService;
    private readonly RequestTokenEstimator _estimator;
    private readonly IRateLimitFailurePolicy _failurePolicy;

    public TokenRateLimitFilter(
        ITokenRateLimitService tokenRateLimitService,
        RequestTokenEstimator estimator,
        IRateLimitFailurePolicy failurePolicy)
    {
        _tokenRateLimitService = tokenRateLimitService;
        _estimator = estimator;
        _failurePolicy = failurePolicy;
    }

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;

        var request = PrepareTokenRequest(context);
        if (request is null)
        {
            return await next(context);
        }

        var decision = await _tokenRateLimitService.ReserveAsync(
            http,
            RequestTokenEstimator.TryGetModel(request),
            async () => (await _estimator.EstimateAsync(request))?.Total ?? 0);
        if (decision is null)
        {
            return await next(context);
        }

        if (decision.Degraded &&
            _failurePolicy.ShouldReject(decision.Scope, "the rate limit store was unreachable"))
        {
            return RateLimitResponse.DegradedResult(http, decision.Scope);
        }

        RateLimitResponse.SetHeaders(http, decision.Limit, decision.Remaining, decision.ResetsAt, decision.Scope);

        if (!decision.IsAllowed)
        {
            return RateLimitResponse.AsResult(
                http,
                decision.Scope,
                decision.Limit,
                decision.ResetsAt);
        }

        return await next(context);
    }

    /// <summary>
    /// Picks the bound request DTO out of the route's arguments; which position it occupies
    /// varies by route.
    /// </summary>
    private static object? PrepareTokenRequest(EndpointFilterInvocationContext context)
    {
        foreach (var argument in context.Arguments)
        {
            if (argument is CreateResponseRequest response)
            {
                // Share the exact prompt with the handler. A failed translation returns null
                // so the handler can report its validation error without reserving capacity.
                var translation = ResponseTranslation.FromRequest(response);
                context.HttpContext.Features.Set(translation);
                return translation.Request;
            }

            if (argument is not null && RequestTokenEstimator.IsTokenBearing(argument))
            {
                return argument;
            }
        }

        return null;
    }
}
