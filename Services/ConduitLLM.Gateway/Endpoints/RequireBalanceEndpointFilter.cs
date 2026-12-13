using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;

namespace ConduitLLM.Gateway.Endpoints;

/// <summary>Minimal-API balance check for billable Gateway endpoints.</summary>
public class RequireBalanceEndpointFilter : IEndpointFilter
{
    private readonly IVirtualKeyRuntimeService _virtualKeyService;
    private protected ILogger<RequireBalanceEndpointFilter> Logger { get; }

    public RequireBalanceEndpointFilter(
        IVirtualKeyRuntimeService virtualKeyService,
        ILogger<RequireBalanceEndpointFilter> logger)
    {
        _virtualKeyService = virtualKeyService;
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

        httpContext.Items["ValidatedVirtualKey"] = validation.Key;
        return await next(context);
    }
}
