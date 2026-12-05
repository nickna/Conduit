using System.Buffers;
using System.Text.Json;

namespace ConduitLLM.Providers.Batches;

/// <summary>Change only model metadata. Preserve provider fields, errors, usage and generated content.</summary>
internal static class BatchResultAlias
{
    internal static JsonElement RestoreBody(JsonElement body, string alias, bool success)
    {
        var output = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(output))
            WriteObject(writer, body, alias, Level.Body, success);
        return JsonElement.Parse(output.WrittenSpan);
    }

    internal static void WriteRow(Utf8JsonWriter writer, JsonElement row, string alias)
    {
        if (row.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Expected a batch result object.");
        WriteObject(writer, row, alias, Level.Row, true);
    }

    private enum Level { Row, Response, Body }

    private static void WriteObject(Utf8JsonWriter writer, JsonElement value, string alias, Level level, bool success)
    {
        if (value.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null)
            success = false;
        if (level == Level.Response && value.TryGetProperty("status_code", out var status) &&
            status.ValueKind == JsonValueKind.Number && status.TryGetInt32(out int code) && code is < 200 or >= 300)
            success = false;

        writer.WriteStartObject();
        bool hasModel = false;
        foreach (var field in value.EnumerateObject())
        {
            if (field.NameEquals("model"))
            {
                writer.WriteString("model", alias);
                hasModel = true;
            }
            else if (field.Value.ValueKind == JsonValueKind.Object &&
                ((level == Level.Row && field.NameEquals("response")) ||
                 (level == Level.Response && field.NameEquals("body"))))
            {
                writer.WritePropertyName(field.Name);
                WriteObject(writer, field.Value, alias, level == Level.Row ? Level.Response : Level.Body, success);
            }
            else
            {
                field.WriteTo(writer);
            }
        }
        if (level == Level.Body && success && !hasModel)
            writer.WriteString("model", alias);
        writer.WriteEndObject();
    }
}
