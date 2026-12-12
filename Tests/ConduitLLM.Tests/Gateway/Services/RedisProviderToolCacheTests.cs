using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Gateway.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using StackExchange.Redis;

namespace ConduitLLM.Tests.Gateway.Services;

public sealed class RedisProviderToolCacheTests
{
    private static readonly RedisKey ToolKey = "providertool:openai";
    private readonly Mock<IDatabase> _database = new();
    private readonly Mock<ISubscriber> _subscriber = new();
    private readonly Mock<IBatch> _batch = new();
    private readonly Mock<Func<ProviderType, Task<List<ProviderTool>>>> _fallback = new();

    [Fact]
    public async Task Hit_ReturnsCachedToolsWithoutCallingDatabaseAsync()
    {
        _database.Setup(db => db.StringGetAsync(ToolKey, CommandFlags.None))
            .ReturnsAsync((RedisValue)"""[{"ToolName":"search","Provider":1}]""");

        using (var cache = CreateCache())
        {
            var tools = await cache.GetActiveToolsForProviderAsync(ProviderType.OpenAI, _fallback.Object);
            Assert.Equal("search", Assert.Single(tools).ToolName);
        }

        _fallback.VerifyNoOtherCalls();
        VerifyFlush("hits");
    }

    [Fact]
    public async Task CorruptCachedToolsFallBackOnceAsync()
    {
        _database.Setup(db => db.StringGetAsync(ToolKey, CommandFlags.None)).ReturnsAsync((RedisValue)"{");
        List<ProviderTool> tools = [new() { ToolName = "search", Provider = ProviderType.OpenAI }];
        _fallback.Setup(load => load(ProviderType.OpenAI)).ReturnsAsync(tools);

        using (var cache = CreateCache())
            Assert.Same(tools, await cache.GetActiveToolsForProviderAsync(ProviderType.OpenAI, _fallback.Object));

        _fallback.Verify(load => load(ProviderType.OpenAI), Times.Once);
        VerifyFlush("misses");
    }

    [Fact]
    public async Task UnexpectedCacheReadFaultPropagatesWithoutDatabaseAccessAsync()
    {
        var error = new InvalidOperationException("Unexpected cache failure");
        _database.Setup(db => db.StringGetAsync(ToolKey, CommandFlags.None)).ThrowsAsync(error);
        using var cache = CreateCache();

        Assert.Same(error, await Assert.ThrowsAsync<InvalidOperationException>(() =>
            cache.GetActiveToolsForProviderAsync(ProviderType.OpenAI, _fallback.Object)));
        _fallback.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Miss_WhenRedisWriteFails_ReturnsTheFirstDatabaseResultAsync()
    {
        List<ProviderTool> tools = [new() { ToolName = "search", Provider = ProviderType.OpenAI }];
        _fallback.Setup(load => load(ProviderType.OpenAI)).ReturnsAsync(tools);
        _database.Setup(db => db.StringSetAsync(ToolKey, It.IsAny<RedisValue>(), TimeSpan.FromHours(1)))
            .ThrowsAsync(new RedisException("Write failed"));

        using (var cache = CreateCache())
            Assert.Same(tools, await cache.GetActiveToolsForProviderAsync(ProviderType.OpenAI, _fallback.Object));

        _database.Verify(db => db.StringSetAsync(ToolKey, It.IsAny<RedisValue>(), TimeSpan.FromHours(1)), Times.Once);
        _fallback.Verify(load => load(ProviderType.OpenAI), Times.Once);
        VerifyFlush("misses");
    }

    [Fact]
    public async Task Miss_WhenDatabaseFails_PropagatesTheOriginalErrorWithoutRetryAsync()
    {
        var failure = new InvalidOperationException("Database unavailable");
        _fallback.Setup(load => load(ProviderType.OpenAI)).ThrowsAsync(failure);

        using (var cache = CreateCache())
            Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(
                () => cache.GetActiveToolsForProviderAsync(ProviderType.OpenAI, _fallback.Object)));

        _fallback.Verify(load => load(ProviderType.OpenAI), Times.Once);
        VerifyFlush("misses");
    }

    [Fact]
    public void Dispose_DetachesOnlyTheToolHandlerOnce_AndIgnoresLateMessages()
    {
        var channel = RedisChannel.Literal("ptool_invalidated");
        Action<RedisChannel, RedisValue>? handler = null;
        _subscriber.Setup(s => s.Subscribe(channel, It.IsAny<Action<RedisChannel, RedisValue>>(), CommandFlags.None))
            .Callback<RedisChannel, Action<RedisChannel, RedisValue>, CommandFlags>((_, callback, _) => handler = callback);
        _database.Setup(db => db.KeyDeleteAsync(ToolKey, CommandFlags.None)).ReturnsAsync(true);

        using (var cache = CreateCache())
        {
            Assert.NotNull(handler);
            handler(channel, "OpenAI");
            cache.Dispose();
        }
        handler(channel, "OpenAI");

        _database.Verify(db => db.KeyDeleteAsync(ToolKey, CommandFlags.None), Times.Once);
        _subscriber.Verify(s => s.Subscribe(channel, handler, CommandFlags.None), Times.Once);
        _subscriber.Verify(s => s.Unsubscribe(channel, handler, CommandFlags.FireAndForget), Times.Once);
        _subscriber.VerifyNoOtherCalls();
        VerifyFlush("invalidations");
    }

    private RedisProviderToolCache CreateCache()
    {
        var redis = new Mock<IConnectionMultiplexer>();
        redis.Setup(c => c.GetDatabase(-1, null)).Returns(_database.Object);
        redis.Setup(c => c.GetSubscriber(null)).Returns(_subscriber.Object);
        _database.Setup(db => db.CreateBatch(null)).Returns(_batch.Object);
        return new RedisProviderToolCache(redis.Object, NullLogger<RedisProviderToolCache>.Instance);
    }

    private void VerifyFlush(string counter)
    {
        RedisKey key = $"conduit:cache:providertool:stats:{counter}";
        _batch.Verify(batch => batch.StringIncrementAsync(key, 1L, CommandFlags.None), Times.Once);
        _batch.Verify(batch => batch.Execute(), Times.Once);
        _batch.VerifyNoOtherCalls();
    }
}
