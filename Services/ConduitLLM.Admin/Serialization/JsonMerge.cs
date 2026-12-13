using System.Text.Json;
using System.Text.Json.Nodes;

namespace ConduitLLM.Admin.Serialization;

/// <summary>Applies RFC 7386 to a JSON value. The target tree may be modified.</summary>
internal static class JsonMerge
{
    // A provider can use nested option keys that differ only by case. Keep the
    // Admin dictionary naming policy, but compare JSON members exactly.
    private static readonly AdminInternalJsonContext AdminObjectContext = new(
        new JsonSerializerOptions(AdminJsonOptions.Create()) { PropertyNameCaseInsensitive = false });

    /// <summary>Use the top-level dictionary names visible on a resource read as the merge target.</summary>
    public static JsonNode? ObjectTarget(Dictionary<string, JsonElement>? current) =>
        current is null ? null : JsonSerializer.SerializeToNode(current, AdminObjectContext.DictionaryStringJsonElement);

    public static JsonNode? Apply(JsonNode? target, JsonNode? patch)
    {
        if (patch is not JsonObject patchObject)
            return patch?.DeepClone();

        var targetObject = target as JsonObject ?? [];
        foreach (var property in patchObject)
        {
            if (property.Value is null)
            {
                targetObject.Remove(property.Key);
                continue;
            }

            targetObject[property.Key] = Apply(
                targetObject[property.Key]?.DeepClone(),
                property.Value);
        }

        return targetObject;
    }
}
