using System.Text.Json.Serialization;

namespace ConduitLLM.Providers.Batches;

internal sealed record BatchCreateRequest(
    string InputFileId, string Endpoint, string CompletionWindow, IReadOnlyDictionary<string, string>? Metadata);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BatchCreateRequest))]
internal partial class BatchRequestJsonContext : JsonSerializerContext;
