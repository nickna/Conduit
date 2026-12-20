using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Serialization;

namespace ConduitLLM.Providers.OpenAICompatible;

public abstract partial class OpenAICompatibleClient
{
    // Bound individual media events, including a single unterminated line.
    private const int MaxMediaFrameChars = 16 * 1024 * 1024;

    private static async IAsyncEnumerable<List<string>> ReadMediaFramesAsync(
        StreamReader reader, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var buffer = new char[4096];
        var line = new StringBuilder();
        var lines = new List<string>();
        var frameSize = 0;
        var previousWasCr = false;
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
        {
            for (var i = 0; i < read; i++)
            {
                char ch = buffer[i];
                var isCrLf = previousWasCr && ch == '\n';
                previousWasCr = ch == '\r';
                if (isCrLf) continue;
                if (++frameSize > MaxMediaFrameChars)
                    throw new LLMCommunicationException("The provider exceeded the SSE frame size limit.");
                if (ch != '\n' && ch != '\r')
                {
                    line.Append(ch);
                    continue;
                }
                if (line.Length != 0)
                {
                    lines.Add(line.ToString());
                    line.Clear();
                    continue;
                }
                frameSize = 0;
                if (lines.Count > 0)
                {
                    yield return lines;
                    lines.Clear();
                }
            }
        }
    }

    private static (string? EventName, string Data) ReadMediaFields(List<string> lines)
    {
        string? eventName = null;
        var dataLines = new List<string>();
        foreach (var line in lines)
        {
            // SSE removes at most one space after the field separator.
            var colon = line.IndexOf(':');
            var field = colon < 0 ? line : line[..colon];
            if (field is not ("data" or "event")) continue;
            var value = colon < 0 ? string.Empty : line[(colon + 1)..];
            if (value.StartsWith(' ')) value = value[1..];
            if (field == "data") dataLines.Add(value);
            else eventName = value;
        }
        return (eventName, string.Join('\n', dataLines));
    }

    private static Usage? ReadMediaUsage(JsonElement root, HttpResponseMessage response, bool isDone, out bool hasPrivateCost)
    {
        hasPrivateCost = false;
        Usage? usage = null;
        if (root.TryGetProperty("usage", out var details) && details.ValueKind == JsonValueKind.Object)
        {
            usage = details.Deserialize(CoreHttpJsonContext.Default.Usage)!;
            hasPrivateCost = details.TryGetProperty("cost", out _);
            ExtractProviderUsageFromExtensionData(usage);
            if (details.TryGetProperty("input_tokens", out var input) && input.ValueKind == JsonValueKind.Number && input.TryGetInt32(out var inputTokens))
                usage.PromptTokens ??= inputTokens;
            if (details.TryGetProperty("output_tokens", out var output) && output.ValueKind == JsonValueKind.Number && output.TryGetInt32(out var outputTokens))
                usage.CompletionTokens ??= outputTokens;
        }
        if (!isDone) return usage;
        if (response.Headers.TryGetValues("X-Generation-Id", out var ids))
        {
            usage ??= new Usage();
            (usage.Metadata ??= new Dictionary<string, object>())["generation_id"] = ids.First();
        }
        return usage;
    }

    private static void RemoveMediaCost(List<string> lines, string data)
    {
        // Preserve the event metadata and every provider field except upstream cost.
        var payload = JsonNode.Parse(data)!.AsObject();
        payload["usage"]!.AsObject().Remove("cost");
        static bool IsData(string line) => line == "data" || line.StartsWith("data:", StringComparison.Ordinal);
        var firstData = lines.FindIndex(IsData);
        lines.RemoveAll(IsData);
        lines.Insert(firstData, $"data: {payload.ToJsonString()}");
    }
}
