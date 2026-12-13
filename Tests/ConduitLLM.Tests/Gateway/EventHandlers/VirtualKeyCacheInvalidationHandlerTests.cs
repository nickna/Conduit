using ConduitLLM.Core.Events;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Gateway.EventHandlers;
using ConduitLLM.Tests.Messaging;
using Moq;

namespace ConduitLLM.Tests.Gateway.EventHandlers;

public sealed class VirtualKeyCacheInvalidationHandlerTests
{
    [Fact]
    public async Task EachEventQueuesItsOwnHashAndOriginalPriorityEvidenceOnce()
    {
        var queue = new Mock<IBatchCacheInvalidationService>();
        var handler = new VirtualKeyCacheInvalidationHandler(queue.Object);
        var context = new TestEventContext();
        var created = new VirtualKeyCreated { KeyHash = "created" };
        var updated = new VirtualKeyUpdated { KeyHash = "updated", ChangedProperties = ["IsEnabled"] };
        var deleted = new VirtualKeyDeleted { KeyHash = "deleted" };
        var spent = new SpendUpdated { KeyHash = "spent" };

        await handler.HandleAsync(created, context);
        await handler.HandleAsync(updated, context);
        await handler.HandleAsync(deleted, context);
        await handler.HandleAsync(spent, context);

        queue.Verify(q => q.QueueInvalidationAsync(created.KeyHash, created, CacheType.VirtualKey), Times.Once);
        queue.Verify(q => q.QueueInvalidationAsync(updated.KeyHash, updated, CacheType.VirtualKey), Times.Once);
        queue.Verify(q => q.QueueInvalidationAsync(deleted.KeyHash, deleted, CacheType.VirtualKey), Times.Once);
        queue.Verify(q => q.QueueInvalidationAsync(spent.KeyHash, spent, CacheType.VirtualKey), Times.Once);
        queue.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task UpdatePropagatesQueueFailureForTransportRetry()
    {
        var queue = new Mock<IBatchCacheInvalidationService>();
        var updated = new VirtualKeyUpdated { KeyHash = "updated" };
        queue.Setup(q => q.QueueInvalidationAsync(updated.KeyHash, updated, CacheType.VirtualKey))
            .ThrowsAsync(new TimeoutException());

        var handler = new VirtualKeyCacheInvalidationHandler(queue.Object);
        await Assert.ThrowsAsync<TimeoutException>(() => handler.HandleAsync(updated, new TestEventContext()));
    }
}
