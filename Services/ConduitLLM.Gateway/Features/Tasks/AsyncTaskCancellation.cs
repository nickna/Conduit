using ConduitLLM.Core.Events;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Services;

namespace ConduitLLM.Gateway.Endpoints;

internal enum CancellationOutcome { Missing, Inactive, Requested }

/// <summary>Commit the owned task's transition before signalling local and remote workers.</summary>
public sealed class AsyncTaskCancellation(
    IAsyncTaskService tasks, ICancellableTaskRegistry registry, IEventPublisher events,
    ILogger<AsyncTaskCancellation> logger)
{
    internal const string Image = "image_generation";
    internal const string Video = "video_generation";

    internal async Task<CancellationOutcome> CancelAsync(
        string taskId, int virtualKeyId, CancellationToken cancellationToken, string? expectedType = null)
    {
        var task = await tasks.GetOwnedTaskAsync(taskId, virtualKeyId, logger, cancellationToken);
        if (task is null || (expectedType is not null && task.TaskType != expectedType))
            return CancellationOutcome.Missing;

        // The cached status can race completion. Only the winner of the durable
        // transition should signal a worker. The store owns the Indeterminate rule.
        if (task.State is not (TaskState.Pending or TaskState.Processing) ||
            !await tasks.CancelTaskAsync(taskId, cancellationToken))
            return CancellationOutcome.Inactive;

        try
        {
            registry.TryCancel(taskId);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to signal local worker after cancelling task {TaskId}", taskId);
        }

        switch (task.TaskType)
        {
            case Image:
                events.PublishFireAndForget(new ImageGenerationCancelled
                {
                    TaskId = taskId, VirtualKeyId = virtualKeyId,
                    Reason = "Cancelled by user request", CancelledAt = DateTime.UtcNow,
                    CorrelationId = Guid.NewGuid().ToString()
                }, "cancel image generation", new { TaskId = taskId });
                break;
            case Video:
                events.PublishFireAndForget(new VideoGenerationCancelled
                {
                    RequestId = taskId, CancelledAt = DateTime.UtcNow, CorrelationId = taskId,
                    Reason = "User requested cancellation"
                }, "cancel video generation", new { TaskId = taskId });
                break;
        }
        return CancellationOutcome.Requested;
    }
}
