using ConduitLLM.Core.Models;

namespace ConduitLLM.Core.Interfaces;

/// <summary>
/// Compile-time capability for providers and decorators that support video generation.
/// </summary>
public interface IVideoGenerationClient
{
    Task<VideoGenerationResponse> CreateVideoAsync(
        VideoGenerationRequest request,
        string? apiKey = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Optional compile-time capability for video providers that publish polling progress.
/// </summary>
public interface IVideoProgressCallbackClient
{
    /// <summary>
    /// Sets the callback for video jobs started in the current execution context.
    /// Each job keeps its callback through polling and credential failover.
    /// </summary>
    void SetProgressCallback(Func<string, string, int, Task> callback);
}
