using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Gateway.EventHandlers;
using ConduitLLM.Gateway.Interfaces;
using ConduitLLM.Tests.Messaging;

using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;

using Moq;

namespace ConduitLLM.Tests.Gateway.EventHandlers;

public sealed class MediaCompletionCostTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImageCompletion_RecordsActualCostAndStillNotifiesOnLogFailure(bool failLog)
    {
        var message = new ImageGenerationCompleted
        {
            TaskId = "image-task", Cost = 0.02m, Model = "local/image",
            Duration = TimeSpan.FromSeconds(15), Images = [new() { Url = "image.png" }]
        };
        var logs = new Mock<IRequestLogRepository>(MockBehavior.Strict);
        var update = logs.Setup(repo => repo.UpdateCostByTaskIdAsync(message.TaskId, message.Cost,
            message.Model, null, null, message.Timestamp, It.IsAny<CancellationToken>()));
        if (failLog)
            update.ThrowsAsync(new InvalidOperationException("log unavailable"));
        else
            update.ReturnsAsync(true);

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var notifications = new Mock<IImageGenerationNotificationService>(MockBehavior.Strict);
        notifications.Setup(service => service.NotifyImageGenerationCompletedAsync(
            message.TaskId, new[] { "image.png" }, message.Duration, message.Cost)).Returns(Task.CompletedTask);
        var handler = new ImageGenerationCompletedHandler(Mock.Of<IAsyncTaskService>(), logs.Object,
            cache, notifications.Object, NullLogger<ImageGenerationCompletedHandler>.Instance);

        await handler.HandleAsync(message, new TestEventContext());

        logs.VerifyAll();
        notifications.VerifyAll();
    }
}
