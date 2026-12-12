using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Core.Data;
using ConduitLLM.Core.Data.Extensions;
using ConduitLLM.Core.Data.Interfaces;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Services;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Persistence.Npgsql;

using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using Npgsql;

namespace ConduitLLM.Admin.Extensions
{
    /// <summary>
    /// Extension methods for configuring Core services in the Admin API
    /// </summary>
    public static class CoreExtensions
    {
        /// <summary>
        /// Adds the Core services to the DI container
        /// </summary>
        /// <param name="services">The service collection</param>
        /// <param name="configuration">The application configuration</param>
        /// <param name="startupLogger">Optional logger for startup diagnostics</param>
        /// <returns>The service collection for chaining</returns>
        public static IServiceCollection AddCoreServices(this IServiceCollection services, IConfiguration configuration, ILogger? startupLogger = null)
        {
            // Add database services - use ConfigurationDbContext
            services.AddDatabaseServices<ConduitLLM.Configuration.ConduitDbContext>();

            // Register DbContext Factory (using connection string from environment variables)
            var connectionStringManager = new ConnectionStringManager();
            // Pass "AdminAPI" to get Admin API-specific connection pool settings
            var (dbProvider, dbConnectionString) = connectionStringManager.GetProviderAndConnectionString("AdminAPI", msg => startupLogger?.LogInformation("{Message}", msg));

            // Log the connection pool settings for verification
            if (dbProvider == "postgres")
            {
                var poolSettings = new NpgsqlConnectionStringBuilder(dbConnectionString);
                startupLogger?.LogInformation(
                    "Admin API database connection pool configured — Pooling: {Pooling}, MinPoolSize: {MinPoolSize}, MaxPoolSize: {MaxPoolSize}",
                    poolSettings.Pooling, poolSettings.MinPoolSize, poolSettings.MaxPoolSize);
            }

            // Only PostgreSQL is supported
            if (dbProvider != "postgres")
            {
                throw new InvalidOperationException($"Only PostgreSQL is supported. Invalid provider: {dbProvider}");
            }

            services.AddConduitPostgres(configuration, dbConnectionString);
            services.AddSingleton<IConnectionPoolWarmup, NpgsqlConnectionPoolWarmup>();
            // The raw database health check borrows the same Admin pool as EF,
            // runtime stores, schema probes, and coordinated warmup.
            services.Replace(ServiceDescriptor.Singleton<IDatabaseConnectionFactory>(provider =>
                DatabaseConnectionFactory.FromDataSource(
                    provider.GetRequiredService<NpgsqlDataSource>(),
                    provider.GetRequiredService<IConnectionStringManager>(),
                    provider.GetRequiredService<ILogger<DatabaseConnectionFactory>>())));

            services.AddFactoryWithPooledSettingReads(PostgresServiceCollectionExtensions.ConfigureConduitDbContext);
            startupLogger?.LogInformation("Query monitoring interceptor configured for performance tracking");

            // The Admin discovery preview uses the same pricing visibility option as Gateway,
            // without registering the cache implementation itself.
            services.Configure<ConduitLLM.Core.Services.DiscoveryCacheOptions>(
                configuration.GetSection("Discovery"));

            // Note: AddDiscoveryCache is not registered in Admin API as it's optional
            // The SystemInfo endpoint handler has IDiscoveryCacheService? as a nullable dependency.
            // The shared application cache is registered by the host; preview does not populate it.

            // Add Function Discovery Cache for function tool definition caching
            services.AddFunctionDiscoveryCache(configuration);
            startupLogger?.LogInformation("Function Discovery Cache registered — function tool definitions will be cached based on per-function TTL");

            // Add correlation context services for cross-service request tracing
            services.AddCorrelationContext();

            return services;
        }
    }
}
