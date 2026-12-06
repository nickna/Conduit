#:project ../../Shared/ConduitLLM.Configuration/ConduitLLM.Configuration.csproj
#:property PublishAot=false

using System.Data.Common;
using System.Diagnostics;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Extensions;
using ConduitLLM.Configuration.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

// Run against the same disposable migrated database from each provider checkout.
// Compare stdout. Never emit connection strings, parameter values or result rows.
var connection = Environment.GetEnvironmentVariable("CONDUIT_LOCK_TEST_POSTGRES")
    ?? throw new InvalidOperationException("Set CONDUIT_LOCK_TEST_POSTGRES to a migrated test database.");
var measure = args is ["--measure"];
if (!measure && args.Length != 0) throw new ArgumentException("Expected no arguments or --measure.");
var capture = new Capture();
var options = new DbContextOptionsBuilder<ConduitDbContext>().UseNpgsql(connection);
if (!measure) options.AddInterceptors(capture);
var factory = new Factory(options.Options);
var costs = new ModelCostRepository(factory, NullLogger<ModelCostRepository>.Instance);
var catalog = await RepositoryPaginationExtensions.GetAllViaPaginationAsync<ModelCost>(costs.GetPaginatedAsync);
var sample = catalog.OrderByDescending(cost => cost.ModelProviderTypeAssociations.Count).First();
if (sample.ModelProviderTypeAssociations.Count < 2)
    throw new InvalidOperationException("Use a catalog with at least one multi-identifier price.");

// EF 11 omits the final child sort key. Compare every included identifier and its
// nested model against the tables directly, without assuming collection order.
var actual = catalog.SelectMany(cost => cost.ModelProviderTypeAssociations
    .Select(link => (cost.Id, link.Id, link.Model.Id))).Order().ToArray();
var expected = new List<(int, int, int)>();
await using (var db = new NpgsqlConnection(connection))
{
    await db.OpenAsync();
    await using var command = new NpgsqlCommand("""
        SELECT "ModelCostId", "Id", "ModelId" FROM "ModelIdentifiers"
        WHERE "ModelCostId" IS NOT NULL ORDER BY 1, 2, 3
        """, db);
    await using var rows = await command.ExecuteReaderAsync();
    while (await rows.ReadAsync()) expected.Add((rows.GetInt32(0), rows.GetInt32(1), rows.GetInt32(2)));
}
if (!actual.SequenceEqual(expected) || catalog.Select(cost => cost.Id).Distinct().Count() != catalog.Count)
    throw new InvalidOperationException("Included model identifiers differ from the stored catalog.");

if (measure)
{
    Console.WriteLine("iteration,byIdMicroseconds,catalogMicroseconds");
    for (var i = -10; i < 50; i++)
    {
        var start = Stopwatch.GetTimestamp();
        var cost = await costs.GetByIdAsync(sample.Id);
        var middle = Stopwatch.GetTimestamp();
        var pageSet = await RepositoryPaginationExtensions.GetAllViaPaginationAsync<ModelCost>(costs.GetPaginatedAsync);
        var end = Stopwatch.GetTimestamp();
        if (cost?.ModelProviderTypeAssociations.Count != sample.ModelProviderTypeAssociations.Count || pageSet.Count != catalog.Count)
            throw new InvalidOperationException("Catalog changed during measurement.");
        if (i >= 0) Console.WriteLine(FormattableString.Invariant(
            $"{i},{Stopwatch.GetElapsedTime(start, middle).TotalMicroseconds},{Stopwatch.GetElapsedTime(middle, end).TotalMicroseconds}"));
    }
    return;
}

Console.WriteLine($"-- {catalog.Count} costs, {actual.Length} verified associations");
var mappings = new EfModelProviderMappingRuntimeStore(factory);
var keys = new EfVirtualKeyRuntimeStore(factory);
await keys.GetByHashAsync("qualification");
await keys.GetByIdAsync(-1);
await mappings.GetByAliasAsync("qualification");
await mappings.GetModelCostByIdAsync(sample.Id);
await mappings.GetModelCostForIdentifierAsync(sample.ModelProviderTypeAssociations.First().Identifier);
await new EfModelRoutePolicyReader(factory).GetByAliasAsync("qualification");
await new ProviderKeyCredentialRepository(factory, NullLogger<ProviderKeyCredentialRepository>.Instance)
    .GetEnabledKeysByProviderIdAsync(-1);
await costs.GetByCostNameAsync(sample.CostName);
await costs.GetByIdAsync(sample.Id);
await new EfFunctionPricingRuntimeStore(factory).FindEligibleCostAsync(-1, DateTime.UnixEpoch);
if (capture.Count < 12) throw new InvalidOperationException("Missing SQL capture.");

sealed class Factory(DbContextOptions<ConduitDbContext> options) : IDbContextFactory<ConduitDbContext>
{
    public ConduitDbContext CreateDbContext() => new(options);
}

sealed class Capture : DbCommandInterceptor
{
    public int Count { get; private set; }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command,
        CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
    {
        Count++;
        foreach (NpgsqlParameter parameter in command.Parameters)
            Console.WriteLine($"-- {parameter.ParameterName} {parameter.NpgsqlDbType}");
        Console.WriteLine(command.CommandText);
        return ValueTask.FromResult(result);
    }
}
