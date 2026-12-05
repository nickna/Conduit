using ConduitLLM.Persistence.Npgsql;
using Npgsql;

internal static class BatchPersistenceProbe
{
    internal static async Task RunAsync(string connectionString)
    {
        var schema = PersistenceProbeLifecycle.SchemaPrefix + Guid.NewGuid().ToString("N");
        var settings = new NpgsqlConnectionStringBuilder(connectionString)
        {
            SearchPath = schema, MinPoolSize = 0, MaxPoolSize = 8, CommandTimeout = 15
        };
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var result = await PersistenceProbeLifecycle.RunAsync(schema, async () =>
        {
            await ProductionSchema.CreateAsync(settings.ConnectionString, schema, deadline.Token);
            await using var source = NpgsqlDataSource.Create(settings.ConnectionString);
            await new BatchStoreContract(new NpgsqlBatchRuntimeStore(source, BatchStoreContract.Limits), source, deadline.Token).RunAsync();
        }, () => PersistenceProbeLifecycle.CleanupOwnedSchemaAsync(connectionString, schema),
            () => Console.WriteLine("Native batch persistence passed ownership, admission quotas, orphan cleanup, retention, claim fencing, transitions and item replay."),
            Console.Error);
        if (result != 0)
            throw new InvalidOperationException("Native batch persistence probe failed.");
    }
}
