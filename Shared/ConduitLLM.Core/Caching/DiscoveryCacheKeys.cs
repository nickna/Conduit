namespace ConduitLLM.Core.Caching;

public static class DiscoveryCacheKeys
{
    public static string Build(string? capability = null, int? virtualKeyId = null, bool includePricing = false)
    {
        // Aliases share the canonical variant and skip legacy tool_use entries.
        capability = Services.DiscoveryCapabilities.CanonicalName(capability);
        var suffix = includePricing ? ":with_pricing" : string.Empty;
        if (virtualKeyId.HasValue)
            return capability != null ? $"virtualkey:{virtualKeyId}:capability:{capability}{suffix}" : $"virtualkey:{virtualKeyId}{suffix}";
        return capability != null ? $"capability:{capability}{suffix}" : $"all{suffix}";
    }
}
