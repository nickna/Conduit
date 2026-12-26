using ConduitLLM.Configuration.Services;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.Billing;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Gateway.RateLimiting;
using ConduitLLM.Persistence.Interfaces;

using Microsoft.Extensions.Options;

namespace ConduitLLM.Gateway.Endpoints;

/// <summary>Minimal-API balance check for billable Gateway endpoints.</summary>
public class RequireBalanceEndpointFilter : IEndpointFilter
{
    private readonly IVirtualKeyRuntimeService _virtualKeyService;
    private readonly IFundingAdmissionReader _funding;
    private protected ILogger<RequireBalanceEndpointFilter> Logger { get; }

    public RequireBalanceEndpointFilter(
        IVirtualKeyRuntimeService virtualKeyService,
        ILogger<RequireBalanceEndpointFilter> logger,
        IFundingAdmissionReader funding)
    {
        _virtualKeyService = virtualKeyService;
        _funding = funding;
        Logger = logger;
    }

    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var httpContext = context.HttpContext;
        if (httpContext.User.Identity?.IsAuthenticated != true)
        {
            return GatewayResults.OpenAIError(
                StatusCodes.Status401Unauthorized,
                "Authentication required",
                "unauthorized",
                "authentication_error");
        }

        var virtualKey = httpContext.GetVirtualKey();
        if (virtualKey is null)
        {
            Logger.LogWarning("No virtual key found in authenticated request for balance check");
            return GatewayResults.OpenAIError(
                StatusCodes.Status401Unauthorized,
                "Virtual key not found in authentication context",
                "unauthorized",
                "authentication_error");
        }

        return await InvokeAuthenticatedAsync(context, next, virtualKey);
    }

    private protected virtual async ValueTask<object?> InvokeAuthenticatedAsync(
        EndpointFilterInvocationContext context, EndpointFilterDelegate next, string virtualKey)
    {
        var httpContext = context.HttpContext;
        VirtualKeyValidationOutcome validation;
        try
        {
            var model = httpContext.Request.RouteValues.TryGetValue("model", out var modelValue)
                ? modelValue?.ToString()
                : null;
            validation = await _virtualKeyService.ValidateVirtualKeyAsync(virtualKey, model);
        }
        catch (Exception ex)
        {
            // Scoped deliberately to the balance check only. Downstream exceptions must NOT be caught
            // here — OpenAIErrorMiddleware maps them to their real status via ExceptionToResponseMapper,
            // and swallowing them turned every client error on 9 route groups into a 500 (#1191).
            Logger.LogError(ex, "Error during balance authorization check");
            return GatewayResults.OpenAIError(
                StatusCodes.Status500InternalServerError,
                "An error occurred while checking account balance.",
                "balance_check_error",
                "server_error");
        }

        if (!validation.IsValid || validation.Key is null)
        {
            Logger.LogWarning(
                "Virtual key validation failed with {FailureCode} during balance check for key prefix {KeyPrefix}",
                validation.FailureCode ?? "unknown",
                LoggingSanitizer.S(ConduitLLM.Core.Utilities.SpanHelper.MaskSecret(virtualKey)));
            return GatewayResults.OpenAIError(
                validation.HttpStatusCode,
                validation.Reason ?? "Virtual key validation failed.",
                validation.FailureCode ?? VirtualKeyValidationFailureCodes.ValidationError,
                GatewayResults.OpenAIErrorTypeFor(validation.HttpStatusCode));
        }

        // Task polling and cancellation must remain available during a funding outage.
        // Function and batch replays are recognized before this new-work check.
        if (!HttpMethods.IsGet(httpContext.Request.Method) && !HttpMethods.IsDelete(httpContext.Request.Method))
        {
            var denial = await CheckFundingAsync(httpContext, validation.Key.Id, validation.Key.VirtualKeyGroupId);
            if (denial is not null) return denial;
        }

        httpContext.Items["ValidatedVirtualKey"] = validation.Key;
        return await next(context);
    }

    private async Task<IResult?> CheckFundingAsync(HttpContext http, int keyId, int groupId)
    {
        var ct = http.RequestAborted;
        try
        {
            var account = await _funding.ReadForKeyAsync(keyId, ct);
            if (account is null) return null;

            var options = http.RequestServices.GetRequiredService<IOptions<BillingAdmissionOptions>>().Value;
            if (account.GroupId == groupId && account.IsCurrent && options.Mode == BillingAdmissionMode.Enforce)
            {
                SubscriptionTierPolicy? policy = null;
                if (options.RequireSubscriptionPolicy)
                {
                    policy = await http.RequestServices.GetRequiredService<SubscriptionPolicyClient>().ReadAsync(account, ct);
                    if (policy is null)
                    {
                        Logger.LogWarning("Subscription policy unavailable for group {GroupId}", groupId);
                        return Unavailable();
                    }
                }

                var pending = await http.RequestServices.GetRequiredService<RedisPendingSpendReader>()
                    .ReadAsync(account.GroupId, ct);
                // A concurrent flush can retire the Redis hold we just sampled. Confirm the
                // balance and lease once more before relying on the reduced pending amount.
                if (pending.HasValue && await _funding.ReadForKeyAsync(keyId, ct) == account)
                {
                    if (account.Balance <= pending.Value)
                    {
                        return GatewayResults.OpenAIError(StatusCodes.Status402PaymentRequired,
                            "Your account balance is insufficient to perform this operation.",
                            VirtualKeyValidationFailureCodes.InsufficientBalance, GatewayResults.OpenAIErrorTypeFor(402));
                    }

                    return policy is null ? null : await SubscriptionRateLimit.AdmitAsync(http, groupId, policy);
                }
            }

            Logger.LogWarning("Funding admission unavailable for group {GroupId}", account.GroupId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Policy exceptions can contain details from a private HTTP response.
            Logger.LogError("Could not verify funding admission for key {KeyId} ({FailureType})", keyId, ex.GetType().Name);
        }

        return Unavailable();
    }

    private static IResult Unavailable() => GatewayResults.OpenAIError(StatusCodes.Status503ServiceUnavailable,
        "Funding status is temporarily unavailable.", "funding_unavailable", "server_error");
}
