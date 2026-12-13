using System.Text.Json;

using ConduitLLM.Core.Events;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Serialization;
using ConduitLLM.Persistence;

using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;

namespace ConduitLLM.Core.Services
{
    /// <summary>
    /// Core task operations for HybridAsyncTaskService.
    /// </summary>
    public partial class HybridAsyncTaskService
    {
        /// <inheritdoc/>
        public async Task<string> CreateTaskAsync(string taskType, object metadata, CancellationToken cancellationToken = default)
        {
            var taskId = GenerateTaskId();
            var now = DateTime.UtcNow;
            var virtualKeyId = GetVirtualKeyIdFromMetadata(metadata);

            // Create database entity
            var asyncTask = new AsyncTaskRuntimeRecord
            {
                Id = taskId,
                Type = taskType,
                State = (int)TaskState.Pending,
                CreatedAt = now,
                UpdatedAt = now,
                VirtualKeyId = virtualKeyId,
                Metadata = JsonSerializer.Serialize(
                    metadata,
                    metadata.GetType(),
                    AsyncTaskJsonContext.Default),
                Progress = 0
            };

            // Save to database first - this is the critical operation
            await _store.CreateAsync(asyncTask, cancellationToken);
            _logger.LogInformation("Created async task {TaskId} in database", taskId);

            // Create task status for cache
            var taskStatus = new AsyncTaskStatus
            {
                TaskId = taskId,
                TaskType = taskType,
                State = TaskState.Pending,
                CreatedAt = now,
                UpdatedAt = now,
                Metadata = metadata as TaskMetadata,
                Progress = 0
            };

            // Best-effort cache update with resilience
            try
            {
                await CacheTaskStatusAsync(taskId, taskStatus, cancellationToken);
                _logger.LogDebug("Cached task {TaskId} status", taskId);
            }
            catch (Exception ex)
            {
                // Log but don't fail - cache will self-heal on next read
                _logger.LogWarning(ex, "Failed to cache task {TaskId}, will self-heal on next read", taskId);
            }
            
            // Best-effort event publishing
            if (_eventBus != null)
            {
                try
                {
                    await _eventBus.PublishAsync(new AsyncTaskCreated
                    {
                        TaskId = taskId,
                        TaskType = taskType,
                        VirtualKeyId = virtualKeyId
                    }, cancellationToken);
                    _logger.LogDebug("Published AsyncTaskCreated event for task {TaskId}", taskId);
                }
                catch (Exception ex)
                {
                    // Log but don't fail - events are not critical for task creation
                    _logger.LogWarning(ex, "Failed to publish AsyncTaskCreated event for task {TaskId}", taskId);
                }
            }
            
            _logger.LogInformation("Created hybrid async task {TaskId} of type {TaskType}", taskId, taskType);
            
            return taskId;
        }

        /// <inheritdoc/>
        public async Task<string> CreateTaskAsync(string taskType, int virtualKeyId, object metadata, CancellationToken cancellationToken = default)
        {
            var taskId = GenerateTaskId();
            var now = DateTime.UtcNow;

            // Create database entity
            var asyncTask = new AsyncTaskRuntimeRecord
            {
                Id = taskId,
                Type = taskType,
                State = (int)TaskState.Pending,
                CreatedAt = now,
                UpdatedAt = now,
                VirtualKeyId = virtualKeyId,
                Metadata = JsonSerializer.Serialize(
                    metadata,
                    metadata.GetType(),
                    AsyncTaskJsonContext.Default),
                Progress = 0
            };

            // Save to database first - this is the critical operation
            await _store.CreateAsync(asyncTask, cancellationToken);
            _logger.LogInformation("Created async task {TaskId} in database", taskId);

            // Create task status for cache
            var taskStatus = new AsyncTaskStatus
            {
                TaskId = taskId,
                TaskType = taskType,
                State = TaskState.Pending,
                CreatedAt = now,
                UpdatedAt = now,
                Metadata = metadata as TaskMetadata,
                Progress = 0
            };

            // Best-effort cache update with resilience
            try
            {
                await CacheTaskStatusAsync(taskId, taskStatus, cancellationToken);
                _logger.LogDebug("Cached task {TaskId} status", taskId);
            }
            catch (Exception ex)
            {
                // Log but don't fail - cache will self-heal on next read
                _logger.LogWarning(ex, "Failed to cache task {TaskId}, will self-heal on next read", taskId);
            }
            
            // Best-effort event publishing
            if (_eventBus != null)
            {
                try
                {
                    await _eventBus.PublishAsync(new AsyncTaskCreated
                    {
                        TaskId = taskId,
                        TaskType = taskType,
                        VirtualKeyId = virtualKeyId
                    }, cancellationToken);
                    _logger.LogDebug("Published AsyncTaskCreated event for task {TaskId}", taskId);
                }
                catch (Exception ex)
                {
                    // Log but don't fail - events are not critical for task creation
                    _logger.LogWarning(ex, "Failed to publish AsyncTaskCreated event for task {TaskId}", taskId);
                }
            }
            
            _logger.LogInformation("Created hybrid async task {TaskId} of type {TaskType} for VirtualKeyId {VirtualKeyId}", 
                taskId, taskType, virtualKeyId);
            
            return taskId;
        }

