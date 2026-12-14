using ConduitLLM.Core.Constants;
using ConduitLLM.Core.Services;
using ConduitLLM.Core.Interfaces;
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
    [InlineData(TaskState.Pending, false, TaskState.Cancelled)]
    [InlineData(TaskState.Processing, true, TaskState.Indeterminate)]
    [InlineData(TaskState.Completed, false, TaskState.Completed)]
    [InlineData(TaskState.Indeterminate, true, TaskState.Indeterminate)]
    public async Task CancellationPreservesTerminalAndUnknownProviderOutcomesAsync(
        TaskState initial, bool providerStarted, TaskState expected)
    {
        var task = new AsyncTaskRuntimeRecord
        {
            Id = "job", Type = "image_generation", State = (int)initial,
            ProviderInvocationStartedAt = providerStarted ? DateTime.UtcNow : null
        };
        var store = new Mock<IAsyncTaskRuntimeStore>();
        store.Setup(s => s.GetByIdAsync(task.Id, It.IsAny<CancellationToken>())).ReturnsAsync(task);
        store.Setup(s => s.UpdateAsync(task, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        using var services = new ServiceCollection().AddDistributedMemoryCache().BuildServiceProvider();
        var service = new HybridAsyncTaskService(store.Object, services.GetRequiredService<IDistributedCache>(),
            Mock.Of<ILogger<HybridAsyncTaskService>>());

        Assert.Equal(initial != expected, await service.CancelTaskAsync(task.Id));
        Assert.False(await service.CancelTaskAsync(task.Id));
        Assert.Equal(expected, (TaskState)task.State);
        store.Verify(s => s.UpdateAsync(task, It.IsAny<CancellationToken>()),
            initial == expected ? Times.Never() : Times.Once());
    }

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

        task.State = (int)TaskState.Indeterminate;
        Assert.Equal(TaskState.Indeterminate, await service.GetPersistedStateAsync(id));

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
