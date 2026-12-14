using ConduitLLM.Core.Interfaces;

namespace ConduitLLM.Gateway.Endpoints;

internal enum CancellationOutcome { Missing, Inactive, Requested }

/// <summary>Commit the owned task's transition before signalling local and remote workers.</summary>
public sealed class AsyncTaskCancellation(
    IAsyncTaskService tasks, ICancellableTaskRegistry registry,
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
        if (!await tasks.CancelTaskAsync(taskId, cancellationToken))
            return CancellationOutcome.Inactive;

        try
        {
            registry.TryCancel(taskId);
        }
        catch (AggregateException ex)
        {
            // CancellationTokenSource aggregates errors from callbacks. The remote signal is already in the outbox.
            logger.LogWarning(ex, "A local cancellation callback failed for task {TaskId}", LoggingSanitizer.S(taskId));
        }

        return CancellationOutcome.Requested;
    }
}
