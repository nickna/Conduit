using System.Diagnostics.CodeAnalysis;

namespace ConduitLLM.Persistence;

/// <summary>
/// Parses and evaluates the durable function allowlist attached to a virtual key.
/// </summary>
public static class VirtualKeyFunctionAccess
{
    /// <summary>
    /// Parses a canonical comma-separated allowlist. Malformed persisted state fails closed
    /// instead of retaining a valid-looking subset.
    /// </summary>
    public static bool TryParse(
        string? value,
        out HashSet<int> functionConfigurationIds)
    {
        functionConfigurationIds = [];
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        foreach (var component in value.Split(','))
        {
            if (string.IsNullOrWhiteSpace(component) ||
                !int.TryParse(component, out var id) ||
                id <= 0)
            {
                functionConfigurationIds.Clear();
                return false;
            }

            functionConfigurationIds.Add(id);
        }

        return true;
    }

    /// <summary>
    /// Returns whether an active, unexpired key is explicitly entitled to a configuration.
    /// </summary>
    public static bool Allows(
        VirtualKeyRuntimeRecord? key,
        int functionConfigurationId,
        DateTime utcNow) =>
        TryGetActiveAllowlist(key, utcNow, out var allowed) && allowed.Contains(functionConfigurationId);

    /// <summary>Checks every requested configuration against the same key snapshot.</summary>
    public static bool AllowsAll(
        VirtualKeyRuntimeRecord? key,
        IEnumerable<int> functionConfigurationIds,
        DateTime utcNow) =>
        TryGetActiveAllowlist(key, utcNow, out var allowed) && functionConfigurationIds.All(allowed.Contains);

    private static bool TryGetActiveAllowlist(
        VirtualKeyRuntimeRecord? key,
        DateTime utcNow,
        [NotNullWhen(true)] out HashSet<int>? allowed)
    {
        allowed = null;
        return key is { IsEnabled: true } &&
            (key.ExpiresAt is null || key.ExpiresAt > utcNow) &&
            TryParse(key.AllowedFunctionConfigurationIds, out allowed);
    }
}
