namespace ConduitLLM.Core.Models;

/// <summary>An SSE frame and its server-side accounting and storage information.</summary>
/// <param name="Frame">The sanitized wire event including its trailing blank line.</param>
/// <param name="Usage">Provider usage when available. Previews do not count as generated images.</param>
/// <param name="ErrorData">Private provider error data, present only on a failed stream.</param>
/// <param name="CompletedImage">Base64 image data, present only on the final successful event.</param>
public sealed record ImageGenerationStreamEvent(
    string Frame, Usage? Usage = null, string? ErrorData = null, string? CompletedImage = null);
