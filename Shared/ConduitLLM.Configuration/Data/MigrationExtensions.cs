using ConduitLLM.Configuration.HealthChecks;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace ConduitLLM.Configuration.Data
{
    /// <summary>
    /// Registration for read-only database migration readiness handling.
    /// Behavior is governed by CONDUIT_MIGRATION_MODE — see <see cref="MigrationMode"/>.
    /// </summary>
    public static class MigrationExtensions
    {
        /// <summary>Gate readiness on the live schema in Wait mode. The check itself handles Skip mode.</summary>
        public static IHealthChecksBuilder AddMigrationReadinessCheck(this IHealthChecksBuilder checks) =>
            checks.AddCheck<PendingMigrationsReadinessCheck>(
                "pending_migrations",
                failureStatus: HealthStatus.Unhealthy,
                tags: ["ready", "database", "migrations"]);

        /// <summary>
        /// Add migration services to DI container.
        /// </summary>
        public static IServiceCollection AddDatabaseMigration(this IServiceCollection services)
        {
            services.AddSingleton(sp => MigrationStartupOptions.FromEnvironment(
                sp.GetRequiredService<ILoggerFactory>().CreateLogger("Conduit.MigrationStartup")));
            services.AddSingleton<MigrationReadinessState>();
            services.AddSingleton<ISchemaVersionProbe, SchemaVersionProbe>();
            services.AddHostedService<MigrationWaitService>();
            return services;
        }
    }
}
