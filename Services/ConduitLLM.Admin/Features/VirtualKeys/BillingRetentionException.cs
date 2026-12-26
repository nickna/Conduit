using Npgsql;

namespace ConduitLLM.Admin.Services;

internal sealed class BillingRetentionException(string reason) : InvalidOperationException(reason)
{
    internal const string Pending = "Unsettled batches still require this billing identity. Disable the key or wait for settlement before deleting it.";
    internal const string Logged = "Request logs still reference this billing identity. Retain it for billing history.";

    // The preflight protects media cleanup. A concurrent admission or log can
    // still win the race, so translate the actual restrictive FK as well.
    internal static string? Explain(Exception error)
    {
        for (Exception? current = error; current != null; current = current.InnerException)
        {
            if (current is BillingRetentionException blocked) return blocked.Message;
            if (current is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation } pg)
                return pg.ConstraintName switch
                {
                    "FK_BatchBillingOwners_Key" or "FK_BatchBillingOwners_Group" => Pending,
                    "FK_RequestLogs_VirtualKeys_VirtualKeyId" or "FK_RequestLogs_BillingGroup" => Logged,
                    "FundingBindings_VirtualKeyGroupId_fkey" => "Retain bound groups for settlement and reconciliation.",
                    _ => null
                };
        }
        return null;
    }
}
