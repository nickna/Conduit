using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace ConduitLLM.Admin.Serialization;

/// <summary>
/// A typed update and the fields supplied by its caller. Object members are merged only
/// when the current resource is available, including inside a conditional write lock.
/// </summary>
public sealed class MergePatch<T> where T : class
{
    private readonly JsonSerializerOptions _options;
    private readonly Dictionary<string, JsonElement> _fields;
    private readonly bool _mergeObjects;

    private MergePatch(T value, JsonElement document, JsonSerializerOptions options, bool mergeObjects)
    {
        Value = value;
        _options = options;
        _mergeObjects = mergeObjects;
        _fields = new(options.PropertyNameCaseInsensitive ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var fields = document.EnumerateObject()
            .Where(property => mergeObjects || property.Value.ValueKind != JsonValueKind.Null);
        foreach (var property in fields)
        {
            _fields[property.Name] = property.Value;
        }
    }

    public T Value { get; }

    public static MergePatch<T> Parse(JsonElement document, JsonSerializerOptions options)
    {
        if (document.ValueKind != JsonValueKind.Object)
            throw new JsonException("A JSON Merge Patch request body must be a JSON object.");

        var typeInfo = (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
        var writable = typeInfo.Properties.Where(property => property.Set is not null)
            .Select(property => property.Name)
            .ToHashSet(options.PropertyNameCaseInsensitive ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var property in document.EnumerateObject())
        {
            if (!writable.Contains(property.Name))
                throw new JsonException($"The merge-patch property '{property.Name}' is not writable.");
        }

        var value = document.Deserialize(typeInfo)
            ?? throw new JsonException("The JSON Merge Patch request body cannot be null.");
        return new MergePatch<T>(value, document.Clone(), options, mergeObjects: true);
    }

    /// <summary>Direct DTO callers supply replacement values. Null properties are omitted.</summary>
    public static MergePatch<T> FromValue(T value)
    {
        var options = AdminJsonOptions.Create();
        var document = JsonSerializer.SerializeToElement(value, options.GetTypeInfo(typeof(T)));
        return new MergePatch<T>(value, document, options, mergeObjects: false);
    }

    private string JsonName(string name) => _options.PropertyNamingPolicy?.ConvertName(name) ?? name;

    public bool IsDefined(string clrPropertyName) => _fields.ContainsKey(JsonName(clrPropertyName));

    // Some dictionary keys have domain-specific identities. Their merge needs the original
    // member names and the distinction between an omitted member and an explicit null.
    internal JsonElement? GetObjectPatch(string clrPropertyName) =>
        _mergeObjects && _fields.TryGetValue(JsonName(clrPropertyName), out var field) &&
        field.ValueKind == JsonValueKind.Object ? field : null;

    public bool TryGetPatchedProperty<TValue>(string clrPropertyName, TValue currentValue, out TValue patchedValue)
    {
        var name = JsonName(clrPropertyName);
        if (!_fields.TryGetValue(name, out var patch))
        {
            patchedValue = currentValue;
            return false;
        }

        if (patch.ValueKind == JsonValueKind.Null)
        {
            if (default(TValue) is not null)
                throw new BadHttpRequestException($"Property '{name}' cannot be null.");
            patchedValue = default!;
            return true;
        }

        var typeInfo = (JsonTypeInfo<TValue>)_options.GetTypeInfo(typeof(TValue));
        if (_mergeObjects && patch.ValueKind == JsonValueKind.Object)
        {
            // The HTTP dictionary naming policy is for rendering responses. Applying it
            // to a stored object here would rename model aliases or metadata keys.
            var currentType = typeInfo.Kind == JsonTypeInfoKind.Dictionary && _options.DictionaryKeyPolicy is not null
                ? new JsonSerializerOptions(_options) { DictionaryKeyPolicy = null }.GetTypeInfo(typeof(TValue))
                : typeInfo;
            var current = JsonSerializer.SerializeToNode(currentValue, currentType) as JsonObject ?? [];
            MergeMembers(current, patch);
            patchedValue = current.Deserialize(typeInfo)!;
        }
        else
        {
            patchedValue = patch.Deserialize(typeInfo)!;
        }
        return true;
    }

    private static void MergeMembers(JsonObject target, JsonElement patch)
    {
        foreach (var member in patch.EnumerateObject())
        {
            if (member.Value.ValueKind == JsonValueKind.Null)
                target.Remove(member.Name);
            else if (member.Value.ValueKind == JsonValueKind.Object)
            {
                if (target[member.Name] is not JsonObject nested)
                    target[member.Name] = nested = new JsonObject();
                MergeMembers(nested, member.Value);
            }
            else
                target[member.Name] = JsonNode.Parse(member.Value.GetRawText());
        }
    }
}
