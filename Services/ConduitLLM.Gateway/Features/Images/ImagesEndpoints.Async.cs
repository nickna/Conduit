using ConduitLLM.Core.Models;
using ConduitLLM.Core.Constants;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Gateway.Metrics;
using ConduitLLM.Gateway.UsageTracking;
using GatewayOpsMetrics = ConduitLLM.Gateway.Services.GatewayOperationsMetricsService;
using ConduitLLM.Gateway.DTOs;

namespace ConduitLLM.Gateway.Endpoints
{
    public partial class ImagesEndpoints
    {
        /// <summary>
        /// Creates an async image generation task.
        /// </summary>
        /// <param name="request">The image generation request.</param>
        /// <returns>Task information with status URL.</returns>
        public async Task<IResult> CreateImageAsync(ImageGenerationRequest request)
        {
            using var activity = GatewayRequestMetrics.StartImageGenerationActivity(
                request.Model ?? "unknown", isAsync: true);

            try
            {
                if (string.IsNullOrWhiteSpace(request.Prompt))
                    return MissingPrompt();

                var modelName = request.Model ??= "dall-e-2";
                if (await ResolveImageMappingAsync(modelName) is null)
                    return UnsupportedImageModel(modelName);

                if (CurrentVirtualKeyId is not int virtualKeyId)
                    return MissingVirtualKey();

                // Submission estimates are staged only after mapping and owner checks.
                var accounting = StartAccounting(request, virtualKeyId, modelName);
                accounting.RecordProviderUsage(new Usage
                {
                    ImageCount = request.N,
                    ImageQuality = request.Quality,
                    ImageResolution = request.Size
                }, modelName, UsageEvidenceSource.SubmissionEstimate);

                // Get virtual key information from service
                var virtualKey = await _virtualKeyService.GetVirtualKeyInfoForValidationAsync(virtualKeyId);
                if (virtualKey == null)
                {
                    return OpenAIError(401, "Virtual key not found", "unauthorized");
                }

                var taskId = await _generation.SubmitAsync(request, virtualKeyId, virtualKey.KeyHash,
                    HttpContext.User.FindFirst("sub")?.Value ?? "anonymous", HttpContext.RequestAborted);
                _logger.LogInformation("Created async image generation task {TaskId} for model {Model} and published event",
                    LoggingSanitizer.S(taskId), LoggingSanitizer.S(modelName));

                // Return accepted response with task information
                var response = new AsyncTaskResponse
                {
                    TaskId = taskId,
                    Status = TaskStateConstants.Queued,
                    CheckStatusUrl = _links.GetUriByName(HttpContext, ImageEndpointsRegistration.StatusRouteName,
                        new RouteValueDictionary { ["taskId"] = taskId }),
                    CreatedAt = DateTime.UtcNow
                };
                accounting.RecordMetadata(ImageMappings.ToQueuedMetadata(taskId, request));
                GatewayOpsMetrics.RecordMediaOperation("generate", "image_async", "queued");
                return Accepted(response);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !HttpContext.RequestAborted.IsCancellationRequested)
            {
                _logger.LogError(ex, "Error creating async image generation task");
                GatewayOpsMetrics.RecordMediaOperation("generate", "image_async", "error");
                return OpenAIError(500, "An error occurred while creating the task", "internal_error", "server_error");
            }
        }

        /// <summary>
        /// Gets the status of an async image generation task.
        /// </summary>
        /// <param name="taskId">The task ID.</param>
        /// <returns>Current task status and results if completed.</returns>
        public async Task<IResult> GetGenerationStatus(string taskId)
        {
            try
            {
                if (CurrentVirtualKeyId is not int virtualKeyId)
                    return MissingVirtualKey();

                var task = await GetOwnedTaskAsync(taskId, virtualKeyId);
                return task is null ? TaskNotFound() : Ok(ImageMappings.ToStatus(task));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !HttpContext.RequestAborted.IsCancellationRequested)
            {
                _logger.LogError(ex, "Error getting task status for {TaskId}", LoggingSanitizer.S(taskId));
                return OpenAIError(500, "An error occurred while getting task status", "internal_error", "server_error");
            }
        }

        /// <summary>
        /// Cancels an async image generation task.
        /// </summary>
        /// <param name="taskId">The task ID to cancel.</param>
        /// <returns>Cancellation result.</returns>
        public async Task<IResult> CancelGeneration(string taskId)
        {
            try
            {
                if (CurrentVirtualKeyId is not int virtualKeyId)
                    return MissingVirtualKey();

                var task = await GetOwnedTaskAsync(taskId, virtualKeyId);
                if (task is null)
                    return TaskNotFound();

                // Check if task can be cancelled
                if (task.State == TaskState.Completed || task.State == TaskState.Failed || task.State == TaskState.Cancelled)
                {
                    return OpenAIError(400, "Task has already completed", "invalid_operation");
                }

                // Publish cancellation event using the task owner's virtual key ID
                PublishEventFireAndForget(new ImageGenerationCancelled
                {
                    TaskId = taskId,
                    VirtualKeyId = virtualKeyId,
                    Reason = "Cancelled by user request",
                    CancelledAt = DateTime.UtcNow,
                    CorrelationId = Guid.NewGuid().ToString()
                }, "cancel image generation", new { TaskId = taskId });

                _logger.LogInformation("Published cancellation event for image generation task {TaskId}", LoggingSanitizer.S(taskId));

                return Ok(new TaskCancellationResponse("Task cancellation requested", taskId));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !HttpContext.RequestAborted.IsCancellationRequested)
            {
                _logger.LogError(ex, "Error cancelling task {TaskId}", LoggingSanitizer.S(taskId));
                return OpenAIError(500, "An error occurred while cancelling the task", "internal_error", "server_error");
            }
        }

        private async Task<AsyncTaskStatus?> GetOwnedTaskAsync(string taskId, int virtualKeyId)
        {
            var task = await _taskService.GetTaskStatusAsync(taskId, HttpContext.RequestAborted);
            if (AsyncTaskOwnership.IsOwnedBy(task, virtualKeyId))
                return task;

            // Absent, unverifiable and foreign tasks have the same customer-facing response.
            _logger.LogWarning("Image task {TaskId} unavailable for virtual key {VirtualKeyId}", LoggingSanitizer.S(taskId), virtualKeyId);
            return null;
        }

        private static IResult MissingVirtualKey() =>
            OpenAIError(401, "Virtual key not found in request context", "unauthorized");

        private static IResult TaskNotFound() =>
            OpenAIError(404, "Task not found", "not_found", "invalid_request_error", "task_id");
    }
}
