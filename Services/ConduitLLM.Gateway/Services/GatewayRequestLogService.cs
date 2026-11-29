#if !CONDUIT_NATIVE_AOT
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Services;
using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace ConduitLLM.Gateway.Services;

internal sealed class GatewayRequestLogService : RequestLogService
{
    private readonly DbContextOptions<ConduitDbContext>? _writeOptions;

    public GatewayRequestLogService(IServiceProvider services, ILogger<RequestLogService> logger,
        DbContextOptions<ConduitDbContext>? configuredOptions = null) : base(services, logger)
    {
        if (configuredOptions?.Extensions.Any(extension => extension.Info.IsDatabaseProvider &&
            extension.GetType().Assembly == typeof(NpgsqlDbContextOptionsBuilder).Assembly) == true)
        {
            var builder = new DbContextOptionsBuilder<ConduitDbContext>(configuredOptions);
            new NpgsqlDbContextOptionsBuilder(builder).MaxBatchSize(25);
            _writeOptions = builder.Options;
        }
    }

    protected override async Task PersistEventsAsync(IReadOnlyList<RequestLog> events,
        CancellationToken cancellationToken = default)
    {
        if (_writeOptions is null)
        {
            await base.PersistEventsAsync(events, cancellationToken);
            return;
        }

        // EF owns one save transaction across all commands in this queue flush.
        await using var context = new ConduitDbContext(_writeOptions);
        await context.RequestLogs.AddRangeAsync(events, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
    }
}
#endif
