using System.Text.Json;

using ConduitLLM.Core.Models;
using ConduitLLM.Core.Models.Pricing;
using ConduitLLM.Core.Utilities;

namespace ConduitLLM.Core.Services;

/// <summary>Builds the rule conditions used by previews, estimates and actual charges.</summary>
public static class PricingRuleInputs
{
    /// <summary>Evaluate a preview or a billing copy using the same derived condition keys.</summary>
    public static PricingEvaluationResult Evaluate(this IPricingRulesEvaluator evaluator,
        PricingRulesConfig config, Usage usage) => evaluator.Evaluate(config, Populate(usage), usage);

    // The caller owns this billing copy. Explicit condition values win over usage defaults.
    // Quantities always come from the typed usage fields.
    private static Dictionary<string, object> Populate(Usage usage)
    {
        var parameters = usage.PricingParameters ??= [];
        if (!string.IsNullOrEmpty(usage.VideoResolution) && !parameters.ContainsKey("resolution"))
            parameters["resolution"] = VideoUtils.NormalizeResolution(usage.VideoResolution);
        if (usage.VideoDurationSeconds is double duration)
            parameters.TryAdd("duration", duration);
        if (usage.ImageCount is int count)
            parameters.TryAdd("count", count);
        if (!string.IsNullOrEmpty(usage.ImageResolution))
        {
            parameters.TryAdd("image_resolution", usage.ImageResolution);
            parameters.TryAdd("resolution", usage.ImageResolution);
        }
        if (!string.IsNullOrEmpty(usage.ImageQuality))
        {
            parameters.TryAdd("image_quality", usage.ImageQuality);
            parameters.TryAdd("quality", usage.ImageQuality);
        }
        if (usage.InferenceSteps is int steps)
            parameters.TryAdd("inference_steps", steps);
        return parameters;
    }

    public static Usage ForImage(ImageGenerationRequest request, int count, Usage? providerUsage = null)
    {
        var usage = providerUsage?.CopyForBilling() ?? new Usage();
        if (usage.InferenceSteps is <= 0)
            usage.InferenceSteps = null;
        usage.ImageCount ??= count;
        usage.ImageResolution ??= request.Size;
        usage.ImageQuality ??= request.Quality;
        var parameters = Populate(usage);
        if (!string.IsNullOrEmpty(request.Style))
            parameters.TryAdd("style", request.Style);
        return usage;
    }

    public static Usage ForVideo(VideoGenerationRequest request, double? duration, string? resolution)
    {
        var usage = new Usage { VideoDurationSeconds = duration, VideoResolution = resolution };
        var parameters = Populate(usage);
        if (request.Fps.HasValue)
            parameters["fps"] = request.Fps.Value;
        if (!string.IsNullOrEmpty(request.Style))
            parameters["style"] = request.Style;
        if (request.ExtensionData is not null)
        {
            foreach (var (name, value) in request.ExtensionData)
            {
                var key = name.ToLowerInvariant();
                // Only existing worker pricing options can alter the charge.
                if (key is ("audio" or "with_audio" or "aspect_ratio" or "quality" or "motion_bucket_id") &&
                    value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
                    parameters[key] = value;
            }
        }
        return usage;
    }
}
