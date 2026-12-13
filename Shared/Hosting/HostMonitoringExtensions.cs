using ConduitLLM.Core.Metrics;

using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace ConduitLLM.Hosting;

// Compiled into Admin and Gateway so the hosts own their OpenTelemetry dependencies.
internal static class HostMonitoringExtensions
{
    internal static void AddConduitTracing(this IServiceCollection services, IConfiguration configuration,
        string serviceName, Action<TracerProviderBuilder> configureHost, ILogger? startupLogger = null)
    {
        var endpoint = configuration["Telemetry:OtlpEndpoint"];
        if (!configuration.GetValue<bool>("Telemetry:TracingEnabled") || string.IsNullOrWhiteSpace(endpoint))
        {
            startupLogger?.LogInformation(
                "OpenTelemetry tracing disabled (set Telemetry:TracingEnabled=true and Telemetry:OtlpEndpoint to enable)");
            return;
        }

        // prometheus-net already aggregates the hosts' meters for /metrics.
        services.AddOpenTelemetry().WithTracing(tracing =>
        {
            tracing.SetResourceBuilder(ResourceBuilder.CreateDefault().AddService(serviceName, serviceVersion: "1.0.0"))
                .AddAspNetCoreInstrumentation(options =>
                {
                    options.Filter = context =>
                        !context.Request.Path.StartsWithSegments("/health") &&
                        !context.Request.Path.StartsWithSegments("/metrics");
                })
                .AddHttpClientInstrumentation();

            configureHost(tracing);
            tracing.AddSource(ProviderInstrumentation.SourceName, "Wolverine")
                .AddOtlpExporter(options => options.Endpoint = new Uri(endpoint));
        });
        startupLogger?.LogInformation("OpenTelemetry tracing enabled — exporting to {OtlpEndpoint}", endpoint);
    }
}
