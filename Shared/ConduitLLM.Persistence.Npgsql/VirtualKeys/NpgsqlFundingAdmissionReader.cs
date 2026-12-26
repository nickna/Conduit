using ConduitLLM.Persistence.Funding;
using ConduitLLM.Persistence.Interfaces;

using Npgsql;
using NpgsqlTypes;

namespace ConduitLLM.Persistence.Npgsql;

/// <summary>Both Gateway runtimes use PostgreSQL's clock to check the funding service's lease.</summary>
public sealed class NpgsqlFundingAdmissionReader(NpgsqlDataSource source) : IFundingAdmissionReader
{
    public async Task<FundingAdmission?> ReadForKeyAsync(int virtualKeyId, CancellationToken cancellationToken)
    {
        await using var command = source.CreateCommand("""
            SELECT g."Id", g."Balance", b."VirtualKeyGroupId",
                   COALESCE(k."IsEnabled" AND (k."ExpiresAt" IS NULL OR k."ExpiresAt" > clock_timestamp())
                       AND b."ExternalGroupId" = g."ExternalGroupId" AND b."AdmissionUntil" > clock_timestamp(), FALSE),
                   b."Environment", b."BindingId", b."BindingVersion", b."ExternalGroupId"
            FROM "VirtualKeys" k
            JOIN "VirtualKeyGroups" g ON g."Id" = k."VirtualKeyGroupId"
            LEFT JOIN "FundingBindings" b ON b."VirtualKeyGroupId" = g."Id"
            WHERE k."Id" = @keyId
            """);
        command.Parameters.AddWithValue("keyId", NpgsqlDbType.Integer, virtualKeyId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("Cannot determine the billing group for this key.");

        return reader.IsDBNull(2) ? null :
            new FundingAdmission(reader.GetInt32(0), reader.GetDecimal(1), reader.GetBoolean(3),
                reader.GetString(4), new FundingBinding(reader.GetString(5), reader.GetInt64(6), reader.GetString(7)));
    }
}
