using ConduitLLM.Persistence.Interfaces;

using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace ConduitLLM.Configuration.Repositories;

/// <summary>
/// Uses the same ICU conversion as ModelAliasKey, including expansions such as Straße to STRASSE.
/// Resolve all inputs in one round trip without loading mappings or selecting a provider.
/// </summary>
public sealed class ModelAliasKeyReader(NpgsqlDataSource source) : IModelAliasKeyReader
{
    private const string KeySql = """
        SELECT upper(alias COLLATE "und-x-icu") AS "Value"
        FROM unnest(@aliases) WITH ORDINALITY AS input(alias, position)
        ORDER BY position
        """;

    private static NpgsqlParameter Input(string[] aliases) =>
        new("aliases", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = aliases };

    // Both Gateway builds use this fixed-shape query on the host pool.
    public async Task<string[]> GetKeysAsync(string[] aliases, CancellationToken cancellationToken = default)
    {
        await using var command = source.CreateCommand(KeySql);
        command.Parameters.Add(Input(aliases));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var keys = new string[aliases.Length];
        var index = 0;
        while (await reader.ReadAsync(cancellationToken))
        {
            keys[index++] = reader.GetString(0);
        }
        return keys;
    }

    // Admin must reuse the guarded write's connection and transaction.
    public static Task<string[]> GetKeysAsync(ConduitDbContext context, string[] aliases,
        CancellationToken cancellationToken = default) =>
        context.Database.IsNpgsql()
            ? context.Database.SqlQueryRaw<string>(KeySql, Input(aliases)).ToArrayAsync(cancellationToken)
            : Task.FromResult(Array.ConvertAll(aliases, alias => alias.ToUpperInvariant()));
}
