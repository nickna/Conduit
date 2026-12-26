using ConduitLLM.Core.Models;

namespace ConduitLLM.Core.Validation;

/// <summary>Resolve only the supported MiniMax v1 text-to-video price tiers.</summary>
public static class MiniMaxVideoParameters
{
    public static (string Resolution, int Duration) Resolve(string providerModel, VideoGenerationRequest request)
    {
        if (request.ExtensionData?.Keys.Any(key =>
                key.ToLowerInvariant() is "duration" or "video_length" or "resolution" or "model") == true)
        {
            throw new ArgumentException("Use the model, size and duration fields for video requests.");
        }

        // Never substitute a higher resolution or round to another duration tier.
        var duration = request.Duration ?? 6;
        var resolution = request.Size?.ToLowerInvariant() switch
        {
            null or "" => providerModel is "T2V-01" or "T2V-01-Director" ? "720P" : "768P",
            "1280x720" or "720p" => "720P",
            "1366x768" or "768p" => "768P",
            "1920x1080" or "1080p" => "1080P",
            _ => throw new ArgumentException("Unsupported video size.")
        };

        return (providerModel, resolution, duration) switch
        {
            ("T2V-01" or "T2V-01-Director", "720P", 6) => (resolution, duration),
            ("MiniMax-Hailuo-02" or "MiniMax-Hailuo-2.3", "768P", 6 or 10) => (resolution, duration),
            ("MiniMax-Hailuo-02" or "MiniMax-Hailuo-2.3", "1080P", 6) => (resolution, duration),
            _ => throw new ArgumentException("Unsupported text-to-video model, resolution or duration.")
        };
    }
}
