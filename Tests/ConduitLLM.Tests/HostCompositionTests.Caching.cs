using ConduitLLM.Configuration.Utilities;
using ConduitLLM.Core.Caching;
using ConduitLLM.Core.Interfaces;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace ConduitLLM.Tests;

public sealed partial class HostCompositionTests
{
    private const string HostRedis = "127.0.0.1:16379,abortConnect=false";
    private const string LegacyRedis = "127.0.0.1:26379,abortConnect=false";

    [Theory]
    [InlineData(null, null, null, null, null)]
    [InlineData(null, "Redis", null, null, null)]
    [InlineData(null, null, LegacyRedis, null, null)]
    [InlineData(null, "Memory", LegacyRedis, "ignored:", null)]
    [InlineData(null, "Redis", LegacyRedis, null, "conduitllm-cache")]
    [InlineData(null, "rEdIs", LegacyRedis, "legacy:", "legacy:")]
    [InlineData(HostRedis, null, null, null, "conduit:")]
    [InlineData(HostRedis, "Memory", null, null, "conduit:")]
    [InlineData(HostRedis, "Redis", LegacyRedis, "legacy:", "conduit:")]
    public void AdminDistributedCache_UsesHostRedisThenExplicitLegacyRedisThenMemory(
        string? hostRedis, string? cacheType, string? legacyConnection, string? legacyPrefix, string? expectedPrefix)
    {
        using var variables = new CompositionEnvironment(hostRedis);
        var builder = CreateBuilder(false, "Production");
        builder.Configuration["Cache:CacheType"] = cacheType;
        builder.Configuration["Cache:RedisConnectionString"] = legacyConnection;
        builder.Configuration["Cache:RedisInstanceName"] = legacyPrefix;
        builder.Configuration["Cache:MaxCacheItems"] = legacyConnection is null ? null : "321";

        ConduitLLM.Admin.Program.ConfigureCoreServices(builder, NullLogger.Instance);
        var registration = Assert.Single(builder.Services, d =>
            d.ServiceType == typeof(IDistributedCache) && !d.IsKeyedService);
        Assert.Equal(ServiceLifetime.Singleton, registration.Lifetime);
        using var provider = builder.Services.BuildServiceProvider(validateScopes: true);
        var cache = provider.GetRequiredService<IDistributedCache>();
        if (expectedPrefix is null)
        {
            Assert.IsType<MemoryDistributedCache>(cache);
        }
        else
        {
            Assert.IsAssignableFrom<RedisCache>(cache);
            var options = provider.GetRequiredService<IOptions<RedisCacheOptions>>().Value;
            Assert.Equal(expectedPrefix, options.InstanceName);
            Assert.Equal(hostRedis is null ? legacyConnection : RedisUrlParser.ParseRedisUrl(hostRedis), options.Configuration);
        }

        Assert.Equal(legacyConnection is null ? null : 321L, provider.GetRequiredService<IOptions<MemoryCacheOptions>>().Value.SizeLimit);
        // The legacy Cache section controls only the unkeyed distributed cache.
        Assert.Equal(hostRedis is not null, builder.Services.Any(d => d.ServiceType == typeof(IConnectionMultiplexer)));
        Assert.Equal(hostRedis is not null, builder.Services.Any(d => d.ServiceType == typeof(IProviderErrorTrackingService)));
        Assert.Equal(hostRedis is not null, builder.Services.Any(d =>
            d.ServiceType == typeof(IDistributedCache) && Equals(d.ServiceKey, ApplicationCacheOptions.ServiceKey)));
    }

    [Fact]
    public void Gateway_LegacyCacheSettingsDoNotSatisfyRequiredRedisConfiguration()
    {
        using var variables = new CompositionEnvironment(null);
        var builder = CreateBuilder(true, "Production");
        global::Program.ConfigureBasicSettings(builder);
        builder.Configuration["Cache:CacheType"] = "Redis";
        builder.Configuration["Cache:RedisConnectionString"] = LegacyRedis;

        var error = Assert.Throws<InvalidOperationException>(() => global::Program.ConfigureRuntimeServices(builder));
        Assert.Contains("Redis is required", error.Message);
    }
}
