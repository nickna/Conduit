using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Interfaces;

namespace ConduitLLM.Gateway.EventHandlers;

/// <summary>Forward the original event so the shared queue owns priority and batching.</summary>
public sealed class VirtualKeyCacheInvalidationHandler(IBatchCacheInvalidationService batchService) :
    IEventHandler<VirtualKeyCreated>,
    IEventHandler<VirtualKeyUpdated>,
    IEventHandler<VirtualKeyDeleted>,
    IEventHandler<SpendUpdated>
{
    public Task HandleAsync(VirtualKeyCreated message, IEventContext context) =>
        batchService.QueueInvalidationAsync(message.KeyHash, message, CacheType.VirtualKey);

    public Task HandleAsync(VirtualKeyUpdated message, IEventContext context) =>
        batchService.QueueInvalidationAsync(message.KeyHash, message, CacheType.VirtualKey);

    public Task HandleAsync(VirtualKeyDeleted message, IEventContext context) =>
        batchService.QueueInvalidationAsync(message.KeyHash, message, CacheType.VirtualKey);

    public Task HandleAsync(SpendUpdated message, IEventContext context) =>
        batchService.QueueInvalidationAsync(message.KeyHash, message, CacheType.VirtualKey);
}
