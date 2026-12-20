using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Core.Events;

namespace ConduitLLM.Gateway.EventHandlers;

/// <summary>Retry reporting independently of the completion notification and spend update.</summary>
public sealed class MediaRequestCostRequestedHandler(IRequestLogRepository logs)
    : IEventHandler<MediaRequestCostRequested>
{
    public async Task HandleAsync(MediaRequestCostRequested message, IEventContext context)
    {
        // The worker can finish before HTTP accounting commits the submission log.
        // Both a missing row and a transient store error must reach the scheduled retry policy.
        if (!await logs.UpdateCostByTaskIdAsync(message.TaskId, message.Cost, message.Model,
                message.DurationSeconds, message.Resolution, message.BilledAtUtc, context.CancellationToken))
            throw new InvalidOperationException($"Request log for media task {message.TaskId} is not available yet.");
    }
}
