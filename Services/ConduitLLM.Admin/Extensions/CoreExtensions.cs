using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Core.Data;
using ConduitLLM.Core.Data.Extensions;
using ConduitLLM.Core.Data.Interfaces;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Services;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Persistence.Npgsql;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using Npgsql;
using SettingsContext = ConduitLLM.Configuration.ConduitDbContext;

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

            services.AddSingleton(_ => NpgsqlDataSource.Create(dbConnectionString));
            services.AddSingleton<IConnectionPoolWarmup, NpgsqlConnectionPoolWarmup>();
            // The raw database health check borrows the same Admin pool as EF,
            // runtime stores, schema probes, and coordinated warmup.
            services.Replace(ServiceDescriptor.Singleton<IDatabaseConnectionFactory>(provider =>
                DatabaseConnectionFactory.FromDataSource(
                    provider.GetRequiredService<NpgsqlDataSource>(),
                    provider.GetRequiredService<IConnectionStringManager>(),
                    provider.GetRequiredService<ILogger<DatabaseConnectionFactory>>())));

            // Configure query monitoring for performance tracking
            services.Configure<ConduitLLM.Configuration.Interceptors.QueryMonitoringOptions>(
                configuration.GetSection(ConduitLLM.Configuration.Interceptors.QueryMonitoringOptions.SectionName));
            services.AddSingleton<ConduitLLM.Configuration.Interceptors.QueryMonitoringInterceptor>();

#if !CONDUIT_NATIVE_AOT
            var hasCustomFactory = services.Any(s => s.ServiceType == typeof(IDbContextFactory<SettingsContext>));
#endif
            services.AddDbContextFactory<ConduitLLM.Configuration.ConduitDbContext>((sp, options) =>
            {
                var interceptor = sp.GetRequiredService<ConduitLLM.Configuration.Interceptors.QueryMonitoringInterceptor>();
                options.UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>(), npgsql =>
                           // Transient-failure resilience. Explicit BeginTransaction calls are
                           // incompatible with a retrying strategy — use
                           // ExecuteInTransactionAsync (ExecutionStrategyExtensions) instead.
                           npgsql.EnableRetryOnFailure(
                               maxRetryCount: 5,
                               maxRetryDelay: TimeSpan.FromSeconds(10),
                               errorCodesToAdd: null))
                       .AddInterceptors(interceptor);
            });
            startupLogger?.LogInformation("Query monitoring interceptor configured for performance tracking");

#if !CONDUIT_NATIVE_AOT
            if (!hasCustomFactory)
            {
                AddSettingReadPool(services);
            }
#endif

            // Also add scoped registration from factory for services that need direct injection
            // Note: This creates contexts from the factory on demand
            services.AddScoped<ConduitLLM.Configuration.ConduitDbContext>(provider =>
            {
                var factory = provider.GetService<IDbContextFactory<ConduitLLM.Configuration.ConduitDbContext>>();
                if (factory == null)
                {
                    throw new InvalidOperationException("IDbContextFactory<ConfigurationDbContext> is not registered");
                }
                return factory.CreateDbContext();
            });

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

#if !CONDUIT_NATIVE_AOT
        private sealed class SettingsFactoryRegistration
        {
            public IDbContextFactory<SettingsContext>? Original { get; set; }
        }

        private static void AddSettingReadPool(IServiceCollection services)
        {
            var contract = typeof(IDbContextFactory<SettingsContext>);
            var original = services.Single(s => s.ServiceType == contract);
            if (original.Lifetime != ServiceLifetime.Singleton || original.ImplementationType is not { } implementation)
                return;

            // Record the instance only if the original registration is activated. A
            // replacement can have the same CLR type, use another database or remove
            // the original options entirely. Keep the identity local to each provider.
            services.Remove(original);
            services.AddSingleton<SettingsFactoryRegistration>();
            services.AddSingleton<IDbContextFactory<SettingsContext>>(sp =>
            {
                var factory = (IDbContextFactory<SettingsContext>)ActivatorUtilities.CreateInstance(sp, implementation);
                sp.GetRequiredService<SettingsFactoryRegistration>().Original = factory;
                return factory;
            });

            // Retain at most the eight contexts exercised concurrently by the Admin read
            // workload. Extra leases can run immediately. Each detached query disposes
            // its lease and returns the connection to the host-owned data source.
            services.AddSingleton(sp => new PooledDbContextFactory<SettingsContext>(
                sp.GetRequiredService<DbContextOptions<SettingsContext>>(), poolSize: 8));
            services.AddSingleton<SelectGlobalSettingReadFactory>(sp =>
            {
                var registration = sp.GetRequiredService<SettingsFactoryRegistration>();
                return ordinary => ReferenceEquals(ordinary, registration.Original)
                    ? sp.GetRequiredService<PooledDbContextFactory<SettingsContext>>()
                    : ordinary;
            });
        }
#endif
    }
}
