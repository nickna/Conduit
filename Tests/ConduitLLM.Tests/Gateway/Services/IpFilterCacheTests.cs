using ConduitLLM.Configuration.Constants;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Caching;
using ConduitLLM.Gateway.Interfaces;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using StackExchange.Redis;
using ZiggyCreatures.Caching.Fusion;

namespace ConduitLLM.Tests.Gateway.Services;

[Trait("Category", "Unit")]
[Trait("Component", "Security")]
public sealed class IpFilterCacheTests
{
    private const string Address = "192.0.2.13";
    private const int KeyId = 23;
    private readonly Mock<IIpFilterRepository> _repository = new(MockBehavior.Strict);
    private readonly Mock<IGlobalSettingsCacheService> _settings = new();

    private IpFilterService Service(IMemoryCache local, ApplicationCacheGeneration generation) =>
        new(_repository.Object, _settings.Object, local, generation, NullLogger<IpFilterService>.Instance);

    private static IpFilterEntity Deny(bool perKey) => new()
    {
        IsEnabled = true,
        IpAddressOrCidr = Address,
        FilterType = IpFilterConstants.BLACKLIST,
        VirtualKeyId = perKey ? KeyId : null
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IsIpAllowedAsync_EditDuringRead_LateLoadCannotReplaceNewRules(bool perKey)
    {
        var options = new ApplicationCacheOptions();
        using var cache = new FusionCache(options.FusionOptions());
        using var generation = new ApplicationCacheGeneration(cache, options, null);
        using var memory = new MemoryCache(new MemoryCacheOptions());
        var reader = Service(memory, generation);
        var handler = Service(memory, generation);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<IReadOnlyList<IpFilterEntity>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        Task<IReadOnlyList<IpFilterEntity>> ReadAsync()
        {
            if (Interlocked.Increment(ref reads) == 1)
            {
                entered.SetResult();
                return release.Task;
            }
            return Task.FromResult<IReadOnlyList<IpFilterEntity>>([Deny(perKey)]);
        }
        if (perKey)
        {
            _repository.Setup(repo => repo.GetEnabledPerKeyAsync(default)).Returns(ReadAsync);
        }
        else
        {
            _repository.Setup(repo => repo.GetEnabledAsync(default)).Returns(ReadAsync);
        }
        Task<bool> CheckAsync() => perKey
            ? reader.IsIpAllowedForVirtualKeyAsync(Address, KeyId)
            : reader.IsIpAllowedAsync(Address);

        var pending = CheckAsync();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await handler.InvalidateCacheAsync();
            Assert.False(await CheckAsync());
        }
        finally
        {
            release.TrySetResult([]);
        }
        Assert.False(await pending.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(await CheckAsync());
        Assert.Equal(2, reads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IsIpAllowedAsync_GenerationUnavailable_UsesDatabaseAndPreservesFailurePosture(bool canceled)
    {
        using var memory = new MemoryCache(new MemoryCacheOptions());
        var metadata = new Mock<IFusionCache>(MockBehavior.Strict);
        metadata.Setup(cache => cache.TryGet<string>(It.IsAny<string>(), It.IsAny<FusionCacheEntryOptions>(), default))
            .Returns(default(MaybeValue<string>));
        metadata.Setup(cache => cache.GetOrSetAsync<string>(It.IsAny<string>(),
            It.IsAny<Func<FusionCacheFactoryExecutionContext<string>, CancellationToken, Task<string>>>(),
            default, It.IsAny<FusionCacheEntryOptions>(), It.IsAny<IEnumerable<string>>(), default))
            .Throws(canceled ? new OperationCanceledException() : new RedisException("unavailable"));
        _settings.Setup(settings => settings.GetSettingValueAsync("IpFilter:DefaultAllow")).ReturnsAsync("false");
        _repository.SetupSequence(repo => repo.GetEnabledAsync(default))
            .ReturnsAsync([new IpFilterEntity { FilterType = IpFilterConstants.WHITELIST, IpAddressOrCidr = Address }])
            .ThrowsAsync(new InvalidOperationException("database unavailable"));
        _repository.SetupSequence(repo => repo.GetEnabledPerKeyAsync(default))
            .ReturnsAsync([Deny(perKey: true)])
            .ThrowsAsync(new InvalidOperationException("database unavailable"));

        using var generation = new ApplicationCacheGeneration(metadata.Object, new ApplicationCacheOptions(), null);
        var service = Service(memory, generation);
        Assert.True(await service.IsIpAllowedAsync(Address));
        Assert.False(await service.IsIpAllowedForVirtualKeyAsync(Address, KeyId));
        Assert.False(await service.IsIpAllowedAsync(Address));
        Assert.True(await service.IsIpAllowedForVirtualKeyAsync(Address, KeyId));
        _repository.Verify(repo => repo.GetEnabledAsync(default), Times.Exactly(2));
        _repository.Verify(repo => repo.GetEnabledPerKeyAsync(default), Times.Exactly(2));
        metadata.VerifyAll();
    }

    [Fact]
    public async Task IsIpAllowedAsync_GenerationTimesOutAfterLoad_EvaluatesRulesWithoutCaching()
    {
        using var memory = new MemoryCache(new MemoryCacheOptions());
        var metadata = new Mock<IFusionCache>(MockBehavior.Strict);
        metadata.SetupSequence(cache => cache.TryGet<string>(It.IsAny<string>(), It.IsAny<FusionCacheEntryOptions>(), default))
            .Returns(MaybeValue<string>.FromValue("initial"))
            .Throws(new TimeoutException());
        _repository.Setup(repo => repo.GetEnabledAsync(default)).ReturnsAsync([Deny(perKey: false)]);

        using var generation = new ApplicationCacheGeneration(metadata.Object, new ApplicationCacheOptions(), null);
        var service = Service(memory, generation);
        Assert.False(await service.IsIpAllowedAsync(Address));
        Assert.Equal(0, memory.Count);
        _repository.Verify(repo => repo.GetEnabledAsync(default), Times.Once);
    }

    [Fact]
    public async Task InvalidateCacheAsync_StorageFailure_RequestsDurableRetryAndPreservesCancellation()
    {
        using var memory = new MemoryCache(new MemoryCacheOptions());
        var metadata = new Mock<IFusionCache>(MockBehavior.Strict);
        var error = new RedisException("unavailable");
        metadata.Setup(cache => cache.RemoveAsync(It.IsAny<string>(), It.IsAny<FusionCacheEntryOptions>(), default))
            .Throws(error);
        using var generation = new ApplicationCacheGeneration(metadata.Object, new ApplicationCacheOptions(), null);
        var service = Service(memory, generation);
        var failure = await Assert.ThrowsAsync<ApplicationCacheInvalidationException>(() => service.InvalidateCacheAsync());
        Assert.Equal(ApplicationCacheDomain.IpFilters, failure.Domain);
        Assert.Same(error, failure.InnerException);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.InvalidateCacheAsync(new CancellationToken(true)));
    }
}
