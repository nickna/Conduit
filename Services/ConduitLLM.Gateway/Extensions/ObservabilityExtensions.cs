using ConduitLLM.Hosting;

using OpenTelemetry.Trace;

namespace ConduitLLM.Gateway.Extensions;

/// <summary>
/// Extension methods for registering observability services (opt-in tracing, task metrics)
/// </summary>
public static class ObservabilityExtensions
{
    /// <summary>
    /// Adds opt-in OpenTelemetry tracing and task metrics served by prometheus-net.
    /// </summary>
    public static IServiceCollection AddObservabilityServices(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddConduitTracing(configuration, "ConduitLLM.Gateway", tracing =>
        {
#if !CONDUIT_NATIVE_AOT
            tracing.AddSqlClientInstrumentation(options => options.RecordException = true);
#endif
            tracing.AddRedisInstrumentation()
                .AddSource("ConduitLLM.SignalR", "ConduitLLM.MediaGeneration", "ConduitLLM.Gateway.Requests");
        });

        // Register task processing metrics (per-instance)
        services.AddHostedService<Services.TaskProcessingMetricsService>();

        // Note: BusinessMetricsService and GatewayOperationsMetricsService are registered
        // in Program.Monitoring.cs with leader election to avoid duplicate metrics in scaled deployments

        return services;
    }
}
