using ConduitLLM.Core.Constants;
using ConduitLLM.Core.Services;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;

using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Moq;

namespace ConduitLLM.Tests.Core.Services;

public sealed class AsyncTaskStatusTests
{
    [Theory]
    [InlineData("null")]
    [InlineData("{\"result\":\"private payload\"")]
    public async Task UnusableCacheEntryRecoversFromStoreWithoutLoggingPayload(string cached)
    {
        const string id = "task\r\nidentifier";
        var task = new AsyncTaskRuntimeRecord
        {
            Id = id, Type = "image_generation", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        var store = new Mock<IAsyncTaskRuntimeStore>(MockBehavior.Strict);
        store.Setup(s => s.GetByIdAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(task);
        var logger = new Mock<ILogger<HybridAsyncTaskService>>();
        using var provider = new ServiceCollection().AddDistributedMemoryCache().BuildServiceProvider();
        var cache = provider.GetRequiredService<IDistributedCache>();
        await cache.SetStringAsync(RedisKeys.AsyncTask.Prefix + id, cached);
        var service = new HybridAsyncTaskService(store.Object, cache, logger.Object);

        Assert.Equal(id, (await service.GetTaskStatusAsync(id))?.TaskId);
        Assert.Equal(id, (await service.GetTaskStatusAsync(id))?.TaskId);
        store.Verify(s => s.GetByIdAsync(id, It.IsAny<CancellationToken>()), Times.Once);

        var messages = logger.Invocations.Where(call => call.Method.Name == nameof(ILogger.Log))
            .Select(call => call.Arguments[2].ToString()).ToArray();
        Assert.Contains(messages, message => message!.Contains("task  identifier", StringComparison.Ordinal));
        Assert.All(messages, message =>
        {
            Assert.DoesNotContain(id, message);
            Assert.DoesNotContain("private payload", message);
        });
    }
}
