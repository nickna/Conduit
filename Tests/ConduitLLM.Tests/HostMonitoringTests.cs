using System.Diagnostics;

using ConduitLLM.Configuration.Messaging.Wolverine;
using ConduitLLM.Gateway.Extensions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Moq;
using OpenTelemetry;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using StackExchange.Redis;
using Wolverine.Logging;
using Wolverine.Persistence.Durability;

namespace ConduitLLM.Tests;

// TracerProvider installs process-wide activity listeners. Keep the two hosts isolated.
[Collection("AdminCompositionEnvironment")]
[Trait("Component", "HostComposition")]
public sealed class HostMonitoringTests
{
    private static WebApplicationBuilder CreateBuilder(string environment = "Production")
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        return builder;
    }

    private static void Configure(WebApplicationBuilder builder, bool gateway)
    {
        if (gateway)
        {
            global::Program.ConfigureMonitoringServices(builder, "localhost:6379");
            builder.Services.AddObservabilityServices(builder.Configuration);
        }
        else
        {
            ConduitLLM.Admin.Program.ConfigureMonitoringServices(builder, NullLogger.Instance);
        }
    }

    [Theory]
    [InlineData(true, null, HealthStatus.Degraded)]
    [InlineData(false, null, HealthStatus.Degraded)]
    [InlineData(true, "2", HealthStatus.Healthy)]
    [InlineData(false, "2", HealthStatus.Healthy)]
    public async Task DefaultTransportProbesSchemaAndWolverineWithConfiguredDeadLetterThreshold(
        bool gateway, string? threshold, HealthStatus expected)
    {
        var builder = CreateBuilder();
        builder.Configuration[WolverineBusHealthCheck.DeadLetterThresholdKey] = threshold;
        var admin = new Mock<IMessageStoreAdmin>();
        admin.Setup(a => a.FetchCountsAsync()).ReturnsAsync(new PersistedCounts { DeadLetter = 1 });
        builder.Services.AddSingleton(Mock.Of<IMessageStore>(s => s.Admin == admin.Object));
        Configure(builder, gateway);
        using var provider = builder.Services.BuildServiceProvider();
        var checks = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;

        var migrations = Assert.Single(checks, c => c.Name == "pending_migrations");
        Assert.Equal(HealthStatus.Unhealthy, migrations.FailureStatus);
        Assert.True(migrations.Tags.SetEquals(["ready", "database", "migrations"]));
        var bus = Assert.Single(checks, c => c.Name == "wolverine_bus");
        Assert.Equal(HealthStatus.Unhealthy, bus.FailureStatus);
        Assert.True(bus.Tags.SetEquals(["messaging", "wolverine", "ready"]));
        var result = await bus.Factory(provider).CheckHealthAsync(new HealthCheckContext { Registration = bus });
        Assert.Equal(expected, result.Status);
        Assert.Equal(gateway, checks.Any(c => c.Name == "redis" && c.Tags.Contains("ready")));
    }

    [Theory]
    [InlineData(true, "Production", true)]
    [InlineData(false, "Production", true)]
    [InlineData(true, "Test", false)]
    [InlineData(false, "Test", true)]
    public void InMemoryTransportSkipsStoreProbeAndPreservesGatewayTestExemption(
        bool gateway, string environment, bool expectChecks)
    {
        var builder = CreateBuilder(environment);
        builder.Configuration[WolverineMessagingExtensions.TransportKey] = "InMemory";
        Configure(builder, gateway);
        using var provider = builder.Services.BuildServiceProvider();
        var checks = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;
        Assert.DoesNotContain(checks, c => c.Name == "wolverine_bus");
        Assert.Equal(expectChecks, checks.Any(c => c.Name == "pending_migrations"));
        Assert.Equal(gateway && expectChecks, checks.Any(c => c.Name == "redis"));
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