        /// <inheritdoc/>
        public async Task<TaskState?> GetPersistedStateAsync(string taskId, CancellationToken cancellationToken = default) =>
            (TaskState?)(await _store.GetByIdAsync(taskId, cancellationToken))?.State;

        /// <inheritdoc/>
        public async Task<AsyncTaskStatus?> GetTaskStatusAsync(string taskId, CancellationToken cancellationToken = default)
        {
            // Only the log value is normalized. Cache and store lookups require the exact ID.
            var loggedTaskId = LoggingSanitizer.S(taskId);
            string? json = null;
            try
            {
                json = await _cache.GetStringAsync(GetTaskKey(taskId), cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Cache read failed for task {TaskId}, falling back to database", loggedTaskId);
            }

            if (!string.IsNullOrEmpty(json))
            {
                try
                {
                    var cachedStatus = JsonSerializer.Deserialize(json, AsyncTaskJsonContext.Default.AsyncTaskStatus);
                    if (cachedStatus is not null)
                    {
                        _logger.LogDebug("Found task {TaskId} in cache, State: {State}", loggedTaskId, cachedStatus.State);
                        return cachedStatus;
                    }
                }
                catch (JsonException)
                {
                    // Task payloads can contain customer data. Keep them out of diagnostics.
                    _logger.LogWarning("Invalid cached status for task {TaskId}, falling back to database", loggedTaskId);
                }
            }

            var dbTask = await _store.GetByIdAsync(taskId, cancellationToken);
            if (dbTask == null)
            {
                _logger.LogDebug("Task {TaskId} not found in database", loggedTaskId);
                return null;
            }

            _logger.LogDebug("Found task {TaskId} in database, State: {State}", loggedTaskId, dbTask.State);

            // Convert database entity to task status
            var taskStatus = ConvertToTaskStatus(dbTask);

            // Re-cache the task with resilience
            try
            {
                await CacheTaskStatusAsync(taskId, taskStatus, cancellationToken, IsTaskCompleted(taskStatus.State));
            }
            catch (Exception ex)
            {
                // Log but don't fail the read operation
                _logger.LogWarning(ex, "Failed to re-cache task {TaskId} after database read", loggedTaskId);
            }

            return taskStatus;
        }

        /// <inheritdoc/>
        public Task UpdateTaskStatusAsync(
            string taskId, 
            TaskState status, 
            int? progress = null,
            object? result = null, 
            string? error = null, 
            CancellationToken cancellationToken = default) =>
            TryUpdateTaskStatusAsync(taskId, status, progress, result, error, cancellationToken);

        private async Task<bool> TryUpdateTaskStatusAsync(
            string taskId, TaskState status, int? progress, object? result, string? error,
            CancellationToken cancellationToken)
        {
            if (_terminalWriter != null && status is not (TaskState.Pending or TaskState.Processing))
            {
                var json = result == null ? null : JsonSerializer.Serialize(result, result.GetType(), AsyncTaskJsonContext.Default);
                return await _terminalWriter.CommitAsync(new(taskId, status, Progress: progress, ResultJson: json, Error: error), cancellationToken);
            }
            // Get task from database to ensure it exists
            var dbTask = await _store.GetByIdAsync(taskId, cancellationToken);
            if (dbTask == null)
            {
                throw new InvalidOperationException($"Task {taskId} not found");
            }
            // Delayed progress notifications cannot reopen a committed terminal task.
            if (status is TaskState.Processing or TaskState.Cancelled && dbTask.State >= (int)TaskState.Completed)
                return false;

            var requestedCancellation = status == TaskState.Cancelled;
            // Cancellation cannot establish whether an in-flight provider accepted
            // work. Preserve that uncertainty before clearing the task's lease.
            if (requestedCancellation && dbTask.ProviderInvocationStartedAt.HasValue &&
                !dbTask.ProviderInvocationCompletedAt.HasValue)
            {
                status = TaskState.Indeterminate;
                error = "Provider outcome is unknown after cancellation; automatic retry is disabled.";
                dbTask.IsRetryable = false;
            }

            // Update database entity
            dbTask.State = (int)status;
            dbTask.UpdatedAt = DateTime.UtcNow;
            
            if (progress.HasValue)
            {
                dbTask.Progress = progress.Value;
            }
            
            if (result != null)
            {
                dbTask.Result = JsonSerializer.Serialize(
                    result,
                    result.GetType(),
                    AsyncTaskJsonContext.Default);
            }
            
            if (!string.IsNullOrEmpty(error))
            {
                dbTask.Error = error;
                
                // If task is being set to pending for retry after a failure
                if (status == TaskState.Pending && dbTask.RetryCount < dbTask.MaxRetries)
                {
                    dbTask.RetryCount++;
                    dbTask.ProgressMessage = $"Retry {dbTask.RetryCount}/{dbTask.MaxRetries} scheduled";
                    
                    // Calculate next retry time if not already set
                    if (dbTask.NextRetryAt == null || dbTask.NextRetryAt <= DateTime.UtcNow)
                    {
                        // Use exponential backoff: 30s * 2^retryCount
                        var baseDelay = 30; // seconds
                        var delaySeconds = baseDelay * Math.Pow(2, dbTask.RetryCount - 1);
                        var maxDelay = 3600; // 1 hour max
                        delaySeconds = Math.Min(delaySeconds, maxDelay);
                        
                        // Add jitter
                        var jitter = new Random().NextDouble() * 0.4 - 0.2; // -0.2 to +0.2
                        delaySeconds = delaySeconds * (1 + jitter);
                        
                        dbTask.NextRetryAt = DateTime.UtcNow.AddSeconds(delaySeconds);
                    }
                }
            }
            
            if (IsTaskCompleted(status))
            {
                dbTask.CompletedAt = DateTime.UtcNow;
                dbTask.LeasedBy = null;
                dbTask.LeaseExpiryTime = null;
            }

            // Save to database
            if (status == TaskState.Processing)
            {
                var version = dbTask.Version;
                if (!await _store.TryUpdateProgressAsync(taskId, version, progress,
                    result is null ? null : dbTask.Result, string.IsNullOrEmpty(error) ? null : error, cancellationToken))
                    return false;

                // Provider acceptance may have updated operation metadata since the initial read.
                dbTask = await _store.GetByIdAsync(taskId, cancellationToken);
                if (dbTask == null || dbTask.Version != version || dbTask.State != (int)status) return false;
            }
            else if (!await _store.UpdateAsync(dbTask, cancellationToken)) return false;

            if (requestedCancellation && status == TaskState.Indeterminate)
                Metrics.MediaTaskIdempotencyMetrics.RecordIndeterminate("api_cancellation");

            // Update cache
            var taskStatus = ConvertToTaskStatus(dbTask);
            await CacheTaskStatusAsync(taskId, taskStatus, cancellationToken, IsTaskCompleted(status));
            
            // Publish event if event bus is available
            if (_eventBus != null)
            {
                await _eventBus.PublishAsync(new AsyncTaskUpdated
                {
                    TaskId = taskId,
                    State = status.ToString(),
                    Progress = dbTask.Progress,
                    IsCompleted = IsTaskCompleted(status)
                }, cancellationToken);
            }
            
            _logger.LogInformation(
                "Updated task {TaskId} status to {Status} with progress {Progress}%", 
                taskId, 
                status, 
                dbTask.Progress);
            return true;
        }

        /// <inheritdoc/>
        public async Task<AsyncTaskStatus> PollTaskUntilCompletedAsync(
            string taskId, 
            TimeSpan pollingInterval, 
            TimeSpan timeout, 
            CancellationToken cancellationToken = default)
        {
            var endTime = DateTime.UtcNow.Add(timeout);
            
            while (DateTime.UtcNow < endTime && !cancellationToken.IsCancellationRequested)
            {
                var status = await GetTaskStatusAsync(taskId, cancellationToken);
                if (status == null)
                {
                    throw new InvalidOperationException($"Task {taskId} not found");
                }

                if (IsTaskCompleted(status.State))
                {
                    return status;
                }

                await Task.Delay(pollingInterval, cancellationToken);
            }

            // If we get here, the task timed out
            await UpdateTaskStatusAsync(taskId, TaskState.TimedOut, error: "Task timed out", cancellationToken: cancellationToken);
            
            var finalStatus = await GetTaskStatusAsync(taskId, cancellationToken);
            return finalStatus!;
        }
    }
}
