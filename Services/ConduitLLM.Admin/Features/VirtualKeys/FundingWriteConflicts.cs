using ConduitLLM.Admin.DTOs;

using Npgsql;

namespace ConduitLLM.Admin.Endpoints;

internal static class FundingWriteConflicts
{
    // Another group can own the requested external ID, and enrollment can race a preflight.
    // Only the named funding constraints are client conflicts. Preserve other database errors.
    internal static RouteHandlerBuilder WithFundingConflicts(this RouteHandlerBuilder route) =>
        route.Produces<AdminProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")
            .AddEndpointFilter(async (context, next) =>
            {
                try
                {
                    return await next(context);
                }
                catch (Exception ex) when (Explain(ex) is { } reason)
                {
                    return AdminResults.Conflict(reason);
                }
            });

    private static string? Explain(Exception error) => error.GetBaseException() switch
    {
        PostgresException { SqlState: PostgresErrorCodes.CheckViolation } pg => pg.ConstraintName switch
        {
            "protect_funding_owner" => "A funding binding owns this external identity.",
            "protect_funding_key" => "Keys cannot move to or from a group bound to a wallet.",
            "protect_funding_adjustment" => "Adjust this group through its funding service.",
            _ => null
        },
        _ => null
    };
}
