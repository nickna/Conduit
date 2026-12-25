using System.Security.Cryptography;
using System.Text;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Persistence.Interfaces;

namespace ConduitLLM.Gateway.Endpoints;

/// <summary>Existing operations remain replayable when their debit depleted the balance.</summary>
internal sealed class FunctionExecutionAdmissionFilter(
    IVirtualKeyRuntimeService keys, ILogger<RequireBalanceEndpointFilter> logger, IFundingAdmissionReader funding)
    : RequireBalanceEndpointFilter(keys, logger, funding)
{
    private protected override async ValueTask<object?> InvokeAuthenticatedAsync(
        EndpointFilterInvocationContext context, EndpointFilterDelegate next, string virtualKey)
    {
        var http = context.HttpContext;
        if (http.Request.Headers.TryGetValue("Idempotency-Key", out var header))
        {
            if (header.Count != 1)
                return FunctionPreflight.DuplicateHeader();

            var key = header.ToString();
            if (FunctionPreflight.IsValid(key) && int.TryParse(http.User.FindFirst("VirtualKeyId")?.Value, out var id))
            {
                var check = await FunctionPreflight.ReadAsync(http, id, key, Logger, http.RequestAborted);
                if (check.Failure is not null) return check.Failure;
                http.Features.Set(check);
                if (check.ReplayOnly) return await next(context);
            }
        }

        return await base.InvokeAuthenticatedAsync(context, next, virtualKey);
    }
}

/// <summary>One preliminary read per HTTP request. Only ClaimAsync may grant ownership.</summary>
internal sealed class FunctionPreflight(int keyId, string key, bool replayOnly, IResult? failure = null)
{
    public bool ReplayOnly { get; } = replayOnly;
    public IResult? Failure { get; } = failure;
    public bool Matches(int id, string? value) => keyId == id && key == value;

    public static bool IsValid(string value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 200;
    public static IResult DuplicateHeader() => GatewayResults.OpenAIError(400,
        "Supply exactly one Idempotency-Key header value.", "invalid_idempotency_key");

    public static async ValueTask<FunctionPreflight> ReadAsync(
        HttpContext http, int id, string value, ILogger logger, CancellationToken token)
    {
        var store = http.RequestServices.GetService<IFunctionExecutionIdempotencyStore>();
        if (store is not null)
        {
            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
            try
            {
                var existing = await store.FindAsync(id, hash, token);
                return new(id, value, existing is not null);
            }
            // A store timeout may cancel its own operation while the request is still live.
            catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested)
            {
                logger.LogError(ex, "Could not read durable function claims for virtual key {VirtualKeyId}", id);
            }
        }
        return new(id, value, false, GatewayResults.OpenAIError(503,
            "Durable function idempotency is unavailable.", "idempotency_unavailable", "server_error"));
    }
}
