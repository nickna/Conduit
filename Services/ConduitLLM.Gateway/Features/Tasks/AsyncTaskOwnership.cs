using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Interfaces;

namespace ConduitLLM.Gateway.Endpoints;

/// <summary>Only return a task when the authenticated virtual key owns it.</summary>
internal static class AsyncTaskOwnership
{
    public static async Task<AsyncTaskStatus?> GetOwnedTaskAsync(
        this IAsyncTaskService tasks, string taskId, int virtualKeyId, ILogger logger,
        CancellationToken cancellationToken = default)
    {
        var task = await tasks.GetTaskStatusAsync(taskId, cancellationToken);
        if (task is null || task.Metadata?.VirtualKeyId == virtualKeyId) return task;

        // Missing ownership and foreign ownership both look like a missing task to the caller.
        logger.LogWarning("Task {TaskId} unavailable for virtual key {VirtualKeyId}", LoggingSanitizer.S(taskId), virtualKeyId);
        return null;
    }
}
