using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Configuration.DTOs.VirtualKey;
using ConduitLLM.Configuration.Entities;

namespace ConduitLLM.Admin.Auditing;

internal static class VirtualKeyAudit
{
    public static IReadOnlyList<(string Property, string? OldValue, string? NewValue)> DescribeChanges(
        VirtualKeyUpdateResult result) =>
        result.ChangedProperties.Select(property =>
        {
            var name = property == nameof(VirtualKey.AllowedFunctionConfigurationIds)
                ? nameof(VirtualKeyDto.FunctionConfigurationIds) : property;
            return (name, Describe(name, result.Before), Describe(name, result.Current));
        }).ToArray();

    // Only allow explicitly reviewed fields. Metadata can contain secrets in both keys and values.
    private static string? Describe(string property, VirtualKeyDto key) => property switch
    {
        nameof(key.KeyName) => key.KeyName,
        nameof(key.IsEnabled) => key.IsEnabled.ToString(),
        nameof(key.AllowedModels) => key.AllowedModels is null ? null : string.Join(',', key.AllowedModels),
        nameof(key.FunctionConfigurationIds) => string.Join(',', key.FunctionConfigurationIds),
        nameof(key.ExpiresAt) => key.ExpiresAt?.ToString("o"),
        nameof(key.RateLimitRpm) => key.RateLimitRpm?.ToString(),
        nameof(key.RateLimitRpd) => key.RateLimitRpd?.ToString(),
        nameof(key.RateLimitTpm) => key.RateLimitTpm?.ToString(),
        nameof(key.MaxParallelRequests) => key.MaxParallelRequests?.ToString(),
        nameof(key.RateLimitPriority) => key.RateLimitPriority?.ToString(),
        nameof(key.VirtualKeyGroupId) => key.VirtualKeyGroupId.ToString(),
        nameof(key.ModelRateLimits) => key.ModelRateLimits is { Count: > 0 } limits
            ? string.Join(", ", limits.OrderBy(entry => entry.Key, StringComparer.Ordinal)
                .Select(entry => $"{entry.Key}:rpm={entry.Value?.Rpm?.ToString() ?? "-"},tpm={entry.Value?.Tpm?.ToString() ?? "-"}"))
            : "none",
        _ => "[REDACTED]"
    };
}
