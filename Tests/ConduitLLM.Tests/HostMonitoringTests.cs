using System.Diagnostics;

using ConduitLLM.Gateway.Extensions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Moq;
using OpenTelemetry;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using StackExchange.Redis;

namespace ConduitLLM.Tests;

// TracerProvider installs process-wide activity listeners. Keep the two hosts isolated.
[Collection("AdminCompositionEnvironment")]
[Trait("Component", "HostComposition")]
public sealed class HostMonitoringTests
{
    private static WebApplicationBuilder CreateBuilder()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        return builder;
    }

    private static void Configure(WebApplicationBuilder builder, bool gateway)
    {
        if (gateway)
            builder.Services.AddObservabilityServices(builder.Configuration);
        else
            ConduitLLM.Admin.Program.ConfigureMonitoringServices(builder, NullLogger.Instance);
    }

    [Theory]
    [InlineData(true, false, "http://localhost:4317")]
    [InlineData(false, false, "http://localhost:4317")]
    [InlineData(true, true, " ")]
    [InlineData(false, true, null)]
    public void TracingRequiresBothOptInAndCollector(bool gateway, bool enabled, string? endpoint)
    {
        var builder = CreateBuilder();
        builder.Configuration["Telemetry:TracingEnabled"] = enabled.ToString();
        builder.Configuration["Telemetry:OtlpEndpoint"] = endpoint;
        Configure(builder, gateway);
        Assert.DoesNotContain(builder.Services, service => service.ServiceType == typeof(TracerProvider));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TracingPreservesHostSourcesAndExcludesProbeTraffic(bool gateway)
    {
        var builder = CreateBuilder();
        builder.Configuration["Telemetry:TracingEnabled"] = "true";
        builder.Configuration["Telemetry:OtlpEndpoint"] = "http://localhost:4317";
        if (gateway) builder.Services.AddSingleton(Mock.Of<IConnectionMultiplexer>());
        Configure(builder, gateway);
        using var provider = builder.Services.BuildServiceProvider();
        var tracing = provider.GetRequiredService<TracerProvider>();
        Assert.Null(provider.GetService<MeterProvider>());
        var service = gateway ? "ConduitLLM.Gateway" : "ConduitLLM.Admin";
        Assert.Equal(service, tracing.GetResource().Attributes.Single(pair => pair.Key == "service.name").Value);

        static bool Listens(string name)
        {
            using var source = new ActivitySource(name);
            return source.HasListeners();
        }

        Assert.True(Listens("Wolverine"));
        Assert.True(Listens("ConduitLLM.Providers"));
        Assert.Equal(gateway, Listens("ConduitLLM.Gateway.Requests"));
        Assert.Equal(gateway, Listens("ConduitLLM.MediaGeneration"));
        Assert.Equal(gateway, Listens("ConduitLLM.SignalR"));
        Assert.Equal(!gateway, Listens("ConduitLLM.Admin.Requests"));
        var filter = provider.GetRequiredService<IOptionsMonitor<AspNetCoreTraceInstrumentationOptions>>()
            .CurrentValue.Filter!;
        var context = new DefaultHttpContext();
        context.Request.Path = "/health/ready";
        Assert.False(filter(context));
        context.Request.Path = "/metrics";
        Assert.False(filter(context));
        context.Request.Path = "/v1/models";
        Assert.True(filter(context));
    }
}
