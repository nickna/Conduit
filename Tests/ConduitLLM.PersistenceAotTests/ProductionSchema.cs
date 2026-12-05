using System.Security.Cryptography;
using System.Text;

using Npgsql;

// The managed parity suite verifies this embedded script against the full EF model.
internal static class ProductionSchema
{
    internal static async Task<string> CreateAsync(string connectionString, string schema, CancellationToken token)
    {
        const string resourceName = "ConduitLLM.PersistenceAotTests.GatewayMetricsSchema.sql";
        await using var resource = typeof(ProductionSchema).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException("The production schema resource is missing.");
        using var bytes = new MemoryStream();
        await resource.CopyToAsync(bytes, token);
        var schemaBytes = bytes.ToArray();
        var sql = new UTF8Encoding(false, true).GetString(schemaBytes);
        if (sql.Length == 0 || sql.Contains('\0'))
            throw new InvalidOperationException("Invalid production schema resource.");

        var settings = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Pooling = false, ApplicationName = "native_schema_setup", Timeout = 10,
            CommandTimeout = 15, CancellationTimeout = 1000
        };
        await using var connection = new NpgsqlConnection(settings.ConnectionString);
        await connection.OpenAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        using var builder = new NpgsqlCommandBuilder();
        var identifier = builder.QuoteIdentifier(schema);
        command.CommandText = $"CREATE SCHEMA {identifier}; SET LOCAL search_path TO {identifier}";
        await command.ExecuteNonQueryAsync(token);
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(token);
        await transaction.CommitAsync(token);
        return Convert.ToHexStringLower(SHA256.HashData(schemaBytes));
    }
}
