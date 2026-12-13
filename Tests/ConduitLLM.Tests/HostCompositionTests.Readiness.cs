using ConduitLLM.Configuration.Data;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Configuration.Messaging.Wolverine;
using ConduitLLM.Core.Diagnostics;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

using Moq;

using Wolverine.Logging;
using Wolverine.Persistence.Durability;

namespace ConduitLLM.Tests;

public sealed partial class HostCompositionTests
{
    [Theory]
    [InlineData(true, "Production", "Postgresql")]
    [InlineData(true, "Production", "InMemory")]
    [InlineData(false, "Production", "Postgresql")]
    [InlineData(false, "Production", "InMemory")]
    [InlineData(true, "Test", "Postgresql")]
    [InlineData(false, "Test", "Postgresql")]
    public void Readiness_RegistersEachCheckOnceForItsHostAndTransport(
        bool gateway, string environment, string transport)
    {
        using var variables = new CompositionEnvironment(gateway ? "127.0.0.1:6379,abortConnect=false" : null, transport);
        var builder = ConfigureHost(gateway, environment);

        using var services = builder.Services.BuildServiceProvider();
        var registrations = services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;
        var enabled = !gateway || environment != "Test";
        Check("pending_migrations", enabled, "ready", "database", "migrations");
        Check("wolverine_bus", enabled && transport == "Postgresql", "messaging", "wolverine", "ready");
        Check("redis", enabled && gateway, "cache", "redis", "billing", "ready");

        void Check(string name, bool expected, params string[] tags)
        {
            if (!expected)
            {
                Assert.DoesNotContain(registrations, check => check.Name == name);
                return;
            }
            var check = Assert.Single(registrations, check => check.Name == name);
            Assert.Equal(HealthStatus.Unhealthy, check.FailureStatus);
            Assert.Equal(tags.Order(), check.Tags.Order());
            Assert.True(ReadinessChecks.Includes(check));
        }
    }

    [Theory]
    [InlineData(MigrationMode.Wait, null, HealthStatus.Unhealthy, HealthStatus.Degraded)]
    [InlineData(MigrationMode.Skip, "2", HealthStatus.Healthy, HealthStatus.Healthy)]
    public async Task Readiness_UsesRegisteredMigrationModeAndDeadLetterThreshold(
        MigrationMode mode, string threshold, HealthStatus schemaStatus, HealthStatus busStatus)
    {
        using var configuration = new ConfigurationManager();
        configuration[WolverineBusHealthCheck.DeadLetterThresholdKey] = threshold;
        var probe = new Mock<ISchemaVersionProbe>();
        probe.Setup(p => p.GetStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SchemaVersionStatus("old", "required"));
        var store = new Mock<IMessageStore>();
        var admin = new Mock<IMessageStoreAdmin>();
        admin.Setup(a => a.FetchCountsAsync()).ReturnsAsync(new PersistedCounts { DeadLetter = 1 });
        store.SetupGet(s => s.Admin).Returns(admin.Object);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(probe.Object);
        services.AddSingleton(new MigrationStartupOptions { Mode = mode });
        services.AddSingleton(store.Object);
        services.AddHealthChecks()
            .AddMigrationReadinessCheck()
            .AddWolverineBusReadinessCheck(configuration)
            .AddCheck("untagged", () => HealthCheckResult.Healthy())
            .AddCheck("liveness", () => HealthCheckResult.Unhealthy(), tags: ["live"])
            .AddCheck("monitoring", () => HealthCheckResult.Unhealthy(), tags: ["monitoring", "performance"]);

        await using var provider = services.BuildServiceProvider();
        var report = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync(ReadinessChecks.Includes);

        Assert.Equal(new[] { "pending_migrations", "untagged", "wolverine_bus" }, report.Entries.Keys.Order());
        Assert.Equal(schemaStatus, report.Entries["pending_migrations"].Status);
        Assert.Equal(busStatus, report.Entries["wolverine_bus"].Status);
        probe.Verify(p => p.GetStatusAsync(It.IsAny<CancellationToken>()),
            mode == MigrationMode.Wait ? Times.Once() : Times.Never());
    }

    [Theory]
    [InlineData(MessagingBackendResolver.ConfigurationKey, "MassTransit")]
    [InlineData(MessagingBackendResolver.ConfigurationKey, "1")]
    [InlineData(WolverineMessagingExtensions.TransportKey, "unsupported")]
    public void Readiness_RejectsInvalidMessagingSettings(string key, string value)
    {
        using var configuration = new ConfigurationManager { [key] = value };
        var checks = new ServiceCollection().AddHealthChecks();
        Assert.Throws<InvalidOperationException>(() => checks.AddWolverineBusReadinessCheck(configuration));
    }
}
