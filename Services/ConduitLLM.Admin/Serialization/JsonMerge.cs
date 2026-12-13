using System.Text.Json;
using System.Text.Json.Nodes;

namespace ConduitLLM.Admin.Serialization;

/// <summary>Applies RFC 7386 to a JSON value. The target tree may be modified.</summary>
internal static class JsonMerge
{
    private static readonly AdminInternalJsonContext ObjectContext = new(new JsonSerializerOptions());
    private static readonly JsonNamingPolicy? ReadKeyPolicy = AdminJsonOptions.Create().DictionaryKeyPolicy;

    public static JsonNode? ApplyObject(Dictionary<string, JsonElement>? current, JsonNode? patch)
    {
        var target = current is null ? null : JsonSerializer.SerializeToNode(current, ObjectContext.DictionaryStringJsonElement);
        // GET applies its dictionary key policy only at the top level. Resolve those names
        // against the original keys without renaming stored options or nested JSON members.
        var readNames = current is not null && ReadKeyPolicy is { } policy
            ? current.Keys.ToLookup(policy.ConvertName, StringComparer.Ordinal)
            : null;
        return Apply(target, patch, readNames);
    }

    private static JsonNode? Apply(JsonNode? target, JsonNode? patch, ILookup<string, string>? readNames = null)
    {
        if (patch is not JsonObject patchObject)
            return patch?.DeepClone();

        var targetObject = target as JsonObject ?? [];
        foreach (var property in patchObject)
        {
            var key = property.Key;
            if (readNames is not null && !targetObject.ContainsKey(key))
            {
                key = readNames[key].ToArray() switch
                {
                    [] => key,
                    [var stored] => stored,
                    _ => throw new InvalidOperationException($"Provider option '{key}' is ambiguous. Use the exact stored name.")
                };
            }

            if (property.Value is null)
            {
                targetObject.Remove(key);
                continue;
            }

            targetObject[key] = Apply(targetObject[key]?.DeepClone(), property.Value);
        }

        return targetObject;
    }
}
