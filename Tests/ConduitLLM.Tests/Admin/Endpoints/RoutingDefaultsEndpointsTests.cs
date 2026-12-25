using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Configuration.Services;
using ConduitLLM.Core.Consumers;
using ConduitLLM.Core.Events;
using ConduitLLM.Tests.TestInfrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Moq;

namespace ConduitLLM.Tests.Admin.Endpoints;

public sealed class RoutingDefaultsEndpointsTests : IDisposable
{
    private const string Defaults = "/v1/admin/routing-configurations/routing/defaults";
    private const string ByKey = "/v1/admin/global-settings/by-key";
    private readonly SqliteTestDatabase _database = new();
    private readonly Mock<IEventBus> _events = new();
    private readonly AdminEndpointTestHost _host;
    private readonly GlobalSettingRepository _repository;

    public RoutingDefaultsEndpointsTests()
    {
        var factory = _database.CreateDbContextFactory();
        _repository = new GlobalSettingRepository(factory, NullLogger<GlobalSettingRepository>.Instance);
        _host = AdminEndpointTestHost.Create(services =>
        {
            services.AddSingleton(factory);
            services.AddSingleton<IGlobalSettingRepository>(_repository);
            services.AddSingleton(_events.Object);
            services.AddScoped<IAdminGlobalSettingService, AdminGlobalSettingService>();
        }, endpoints =>
        {
            endpoints.MapConfigurationEndpoints();
            endpoints.MapGlobalSettingsEndpoints();
        }, useExceptionHandling: true);
    }

