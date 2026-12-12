using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Core.Data;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Persistence.Npgsql;
using ConduitLLM.Core.Extensions;

namespace ConduitLLM.Gateway.Extensions;

/// <summary>
/// Extension methods for registering database services
/// </summary>
public static class DatabaseServicesExtensions
{
    /// <summary>
    /// Adds database services including connection management, DbContext factory, and query monitoring
    /// </summary>
    public static IServiceCollection AddDatabaseServices(this IServiceCollection services, IConfiguration configuration)
    {
        // Get connection string from environment variables
        var connectionStringManager = new ConnectionStringManager();
        // Pass "CoreAPI" to get Gateway API-specific connection pool settings
        var (dbProvider, dbConnectionString) = connectionStringManager.GetProviderAndConnectionString("CoreAPI");

        // Only PostgreSQL is supported
        if (dbProvider != "postgres")
        {
            throw new InvalidOperationException($"Only PostgreSQL is supported. Invalid provider: {dbProvider}");
        }

        services.AddConduitPostgres(configuration, dbConnectionString);
        services.AddSingleton<IConnectionPoolWarmup, NpgsqlConnectionPoolWarmup>();
        services.AddFactoryWithPooledSpendReads(PostgresServiceCollectionExtensions.ConfigureConduitDbContext);
        return services;
    }
}
