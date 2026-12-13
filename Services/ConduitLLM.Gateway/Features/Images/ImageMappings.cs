using System.Text.Json;
using ConduitLLM.Core.Constants;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.Serialization;
using ConduitLLM.Gateway.UsageTracking;

namespace ConduitLLM.Gateway.Endpoints;

internal static class ImageMappings
{
    internal static ImageUsageContext ToUsageContext(ImageGenerationRequest request, string alias) => new()
    {
        Model = alias,
        Quality = request.Quality,
        Size = request.Size,
        N = request.N,
        Style = request.Style
    };

    internal static string ToQueuedMetadata(string taskId, ImageGenerationRequest request) =>
        JsonSerializer.Serialize(
            new MediaTaskAccountingMetadata(
                "image", taskId, TaskStateConstants.Queued,
                ImageCount: request.N, Quality: request.Quality, Size: request.Size, Style: request.Style),
            GatewayInternalJsonContext.Default.MediaTaskAccountingMetadata);

    internal static AsyncTaskStatusResponse ToStatus(AsyncTaskStatus task) => new()
    {
        TaskId = task.TaskId,
        Status = TaskStateConstants.FromTaskState(task.State),
        CreatedAt = task.CreatedAt,
        UpdatedAt = task.UpdatedAt,
        CompletedAt = task.CompletedAt,
        Progress = task.Progress,
        Result = task.State == TaskState.Completed ? task.Result : null,
        Error = task.State == TaskState.Failed ? task.Error : null
    };
}