    [Fact]
    public async Task StructuredAndIndependentEditsRefreshWarmGatewayAndUseTheSeparateSwitch()
    {
        await _repository.UpsertAsync("Routing.Defaults", """{"chatRoutingEnabled":false,"speedWeight":0.55}""");
        var reads = new Mock<IGlobalSettingRepository>();
        reads.Setup(repository => repository.ListAsync(It.IsAny<CancellationToken>()))
            .Returns((CancellationToken token) => _repository.ListAsync(token));
        using var gateway = new ServiceCollection().AddSingleton(reads.Object).BuildServiceProvider();
        var cache = new GlobalSettingsCacheService(gateway.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<GlobalSettingsCacheService>.Instance);
        await cache.ReloadAllSettingsAsync();
        reads.Invocations.Clear();
        var handler = new GlobalSettingCacheInvalidationHandler(cache, NullLogger<GlobalSettingCacheInvalidationHandler>.Instance);
        var notifications = new List<GlobalSettingChanged>();
        _events.Setup(bus => bus.PublishAsync(It.IsAny<GlobalSettingChanged>(), It.IsAny<CancellationToken>()))
            .Returns(async (GlobalSettingChanged message, CancellationToken _) =>
            {
                notifications.Add(message);
                await handler.HandleAsync(message, Mock.Of<IEventContext>());
            });

        var initial = await ReadAsync();
        Assert.True(initial.ChatRoutingEnabled);
        Assert.Equal(0.55m, initial.SpeedWeight);
        Assert.Null(await cache.GetSettingValueAsync("Routing.Chat.Enabled"));

        var update = new RoutingDefaultsDto { ChatRoutingEnabled = false, CostWeight = 0.645m, MappingPriority = 17 };
        (await _host.Client.PutAsJsonAsync(Defaults, update)).EnsureSuccessStatusCode();
        Assert.Equal(["Routing.Defaults", "Routing.Chat.Enabled"], notifications.Select(change => change.SettingKey));
        Assert.Equal(["Updated", "Created"], notifications.Select(change => change.ChangeType));
        Assert.Equal(notifications[0].CorrelationId, notifications[1].CorrelationId);
        Assert.NotEqual(notifications[0].EventId, notifications[1].EventId);
        reads.Verify(repository => repository.ListAsync(It.IsAny<CancellationToken>()), Times.Once);
        Assert.All(notifications, change => Assert.True(change.SettingId > 0));
        var disabled = cache.GetRoutingDefaults();
        Assert.False(disabled.ChatRoutingEnabled);
        Assert.Equal(0.645m, disabled.CostWeight);
        var stored = await cache.GetSettingValueAsync("Routing.Defaults");
        using var document = JsonDocument.Parse(stored!);
        Assert.False(document.RootElement.TryGetProperty("chatRoutingEnabled", out _));
        Assert.Equal(0.645m, document.RootElement.GetProperty("costWeight").GetDecimal());
        Assert.False(bool.Parse((await cache.GetSettingValueAsync("Routing.Chat.Enabled"))!));
        var saved = await ReadAsync();
        Assert.False(saved.ChatRoutingEnabled);
        Assert.Equal(17, saved.MappingPriority);

        const string policy = """{"chatRoutingEnabled":true,"speedWeight":0.9}""";
        (await WriteKeyAsync("Routing.Defaults", policy)).EnsureSuccessStatusCode();
        Assert.Equal(policy, await cache.GetSettingValueAsync("Routing.Defaults"));
        Assert.False((await ReadAsync()).ChatRoutingEnabled);
        (await WriteKeyAsync("Routing.Chat.Enabled", "true")).EnsureSuccessStatusCode();
        reads.Verify(repository => repository.ListAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
        var enabled = await ReadAsync();
        Assert.True(enabled.ChatRoutingEnabled);
        Assert.Equal(0.9m, enabled.SpeedWeight);
        Assert.Equal(enabled, cache.GetRoutingDefaults());
        Assert.False(disabled.ChatRoutingEnabled);
        Assert.True(bool.Parse((await cache.GetSettingValueAsync("Routing.Chat.Enabled"))!));
        Assert.Equal(policy, await cache.GetSettingValueAsync("Routing.Defaults"));
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData("{", "False", false)]
    [InlineData("[]", "true", true)]
    [InlineData("""{"speedWeight":0.9,"costWeight":-1}""", "broken", true)]
    public async Task MissingOrMalformedStorageUsesBuiltInPolicyAndEffectiveSwitch(string? json, string? value, bool enabled)
    {
        if (json is not null) await _repository.UpsertAsync("Routing.Defaults", json);
        if (value is not null) await _repository.UpsertAsync("Routing.Chat.Enabled", value);

        var response = await ReadAsync();
        Assert.Equal(enabled, response.ChatRoutingEnabled);
        Assert.Equal(0.30m, response.SpeedWeight);
        Assert.Equal(0.40m, response.CostWeight);
        Assert.Equal("Balanced", response.Strategy);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""{"costWeight":"cheap"}""")]
    [InlineData("""{"costWeight":"0.6"}""")]
    [InlineData("""{"affinityTtlSeconds":"3600"}""")]
    [InlineData("""{"costWeight":0,"speedWeight":0,"qualityWeight":0}""")]
    [InlineData("""{"strategy":null}""")]
    [InlineData("""{"strategy":"Unknown"}""")]
    [InlineData("""{"qualityWeight":1.1}""")]
    [InlineData("""{"affinityTtlSeconds":0}""")]
    [InlineData("""{"affinityTtlSeconds":86401}""")]
    [InlineData("""{"maxAffinityScorePenalty":-0.1}""")]
    [InlineData("""{"mappingWeight":0.09}""")]
    [InlineData("""{"mappingWeight":2.01}""")]
    public async Task InvalidPoliciesAreRejectedOnBothWritePaths(string json)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await _host.Client.PutAsync(Defaults, content)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await WriteKeyAsync("Routing.Defaults", json)).StatusCode);
        Assert.Empty(await _repository.ListAsync());
        _events.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task FailureOnSecondWriteRollsBackAndPublishesNothing()
    {
        await _repository.UpsertAsync("Routing.Defaults", "{}");
        await _repository.UpsertAsync("Routing.Chat.Enabled", "True");
        await using var context = _database.CreateContext();
        await context.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER fail_switch BEFORE UPDATE ON "GlobalSettings"
            WHEN NEW."Key" = 'Routing.Chat.Enabled'
            BEGIN SELECT RAISE(ABORT, 'switch write rejected'); END;
            """);

        var response = await _host.Client.PutAsJsonAsync(Defaults,
            new RoutingDefaultsDto { ChatRoutingEnabled = false, CostWeight = 0.1m });

        Assert.False(response.IsSuccessStatusCode);
        Assert.Equal("{}", (await _repository.GetByKeyAsync("Routing.Defaults"))!.Value);
        Assert.Equal("True", (await _repository.GetByKeyAsync("Routing.Chat.Enabled"))!.Value);
        _events.VerifyNoOtherCalls();
    }

    private async Task<RoutingDefaultsDto> ReadAsync() =>
        (await _host.Client.GetFromJsonAsync<RoutingDefaultsDto>(Defaults))!;

    private Task<HttpResponseMessage> WriteKeyAsync(string key, string value) =>
        _host.Client.PutAsJsonAsync(ByKey, new UpdateGlobalSettingByKeyDto { Key = key, Value = value });

    public void Dispose()
    {
        _host.Dispose();
        _database.Dispose();
    }
}
