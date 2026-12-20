using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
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
    [Fact]
    public async Task ImageCompletion_EnqueuesReportingSeparatelyAndNotifies()
    {
        var message = new ImageGenerationCompleted
        {
            TaskId = "image-task", Cost = 0.02m, Model = "local/image",
            Duration = TimeSpan.FromSeconds(15), Images = [new() { Url = "image.png" }]
        };
        var bus = new Mock<IEventBus>(MockBehavior.Strict);
        var correction = new MediaRequestCostRequested(message.TaskId, message.Cost, message.Model, message.Timestamp);
        bus.Setup(b => b.PublishAsync(correction, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var notifications = new Mock<IImageGenerationNotificationService>(MockBehavior.Strict);
        notifications.Setup(service => service.NotifyImageGenerationCompletedAsync(
            message.TaskId, new[] { "image.png" }, message.Duration, message.Cost)).Returns(Task.CompletedTask);
        var handler = new ImageGenerationCompletedHandler(Mock.Of<IAsyncTaskService>(), bus.Object,
            cache, notifications.Object, NullLogger<ImageGenerationCompletedHandler>.Instance);

        await handler.HandleAsync(message, new TestEventContext());

        bus.VerifyAll();
        notifications.VerifyAll();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CostCorrection_PropagatesFailureForRedeliveryUntilLogExists(bool video)
    {
        var message = new MediaRequestCostRequested("task", 0.02m, "model", DateTime.UtcNow,
            video ? 5 : null, video ? "720x480" : null);
        var logs = new Mock<IRequestLogRepository>(MockBehavior.Strict);
        logs.SetupSequence(r => r.UpdateCostByTaskIdAsync(message.TaskId, message.Cost, message.Model,
                message.DurationSeconds, message.Resolution, message.BilledAtUtc, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false)
            .ThrowsAsync(new TimeoutException())
            .ReturnsAsync(true);
        var handler = new MediaRequestCostRequestedHandler(logs.Object);
        var context = new TestEventContext();

        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(message, context));
        await Assert.ThrowsAsync<TimeoutException>(() => handler.HandleAsync(message, context));
        await handler.HandleAsync(message, context);
        logs.Verify(r => r.UpdateCostByTaskIdAsync(message.TaskId, message.Cost, message.Model,
            message.DurationSeconds, message.Resolution, message.BilledAtUtc, It.IsAny<CancellationToken>()),
            Times.Exactly(3));
    }
}
