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
        DateTime utcNow)
    {
        if (key is null ||
            !key.IsEnabled ||
            key.ExpiresAt is { } expiresAt && expiresAt <= utcNow ||
            !TryParse(key.AllowedFunctionConfigurationIds, out var allowed))
        {
            return false;
        }

        return allowed.Contains(functionConfigurationId);
    }
}
