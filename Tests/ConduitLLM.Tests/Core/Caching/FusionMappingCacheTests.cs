using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Caching;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Services;
using ConduitLLM.Core.Events;
using ConduitLLM.Gateway.Consumers;
using ConduitLLM.Gateway.EventHandlers;
using ConduitLLM.Gateway.Interfaces;
using ConduitLLM.Tests.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging;
using ConduitLLM.Tests.TestHelpers;
using Moq;
using ConduitLLM.Configuration.Constants;
using ZiggyCreatures.Caching.Fusion;

namespace ConduitLLM.Tests.Core.Caching;

[Collection(ApplicationCacheContractCollection.Name)]
public sealed class FusionMappingCacheTests
{
    private static ServiceProvider Host(IModelProviderMappingReader inner, string? redis = null, string? environment = null,
        bool enabled = true, TimeSpan? outageReadTimeout = null, ILogger<FusionModelProviderMappingService>? logger = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["ApplicationCache:Environment"] = environment ?? $"test-{Guid.NewGuid():N}",
            ["ApplicationCache:DistributedReadTimeout"] = outageReadTimeout?.ToString()
                ?? (redis is null ? "00:00:00.250" : RedisCacheTestReadiness.HealthyReadTimeout),
            ["ApplicationCache:Domains:Mappings:Enabled"] = enabled.ToString() }).Build();
        var services = new ServiceCollection().AddLogging();
        if (logger is not null) services.AddSingleton(logger);
        services.AddConduitApplicationCache(configuration, "test", redis ?? "");
        services.AddSingleton<IModelMappingCacheInvalidator, ModelMappingCacheInvalidator>();
        services.AddScoped<IModelProviderMappingReader>(provider => ActivatorUtilities.CreateInstance<FusionModelProviderMappingService>(provider, inner));
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }
    private static ModelProviderMapping Graph() => new()
    {
        Id = 1, ModelAlias = "old", ProviderId = 2, ProviderModelId = "provider-model", ModelProviderTypeAssociationId = 3,
        RoutingPriority = 7, RoutingWeight = 1.2m, ProviderOptions = """{"route":"fallback"}""",
        Provider = new() { Id = 2, ProviderType = ProviderType.OpenAI, BaseUrl = "https://fixture.invalid", Settings = new() { ["account"] = "fixture" },
            TrustProviderReportedCosts = true, ProviderCostMarkupMultiplier = 1.1m },
        ModelProviderTypeAssociation = new() { Id = 3, ModelId = 4, ModelCostId = 5, MaxInputTokens = 2048,
            OperationalCapabilitiesJson = """{"supports_streaming":true}""", QualityScore = 0.9m, ProviderVariation = "int8",
            Model = new() { Id = 4, SupportsChat = true, SupportsVision = true, SupportsImageGeneration = true, ModelParameters = null,
                Series = new() { Id = 6, Name = "Series", Parameters = """{"temperature":{"default":0.5}}""" } },
            ModelCost = new() { Id = 5, IsActive = true, EffectiveDate = DateTime.UtcNow.AddDays(-1), InputCostPerMillionTokens = 0.25m,
                CachedInputWriteCostPerMillionTokens = 0.05m, PricingConfiguration = """{"rules":[]}""" } }
    };
    private static Mock<IModelProviderMappingReader> Inner(ModelProviderMapping value)
    {
        var mock = new Mock<IModelProviderMappingReader>();
        mock.Setup(service => service.GetMappingByModelAliasAsync(It.IsAny<string>())).Returns((string alias) => Task.FromResult(alias == value.ModelAlias ? value : null));
        mock.Setup(service => service.GetMappingsByModelAliasAsync(It.IsAny<string>())).Returns((string alias) => Task.FromResult(alias == value.ModelAlias ? new List<ModelProviderMapping> { value } : []));
        mock.Setup(service => service.GetMappingByIdAsync(1)).ReturnsAsync(value);
        mock.Setup(service => service.GetAllMappingsAsync()).ReturnsAsync([value]);
        return mock;
    }
    private static void AssertGraph(ModelProviderMapping value)
    {
        Assert.True(value.ModelProviderTypeAssociation.Model.SupportsImageGeneration);
        Assert.True(value.Provider.TrustProviderReportedCosts);
        Assert.Equal(1.1m, value.Provider.ProviderCostMarkupMultiplier);
        Assert.Equal("fixture", value.Provider.Settings!["account"]);
        Assert.Equal(2048, value.ModelProviderTypeAssociation.MaxInputTokens);
        Assert.Equal(0.25m, value.ModelProviderTypeAssociation.ModelCost!.InputCostPerMillionTokens);
        Assert.Contains("temperature", value.ModelProviderTypeAssociation.Model.Parameters);
        Assert.Equal(7, value.RoutingPriority);
    }

    [Fact]
    public async Task ConcurrentMissesCoalesceAndEveryGraphIsOwnedByItsCaller()
    {
        var source = Graph();
        var inner = Inner(source);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        inner.Setup(service => service.GetMappingByModelAliasAsync("old")).Returns(async () =>
        { entered.TrySetResult(); await release.Task; return source; });
        using var host = Host(inner.Object);
        var stored = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.GetRequiredKeyedService<IFusionCache>(ApplicationCacheOptions.ServiceKey).Events.Memory.Set += (_, entry) =>
        {
            if (entry.Key.EndsWith(CacheKeys.ModelMapping.ByAlias("old"), StringComparison.Ordinal)) stored.TrySetResult();
        };
        using var scope = host.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IModelProviderMappingReader>();
        var requests = Enumerable.Range(0, 32).Select(_ => service.GetMappingByModelAliasAsync("old")).ToArray();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        // All 32 calls are pending on the same loader. Check coalescing while it is
        // blocked: draining the continuations can outlive the production 100 ms TTL.
        inner.Verify(item => item.GetMappingByModelAliasAsync("old"), Times.Once);
        release.SetResult();
        var results = await Task.WhenAll(requests);
        await stored.Task.WaitAsync(TimeSpan.FromSeconds(5));
        results[0]!.Provider.Settings!.Clear();
        results[0]!.ModelProviderTypeAssociation.Model.SupportsImageGeneration = false;
        source.Provider.Settings!.Clear();
        Assert.All(results.Skip(1), value => AssertGraph(value!));
    }

    [Fact]
    public async Task AliasLookupsNeverReuseIdOrListResults()
    {
        var inner = Inner(Graph());
        using var host = Host(inner.Object);
        using var scope = host.CreateScope();
        var reader = scope.ServiceProvider.GetRequiredService<IModelProviderMappingReader>();

        Assert.NotNull(await reader.GetMappingByIdAsync(1));
        Assert.Null(await reader.GetMappingByModelAliasAsync("id:1"));
        Assert.Single(await reader.GetAllMappingsAsync());
        Assert.Null(await reader.GetMappingByModelAliasAsync("all"));
        Assert.Single(await reader.GetMappingsByModelAliasAsync("old"));
        Assert.Null(await reader.GetMappingByModelAliasAsync("old:all"));
    }

    [Fact]
    public async Task RetainedCacheHitOwnsItsGraphAndNeverReloads()
    {
        var source = Graph();
        var inner = Inner(source);
        using var host = Host(inner.Object);
        using var scope = host.CreateScope();
        var generation = await host.GetRequiredService<ApplicationCacheGeneration>().GetAsync(ApplicationCacheDomain.Mappings);
        // This tests retained reads independently of the production 100 ms write TTL.
        await host.GetRequiredKeyedService<IFusionCache>(ApplicationCacheOptions.ServiceKey).SetAsync<List<MappingCacheSnapshot>>(
            $"mappings:v2:{generation}:{CacheKeys.ModelMapping.ByAlias("old")}", [MappingCacheSnapshot.From(source)],
            new FusionCacheEntryOptions { Duration = TimeSpan.FromMinutes(1) });
        var service = scope.ServiceProvider.GetRequiredService<IModelProviderMappingReader>();
        var first = await service.GetMappingByModelAliasAsync("old");
        first!.Provider.Settings!.Clear();
        source.Provider.Settings!.Clear();
        var cached = await service.GetMappingByModelAliasAsync("old");
        AssertGraph(cached!);
        inner.Verify(item => item.GetMappingByModelAliasAsync("old"), Times.Never);
    }

    [SkippableFact]
    public async Task CompleteIndependentL2NeedsNoRepairAndRenamesExpireEveryReadVariant()
    {
        var redis = Environment.GetEnvironmentVariable("CONDUIT_CACHE_TEST_REDIS");
        Skip.If(string.IsNullOrWhiteSpace(redis), "Set CONDUIT_CACHE_TEST_REDIS for Redis contracts.");
        var value = Graph(); var inner = Inner(value); var environment = $"test-{Guid.NewGuid():N}";
        var logger = new Mock<ILogger<FusionModelProviderMappingService>>(); var logs = logger.CaptureLogMessages();
        using var first = Host(inner.Object, redis, environment, logger: logger.Object); using var firstScope = first.CreateScope();
        using var second = Host(inner.Object, redis, environment, logger: logger.Object); using var secondScope = second.CreateScope();
        await RedisCacheTestReadiness.WarmAsync(first, ApplicationCacheDomain.Mappings);
        await RedisCacheTestReadiness.WarmAsync(second, ApplicationCacheDomain.Mappings);
        var invalidator = firstScope.ServiceProvider.GetRequiredService<IModelMappingCacheInvalidator>();
        var firstReader = firstScope.ServiceProvider.GetRequiredService<IModelProviderMappingReader>();
        await firstReader.GetMappingByIdAsync(1); await firstReader.GetMappingByModelAliasAsync("old");
        await firstReader.GetMappingsByModelAliasAsync("old"); await firstReader.GetAllMappingsAsync();
        await Task.Delay(150); // Require real L2 lifetime beyond the production 100 ms L1.
        var reader = secondScope.ServiceProvider.GetRequiredService<IModelProviderMappingReader>();
        AssertGraph((await reader.GetMappingByIdAsync(1))!); AssertGraph((await reader.GetMappingByModelAliasAsync("old"))!);
        AssertGraph((await reader.GetMappingsByModelAliasAsync("old")).Single()); AssertGraph((await reader.GetAllMappingsAsync()).Single());
        Assert.True(logs.Count == 0, string.Join(Environment.NewLine, logs.Select(log => $"{log.Message}: {log.Exception}")));
        inner.Verify(item => item.GetMappingByIdAsync(1), Times.Once);
        inner.Verify(item => item.GetMappingByModelAliasAsync("old"), Times.Once);
        inner.Verify(item => item.GetAllMappingsAsync(), Times.Once);
        value.ModelAlias = "new"; value.IsEnabled = false;
        await invalidator.InvalidateAsync();
        var deadline = System.Diagnostics.Stopwatch.StartNew();
        while ((await reader.GetMappingByIdAsync(1))!.ModelAlias == "old" && deadline.Elapsed < TimeSpan.FromSeconds(1)) await Task.Delay(5);
        Assert.Null(await reader.GetMappingByModelAliasAsync("old"));
        Assert.Empty(await reader.GetMappingsByModelAliasAsync("old"));
        Assert.Equal("new", (await reader.GetMappingByModelAliasAsync("new"))!.ModelAlias);
        Assert.False((await reader.GetAllMappingsAsync()).Single().IsEnabled);
        inner.Setup(service => service.GetMappingByIdAsync(1)).ReturnsAsync((ModelProviderMapping?)null);
        inner.Setup(service => service.GetAllMappingsAsync()).ReturnsAsync([]);
        inner.Setup(service => service.GetMappingByModelAliasAsync("new")).ReturnsAsync((ModelProviderMapping?)null);
        await invalidator.InvalidateAsync();
        using var restart = Host(inner.Object, redis, environment); using var restartScope = restart.CreateScope();
        await RedisCacheTestReadiness.WarmAsync(restart, ApplicationCacheDomain.Mappings);
        var restarted = restartScope.ServiceProvider.GetRequiredService<IModelProviderMappingReader>();
        Assert.Null(await restarted.GetMappingByIdAsync(1)); Assert.Null(await restarted.GetMappingByModelAliasAsync("new"));
        Assert.Empty(await restarted.GetAllMappingsAsync());
    }

    [SkippableFact]
    public async Task ProviderModelAndAssociationEventsExpireRoutingGraphs()
    {
        var redis = Environment.GetEnvironmentVariable("CONDUIT_CACHE_TEST_REDIS");
        Skip.If(string.IsNullOrWhiteSpace(redis), "Set CONDUIT_CACHE_TEST_REDIS for Redis contracts.");
        var value = Graph(); var inner = Inner(value); var environment = $"test-{Guid.NewGuid():N}";
        using var first = Host(inner.Object, redis, environment); using var scope = first.CreateScope();
        await RedisCacheTestReadiness.WarmAsync(first, ApplicationCacheDomain.Mappings);
        var cache = scope.ServiceProvider.GetRequiredService<IModelProviderMappingReader>();
        var invalidation = first.GetRequiredService<IModelMappingCacheInvalidator>();
        var discovery = Mock.Of<IDiscoveryCacheService>();
        await cache.GetMappingByIdAsync(1);
        value.Provider.BaseUrl = "https://changed.invalid";
        await new ProviderCacheInvalidationHandler(Mock.Of<ISettingsRefreshService>(), discovery,
            NullLogger<ProviderCacheInvalidationHandler>.Instance, invalidation).HandleAsync(new ProviderUpdated { ProviderId = 2 }, new TestEventContext());
        Assert.Equal(value.Provider.BaseUrl, (await cache.GetMappingByIdAsync(1))!.Provider.BaseUrl);
        value.ModelProviderTypeAssociation.Model.SupportsImageGeneration = false;
        await new ModelCacheInvalidationHandler(discovery, Mock.Of<IModelCapabilityService>(),
            NullLogger<ModelCacheInvalidationHandler>.Instance, invalidation).HandleAsync(new ModelUpdated { ModelId = 4 }, new TestEventContext());
        Assert.False((await cache.GetMappingByIdAsync(1))!.ModelProviderTypeAssociation.Model.SupportsImageGeneration);
        value.ModelProviderTypeAssociation.MaxInputTokens = 8192;
        await new DiscoveryCacheInvalidationHandler(discovery, NullLogger<DiscoveryCacheInvalidationHandler>.Instance, invalidation)
            .HandleAsync(new DiscoveryCacheInvalidationRequested(), new TestEventContext());
        using var second = Host(inner.Object, redis, environment); using var secondScope = second.CreateScope();
        await RedisCacheTestReadiness.WarmAsync(second, ApplicationCacheDomain.Mappings);
        Assert.Equal(8192, (await secondScope.ServiceProvider.GetRequiredService<IModelProviderMappingReader>().GetMappingByIdAsync(1))!.ModelProviderTypeAssociation.MaxInputTokens);
        value.ModelProviderTypeAssociation.ModelCost!.InputCostPerMillionTokens = 0.75m;
        await new ModelCostCacheInvalidationHandler(Mock.Of<ConduitLLM.Configuration.Interfaces.IModelCostCacheInvalidator>(), null, discovery,
            NullLogger<ModelCostCacheInvalidationHandler>.Instance, invalidation).HandleAsync(new ModelCostChanged { ModelCostId = 5 }, new TestEventContext());
        Assert.Equal(0.75m, (await cache.GetMappingByIdAsync(1))!.ModelProviderTypeAssociation.ModelCost!.InputCostPerMillionTokens);
    }

    [SkippableFact]
    public async Task OutageFallbackAndReconnectCannotResurrectOldRoutingBeforeRetry()
    {
        var redis = Environment.GetEnvironmentVariable("CONDUIT_CACHE_TEST_REDIS");
        Skip.If(string.IsNullOrWhiteSpace(redis), "Set CONDUIT_CACHE_TEST_REDIS for Redis contracts.");
        await using var proxy = new RedisNetworkProxy(redis!);
        var value = Graph(); var inner = Inner(value);
        using var host = Host(inner.Object, proxy.ConnectionString, outageReadTimeout: TimeSpan.FromMilliseconds(250)); using var scope = host.CreateScope();
        await RedisCacheTestReadiness.WarmAsync(host, ApplicationCacheDomain.Mappings);
        var cache = scope.ServiceProvider.GetRequiredService<IModelProviderMappingReader>();
        var generations = host.GetRequiredService<ApplicationCacheGeneration>();
        var originalGeneration = await generations.GetAsync(ApplicationCacheDomain.Mappings);
        await cache.GetMappingByIdAsync(1);
        proxy.Disconnect(); value.Provider.BaseUrl = "https://current.invalid";
        var handler = new ModelMappingCacheInvalidationHandler(host.GetRequiredService<IModelMappingCacheInvalidator>(),
            Mock.Of<IDiscoveryCacheService>(), NullLogger<ModelMappingCacheInvalidationHandler>.Instance);
        await Assert.ThrowsAsync<ApplicationCacheInvalidationException>(() => handler.HandleAsync(new ModelMappingChanged(), new TestEventContext()));
        Assert.Equal(value.Provider.BaseUrl, (await cache.GetMappingByIdAsync(1))!.Provider.BaseUrl);
        proxy.Reconnect();
        // Deliberately do not retry the invalidation yet. Recovery must fence the old L2 namespace itself.
        var deadline = System.Diagnostics.Stopwatch.StartNew();
        string? repairedGeneration = null;
        while (deadline.Elapsed < TimeSpan.FromSeconds(5))
        {
            try { repairedGeneration = await generations.GetAsync(ApplicationCacheDomain.Mappings); break; }
            catch (Exception ex) when (ex is StackExchange.Redis.RedisException or TimeoutException) { await Task.Delay(10); }
        }
        Assert.NotNull(repairedGeneration);
        Assert.NotEqual(originalGeneration, repairedGeneration);
        await RedisCacheTestReadiness.WarmAsync(host, ApplicationCacheDomain.Mappings);
        Assert.Equal(value.Provider.BaseUrl, (await cache.GetMappingByIdAsync(1))!.Provider.BaseUrl);
        await RedisCacheTestReadiness.RetryRecoveredInvalidationAsync(token =>
            handler.HandleAsync(new ModelMappingChanged(), new TestEventContext { CancellationToken = token }));
        Assert.Equal(value.Provider.BaseUrl, (await cache.GetMappingByIdAsync(1))!.Provider.BaseUrl);
    }

    [Fact]
    public async Task LateMappingLoadCannotRemainInTheCurrentGeneration()
    {
        var old = Graph(); var fresh = Graph(); fresh.Provider.BaseUrl = "https://fresh.invalid";
        var inner = Inner(old);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        inner.Setup(service => service.GetMappingByIdAsync(1)).Returns(async () =>
        { entered.SetResult(); await release.Task; return old; });
        using var host = Host(inner.Object); using var scope = host.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IModelProviderMappingReader>();
        var request = service.GetMappingByIdAsync(1);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await host.GetRequiredService<IModelMappingCacheInvalidator>().InvalidateAsync();
        inner.Setup(item => item.GetMappingByIdAsync(1)).ReturnsAsync(fresh);
        release.SetResult(); await request;
        Assert.Equal(fresh.Provider.BaseUrl, (await service.GetMappingByIdAsync(1))!.Provider.BaseUrl);
    }

    [Fact]
    public async Task BusinessFailureIsNotRetriedAndDisabledRegionNeverReads()
    {
        var inner = Inner(Graph());
        inner.Setup(service => service.GetMappingByIdAsync(1)).ThrowsAsync(new InvalidOperationException("repository failure"));
        using var host = Host(inner.Object); using var scope = host.CreateScope();
        await Assert.ThrowsAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<IModelProviderMappingReader>().GetMappingByIdAsync(1));
        inner.Verify(service => service.GetMappingByIdAsync(1), Times.Once);
        using var disabled = Host(Inner(Graph()).Object, enabled: false); using var disabledScope = disabled.CreateScope();
        AssertGraph((await disabledScope.ServiceProvider.GetRequiredService<IModelProviderMappingReader>().GetMappingByIdAsync(1))!);
    }
}
