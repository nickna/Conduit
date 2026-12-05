using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Models.Batches;

namespace ConduitLLM.Gateway.Services.Batches;

/// <summary>Write only the public batch envelope. Never copy a provider's error body or diagnostic text.</summary>
internal static class BatchResultJson
{
    internal static ReadOnlyMemory<byte> Write(BatchJob job, int line, BatchProviderRow row)
    {
        var identity = Convert.ToHexStringLower(SHA256.HashData(
            Encoding.UTF8.GetBytes(FormattableString.Invariant($"{job.Id}/{line}"))));
        var output = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            writer.WriteString("id", $"batch_req_{identity}");
            writer.WriteString("custom_id", row.CustomId);
            if (row.Outcome == BatchItemOutcome.Succeeded)
            {
                writer.WriteStartObject("response");
                writer.WriteNumber("status_code", row.StatusCode ?? 200);
                writer.WriteString("request_id", $"req_{identity}");
                WriteBody(writer, row.Body!.Value, job.ModelAlias);
                writer.WriteEndObject();
                writer.WriteNull("error");
            }
            else
            {
                var error = BatchResultIngestor.SafeError(row.Error ?? new("Unavailable"));
                writer.WriteNull("response");
                writer.WriteStartObject("error");
                writer.WriteString("code", error.Code);
                writer.WriteString("message", error.Message);
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        output.Write("\n"u8);
        return output.WrittenMemory;
    }

    private static void WriteBody(Utf8JsonWriter writer, JsonElement body, string alias)
    {
        writer.WriteStartObject("body");
        writer.WriteString("model", alias);
        WritePublicFields(writer, body, skipModel: true);
        if (!body.TryGetProperty("usage", out _) && body.TryGetProperty("x_groq", out var groq) &&
            groq.ValueKind == JsonValueKind.Object && groq.TryGetProperty("usage", out var usage))
        {
            writer.WritePropertyName("usage");
            WriteUsage(writer, usage);
        }
        writer.WriteEndObject();
    }

    // Match synchronous chat's server-only treatment of upstream cost. Preserve generated
    // content verbatim, even when a tool or caller schema contains a field named cost.
    private static void WritePublicFields(Utf8JsonWriter writer, JsonElement value, bool skipModel = false)
    {
        foreach (var field in value.EnumerateObject())
        {
            if ((skipModel && field.NameEquals("model")) || field.NameEquals("cost") ||
                field.NameEquals("estimated_cost") || field.NameEquals("cost_details") || field.NameEquals("is_batch")) continue;
            if (field.NameEquals("usage") || field.NameEquals("x_groq"))
            {
                writer.WritePropertyName(field.Name);
                WriteUsage(writer, field.Value);
            }
            else field.WriteTo(writer);
        }
    }

    private static void WriteUsage(Utf8JsonWriter writer, JsonElement usage)
    {
        if (usage.ValueKind != JsonValueKind.Object)
        {
            usage.WriteTo(writer);
            return;
        }
        writer.WriteStartObject();
        WritePublicFields(writer, usage);
        writer.WriteEndObject();
    }

    // Include private identity and diagnostics in the digest only. Two upstream invocations
    // can have identical public bodies and token counts but still need reconciliation.
    internal static string Digest(BatchProviderRow row, ReadOnlySpan<byte> output)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(output);
        using var metadata = new MemoryStream();
        using (var writer = new BinaryWriter(metadata, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(row.Id ?? "");
            writer.Write(row.RequestId ?? "");
            writer.Write(row.StatusCode ?? -1);
            writer.Write(row.Error?.Code ?? "");
            writer.Write(row.Error?.Message ?? "");
            writer.Write(row.Error?.Type ?? "");
            writer.Write(row.Error?.Param ?? "");
            writer.Write(row.Error?.Line ?? -1);
        }
        hash.AppendData(metadata.GetBuffer().AsSpan(0, (int)metadata.Length));
        if (row.Outcome != BatchItemOutcome.Succeeded && row.Body is { } body)
            hash.AppendData(Encoding.UTF8.GetBytes(body.GetRawText()));
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
