using System.Globalization;

using ConduitLLM.Admin.DTOs;
using ConduitLLM.Admin.Security;
using ConduitLLM.Configuration.Services;
using ConduitLLM.Core.OpenApi;
using ConduitLLM.Persistence.Funding;

using Microsoft.AspNetCore.Mvc;

using StackExchange.Redis;

namespace ConduitLLM.Admin.Endpoints;

public static class FundingEndpoints
{
    // These append-only commands use the binding and wallet sequence as their precondition.
    // Do not attach the mutable group resource's ETag filter to receipt replay.
    public static void MapFundingEndpoints(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/virtual-key-groups/{id}")
            .RequireAuthorization(FundingAuthentication.Policy)
            .WithTags("Virtual Key Groups")
            .AddEndpointFilter(async (context, next) =>
            {
                context.HttpContext.Response.Headers.CacheControl = "no-store";
                if (context.Arguments[0] is not int id || id <= 0)
                    return AdminResults.BadRequest("A positive group ID is required.");
                try
                {
                    return await next(context);
                }
                catch (FundingConflictException ex)
                {
                    return AdminResults.Conflict(ex.Message);
                }
            });

        Describe(group.MapPost("/funding-operations", PostAsync)
            .WithName("Funding_PostOperation")
            .WithSummary("Apply one signed USD wallet operation or return its original receipt")
            .WithDescription("Use a stable operation ID and the next wallet sequence. One USD is 100000000 units. " +
                "A new posting pauses paid admissions until the wallet service confirms funding health.")
            .Produces<FundingReceiptDto>());
        Describe(group.MapGet("/funding-operations/{operationId}", GetReceiptAsync)
            .WithName("Funding_GetReceipt")
            .WithSummary("Read the immutable receipt for a wallet operation")
            .WithParameterDescription("operationId", "Original wallet operation ID, including its environment prefix if used.")
            .Produces<FundingReceiptDto>());
        Describe(group.MapGet("/postings", GetPostingsAsync)
            .WithName("Funding_GetPostings")
            .WithSummary("Read committed group postings in ascending sequence order")
            .WithParameterDescription("after", "Exclusive sequence as a decimal string. Defaults to the binding opening sequence.")
            .WithParameterDescription("through", "Inclusive sequence. Omit on first page and reuse the returned value for the entire export.")
            .WithParameterDescription("limit", "Maximum postings to return, 1 to 100. Defaults to 100.")
            .Produces<PostingPageDto>());
        Describe(group.MapGet("/balance-snapshot", GetBalanceAsync)
            .WithName("Funding_GetBalance")
            .WithSummary("Observe the posted balance, sequence, and availability of pending spend")
            .Produces<BalanceSnapshotDto>());
        Describe(group.MapPost("/funding-health", SetHealthAsync)
            .WithName("Funding_SetHealth")
            .WithSummary("Pause paid admissions or set a short absolute funding deadline")
            .WithDescription("Confirm the current wallet sequence and next health sequence. Send null to pause or a UTC deadline within 60 seconds.")
            .Produces<FundingHealthDto>());
    }

    private static void Describe(RouteHandlerBuilder route) => route
        .WithParameterDescription("id", "Virtual key group bound to the authenticated wallet service.")
        .Produces<AdminProblemDetails>(400, "application/problem+json")
        .Produces<AdminProblemDetails>(404, "application/problem+json")
        .Produces<AdminProblemDetails>(409, "application/problem+json");

    private static FundingScope Scope(int id, HttpContext http)
    {
        var (serviceId, environment) = FundingAuthentication.GetIdentity(http.User);
        return new(id, serviceId, environment);
    }

    private static IResult Missing() => AdminResults.NotFound("Funding resource not found.");

    private static async Task<IResult> PostAsync(int id, FundingRequest body, HttpContext http,
        [FromServices] IFundingStore store, CancellationToken ct)
    {
        if (!TryBinding(body.BindingId, body.BindingVersion, body.ExternalGroupId, out var binding) ||
            !ValidOperationId(body.OperationId) || !TrySequence(body.WalletSequence, out var wallet) || wallet == 0 ||
            !ValidText(body.SourceReference, 100) || !ValidText(body.CorrelationId, 128) ||
            body.Currency != "USD" || !TryAmount(body.AmountUnits, out var amount) ||
            !ValidReason(body.Reason, amount))
            return AdminResults.BadRequest("Invalid funding identity, sequence, reason, currency or signed USD units.");

        var operation = new FundingOperation(binding, body.OperationId, wallet, amount, body.Reason,
            body.SourceReference, body.CorrelationId);
        return Receipt(id, await store.PostAsync(Scope(id, http), operation, ct));
    }

    private static async Task<IResult> GetReceiptAsync(int id, string operationId, HttpContext http,
        [FromServices] IFundingStore store, CancellationToken ct)
    {
        if (!ValidOperationId(operationId)) return AdminResults.BadRequest("Invalid operation ID.");
        return Receipt(id, await store.ReadReceiptAsync(Scope(id, http), operationId, ct));
    }

    private static IResult Receipt(int id, FundingReceipt? result)
    {
        if (result is null) return Missing();
        var op = result.Operation;
        return Results.Ok(new FundingReceiptDto(id, op.Binding.Id, Number(op.Binding.Version), op.Binding.ExternalGroupId,
            op.OperationId, Number(op.WalletSequence), "USD", Units(op.Amount), op.Reason, op.SourceReference,
            op.CorrelationId, Number(result.TransactionId), Number(result.PostingSequence),
            Units(result.BalanceAfter), result.CreatedAt));
    }

