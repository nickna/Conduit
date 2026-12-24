using ConduitLLM.Configuration.Interceptors;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Persistence.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ConduitLLM.Core.Extensions;

/// <summary>One data source per host for EF, fixed-shape queries, readiness and warmup.</summary>
public static class PostgresServiceCollectionExtensions
{
    public static IServiceCollection AddConduitPostgres(this IServiceCollection services,
        IConfiguration configuration, string connectionString)
    {
        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddSingleton<IModelAliasKeyReader, ModelAliasKeyReader>();
        services.Configure<QueryMonitoringOptions>(configuration.GetSection(QueryMonitoringOptions.SectionName));
        services.AddSingleton<QueryMonitoringInterceptor>();
        return services;
    }

    /// <summary>Shared EF policy for the host's choice of pooled read factory.</summary>
    public static void ConfigureConduitDbContext(IServiceProvider services, DbContextOptionsBuilder options)
    {
        // Explicit transactions must use ExecuteInTransactionAsync with this retry strategy.
        options.UseNpgsql(services.GetRequiredService<NpgsqlDataSource>(), npgsql =>
                npgsql.EnableRetryOnFailure(maxRetryCount: 5, maxRetryDelay: TimeSpan.FromSeconds(10), errorCodesToAdd: null))
            .AddInterceptors(services.GetRequiredService<QueryMonitoringInterceptor>());
    }
}
