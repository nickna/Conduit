using ConduitLLM.Core.Utilities;

using Microsoft.AspNetCore.Builder;

using Prometheus;

namespace ConduitLLM.Core.Extensions;

/// <summary>
/// Configures the shared Prometheus scrape endpoint used by Conduit services.
/// </summary>
public static class PrometheusMetricsEndpointExtensions
{
    private const string MetricsPath = "/metrics";

    internal static void ConfigureEventCounters(EventCounterAdapterOptions options)
    {
        // prometheus-net subscribes to the System.Runtime prefix on the first scrape.
        // In .NET 11 that includes an async tracing provider with no EventCounters.
        // Even a zero-keyword subscription turns on profiling for every async call.
        // Leave that provider to explicit tracing sessions.
        var include = options.EventSourceFilterPredicate;
        options.EventSourceFilterPredicate = name =>
            name != "System.Runtime.CompilerServices.AsyncProfilerEventSource" && include(name);
    }

    /// <summary>
    /// Exposes prometheus-net's default registry to private-network or authenticated requests.
    /// The default registry also contains instruments bridged from the .NET Meter API.
    /// </summary>
    public static IApplicationBuilder UseConduitPrometheusMetricsEndpoint(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        Prometheus.Metrics.ConfigureEventCounterAdapter(ConfigureEventCounters);

        app.UseWhen(
            context => context.Request.Path == MetricsPath &&
                       (IpAddressHelper.IsPrivateNetworkRequest(context) ||
                        context.User.Identity?.IsAuthenticated == true),
            metricsApp => metricsApp.UseMetricServer(MetricsPath));

        return app;
    }
}
