using ConduitLLM.Admin.DTOs;
using ConduitLLM.Admin.Middleware;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Configuration.Data;
using ConduitLLM.Configuration.Messaging.Wolverine;
using ConduitLLM.Core.Diagnostics;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Hosting;

using OpenTelemetry.Trace;

using Prometheus;

namespace ConduitLLM.Admin;

public partial class Program
{
    /// <summary>
    /// Configures health checks, OpenTelemetry metrics/tracing, and monitoring services.
    /// </summary>
    internal static void ConfigureMonitoringServices(WebApplicationBuilder builder, ILogger startupLogger)
    {
        builder.Services.AddHealthChecks()
            .AddMigrationReadinessCheck()
            .AddWolverineBusReadinessCheck(builder.Configuration);

        // Add connection pool warmer with coordinated warming to prevent thundering herd during deployments
        builder.Services.AddCoordinatedConnectionPoolWarming(builder.Configuration, "AdminAPI");

        builder.Services.AddConduitTracing(builder.Configuration, "ConduitLLM.Admin",
            tracing => tracing.AddSource("ConduitLLM.Admin.Requests"), startupLogger);

        // Add monitoring services - with leader election
#if !CONDUIT_NATIVE_AOT
        builder.Services.AddLeaderElectedHostedService<ConduitLLM.Admin.Services.AdminOperationsMetricsService>("AdminOperationsMetricsService");
#endif
    }

    /// <summary>
    /// Maps health check endpoints and enables Admin HTTP metric collection.
    /// </summary>
    private static void MapMonitoringEndpoints(WebApplication app)
    {
        // Map health check endpoints
        app.MapHealthChecks("/health");
        app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains("live")
        });
        app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
        {
            Predicate = ReadinessChecks.Includes
        });

#if CONDUIT_NATIVE_AOT
        var runtimeCapabilities = new AdminRuntimeCapabilitiesResponse(
            "native-aot", [], "typed-npgsql-selected-runtime-slices",
            [
                "postgresql-wolverine-persistence",
                "master-key-and-bearer-fallback-authentication",
                "typed-global-settings-http",
                "batch-management-http",
                "funding-and-postings-http",
                "typed-ip-filter-http-and-enforcement",
                "typed-global-settings-cache",
                "typed-billing-audit-host",
                "release-owned-schema-wait",
                "readiness-and-database-health",
                "liveness-metrics-opentelemetry"
            ],
            [
                "ef-backed-admin-management",
                "pricing-tools-and-audit",
                "model-cost-canary",
                "startup-pricing-configuration-audit",
                "media-cleanup-and-reconciliation",
                "media-storage-startup-guard",
                "openrouter-metadata-sync",
                "database-count-operations-metrics",
                "billing-audit-reads-and-retention"
            ]);
        if (NativeAdminRuntimeProfileMiddleware.ReadWebhookRecoveryEnabled(app.Configuration))
            runtimeCapabilities = runtimeCapabilities with
            {
                IncludedFeatures = [.. runtimeCapabilities.IncludedFeatures, "experimental-webhook-recovery"]
            };
#else
        var runtimeCapabilities = new AdminRuntimeCapabilitiesResponse(
            "jit", [], "ef-core-supported",
            [
                "postgresql-wolverine-persistence",
                "master-key-and-bearer-fallback-authentication",
                "global-settings-http",
                "batch-management-http",
                "funding-and-postings-http",
                "ip-filter-http-and-enforcement",
                "global-settings-cache",
                "billing-audit-host",
                "release-owned-schema-wait",
                "readiness-and-database-health",
                "liveness-metrics-opentelemetry",
                "ef-backed-admin-management",
                "pricing-tools-and-audit",
                "model-cost-canary",
                "startup-pricing-configuration-audit",
                "media-cleanup-and-reconciliation",
                "media-storage-startup-guard",
                "openrouter-metadata-sync",
                "database-count-operations-metrics",
                "billing-audit-reads-and-retention"
            ], []);
#endif
        app.MapGet("/health/runtime-capabilities", () =>
                Results.Json(runtimeCapabilities, AdminHttpJsonContext.Default.AdminRuntimeCapabilitiesResponse))
            .ExcludeFromDescription();
        app.Logger.LogInformation(
            "Admin runtime mode {RuntimeMode}; persistence: {PersistenceStatus}; excluded features: {ExcludedFeatures}",
            runtimeCapabilities.RuntimeMode,
            runtimeCapabilities.PersistenceStatus,
            runtimeCapabilities.ExcludedFeatures.Length == 0
                ? "none"
                : string.Join(',', runtimeCapabilities.ExcludedFeatures));

        app.Logger.LogInformation("Health check endpoints registered: /health, /health/live, /health/ready");

        // For the prometheus-net library metrics
        app.UseHttpMetrics(options =>
        {
            options.ReduceStatusCodeCardinality();
            options.RequestDuration.Enabled = false;
            options.RequestCount.Enabled = false;
        });
    }
}
