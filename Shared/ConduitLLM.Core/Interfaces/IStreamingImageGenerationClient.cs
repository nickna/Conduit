using ConduitLLM.Core.Models;

namespace ConduitLLM.Core.Interfaces;

/// <summary>Optional capability for providers that stream partial images and a final generated image.</summary>
public interface IStreamingImageGenerationClient
{
    /// <summary>Streams a single image. A successful stream ends with a completed image event.</summary>
    IAsyncEnumerable<ImageGenerationStreamEvent> StreamImageGenerationAsync(
        ImageGenerationRequest request,
        string? apiKey = null,
        CancellationToken cancellationToken = default);
}