    private static async Task<IResult> GetPostingsAsync(int id, HttpContext http, [FromServices] IFundingStore store,
        CancellationToken ct, string? after = null, string? through = null, int limit = 100)
    {
        if (limit is < 1 or > 100 || !TrySequence(after ?? "0", out var from) ||
            !TrySequence(through ?? "0", out var until) || (through != null && until < from))
            return AdminResults.BadRequest("Expected nonnegative ordered cursors and a limit of 1 to 100.");

        var page = await store.ReadPostingsAsync(Scope(id, http), after is null ? null : from,
            through is null ? null : until, limit, ct);
        if (page is null) return Missing();
        var items = page.Items.Select(item => new PostingDto(Number(item.Sequence), Number(item.TransactionId),
            Units(item.Amount), Units(item.BalanceAfter), item.Origin, item.OperationId,
            item.WalletSequence is long wallet ? Number(wallet) : null, item.UsageReference, item.ReferenceId,
            item.Origin == "usageRefund" ? item.ReferenceId : null, item.BillingWindowStartUtc, item.CreatedAt,
            item.Reason, item.CorrelationId, item.Actor)).ToList();
        return Results.Ok(new PostingPageDto(id, page.Binding.Id, Number(page.Binding.Version), "USD",
            Number(page.Through), Number(page.NextAfter), page.NextAfter < page.Through, items));
    }

    private static async Task<IResult> GetBalanceAsync(int id, HttpContext http, [FromServices] IFundingStore store,
        CancellationToken ct)
    {
        var scope = Scope(id, http);
        var before = await store.ReadStateAsync(scope, ct);
        if (before is null) return Missing();
        var observedAt = DateTime.UtcNow;
        decimal? pending;
        try
        {
            // Admin opens its host Redis connection lazily. Construction can fail before
            // the reader gets a chance to report an unavailable pending balance.
            var reader = http.RequestServices.GetRequiredService<RedisPendingSpendReader>();
            pending = await reader.ReadAsync(id, ct);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            pending = null;
        }
        // Redis holds and PostgreSQL postings do not share a transaction. Do not
        // combine a changing ledger with the pending figure taken in between reads.
        var state = await store.ReadStateAsync(scope, ct);
        if (state is null) return Missing();
        (string status, string? pendingUnits) = pending switch
        {
            null => ("unavailable", null),
            _ when before != state => ("changed", null),
            decimal amount => ("observed", Units(amount))
        };
        return Results.Ok(new BalanceSnapshotDto(id, state.Binding.Id, Number(state.Binding.Version),
            state.Binding.ExternalGroupId, "USD", Number(state.WalletSequence), Number(state.PostingSequence),
            Units(state.Balance), Number(state.OpeningSequence), Units(state.OpeningBalance),
            Number(state.HealthSequence), state.AdmissionUntil, observedAt, status, pendingUnits));
    }

    private static async Task<IResult> SetHealthAsync(int id, FundingHealthRequest body, HttpContext http,
        [FromServices] IFundingStore store, CancellationToken ct)
    {
        if (!TryBinding(body.BindingId, body.BindingVersion, body.ExternalGroupId, out var binding) ||
            !TrySequence(body.WalletSequence, out var wallet) ||
            !TrySequence(body.HealthSequence, out var health) || health == 0)
            return AdminResults.BadRequest("Invalid wallet binding or health sequence.");

        var state = await store.SetHealthAsync(Scope(id, http), binding, wallet, health, body.AdmissionUntil?.UtcDateTime, ct);
        if (state is null) return Missing();
        return Results.Ok(new FundingHealthDto(id, Number(state.HealthSequence), Number(state.WalletSequence), state.AdmissionUntil));
    }

    private static bool TryBinding(string id, string version, string owner, out FundingBinding binding)
    {
        var valid = TrySequence(version, out var parsed) && parsed > 0 && ValidText(id, 256) && ValidText(owner, 100);
        binding = new(id, parsed, owner);
        return valid;
    }

    private static bool ValidText(string? text, int max) => !string.IsNullOrWhiteSpace(text) &&
        text.Length <= max && text.Trim() == text && !text.Any(char.IsControl);

    private static bool ValidOperationId(string? id) =>
        id is { Length: > 0 and <= 92 } && id is not ("." or "..") &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is ':' or '-' or '_' or '.');

    private static bool ValidReason(string reason, decimal amount) => reason switch
    {
        "purchase" or "restoration" => amount > 0,
        "reversal" => amount < 0,
        "support" => true,
        _ => false
    };

    private static bool TrySequence(string? text, out long value) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && Number(value) == text;

    private const decimal UnitsPerDollar = 100_000_000m;

    private static bool TryAmount(string? text, out decimal value)
    {
        value = 0;
        if (text is not { Length: > 0 and <= 20 } ||
            !decimal.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var units) ||
            units == 0 || Math.Abs(units) > 9_999_999_999_999_999_999m ||
            units.ToString(CultureInfo.InvariantCulture) != text)
            return false;
        value = units / UnitsPerDollar;
        return true;
    }

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Units(decimal value) => (value * UnitsPerDollar).ToString("0", CultureInfo.InvariantCulture);
}
