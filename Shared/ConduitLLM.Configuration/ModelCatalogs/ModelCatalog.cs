using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using ConduitLLM.Configuration.Models;

namespace ConduitLLM.Configuration.ModelCatalogs;

public interface IModelCatalogClient
{
    Task<CatalogManifest> GetManifestAsync(CancellationToken cancellationToken);
    Task<CatalogSnapshot> LoadAsync(string[] providers, string mode, CancellationToken cancellationToken);
}

public sealed record CatalogManifest(
    int SchemaVersion, string CatalogVersion, DateTimeOffset PublishedAt, CatalogManifestProvider[] Providers);

public sealed record CatalogManifestProvider(
    string Id, string Name, int ProviderType, int ModelCount, CatalogFile Models, CatalogFile Pricing);

public sealed record CatalogFile(string Path, string Sha256);

public sealed record CatalogSnapshot(CatalogManifest Manifest, IReadOnlyList<ProviderCatalog> Providers);

public sealed record ProviderCatalog(
    string Name,
    ProviderCatalogConfiguration Configuration,
    IReadOnlyDictionary<string, ProviderCatalogModel> Models,
    IReadOnlyDictionary<string, CatalogPrice> Prices);

public sealed record CatalogPrice
{
    public string Status { get; init; } = string.Empty;
    [DisallowNull] public string? PricingModel { get; init; }
    [DisallowNull] public CatalogRates? Rates { get; init; }
}

public sealed record CatalogRates
{
    public decimal? InputPerMillionTokens { get; init; }
    public decimal? OutputPerMillionTokens { get; init; }
    public decimal? CachedInputPerMillionTokens { get; init; }
    public decimal? EmbeddingPerMillionTokens { get; init; }
    public decimal? AudioPerMinute { get; init; }
    public decimal? AudioPerThousandCharacters { get; init; }
}

public sealed class ProviderCatalogConfiguration
{
    public int ProviderType { get; set; }
    public string WebsiteUrl { get; set; } = string.Empty;
    public string ModelCardUrl { get; set; } = string.Empty;
    public bool SupportsAudio { get; set; }
}

public sealed class ProviderCatalogModel
{
    public string Name { get; set; } = string.Empty;
    public string Family { get; set; } = string.Empty;
    public string Series { get; set; } = string.Empty;
    public string Owner { get; set; } = string.Empty;
    [JsonRequired] public int MaxInputTokens { get; set; }
    [JsonRequired] public int MaxOutputTokens { get; set; }
    [JsonRequired] public string TokenizerType { get; set; } = "None";
    [JsonRequired] public bool SupportsChat { get; set; }
    [JsonRequired] public bool SupportsStreaming { get; set; }
    [JsonRequired] public bool SupportsVision { get; set; }
    [JsonRequired] public bool SupportsFunctionCalling { get; set; }
    [JsonRequired] public bool SupportsEmbeddings { get; set; }
    public bool SupportsAudio { get; set; }
    public bool SupportsImageGeneration { get; set; }
    public bool SupportsVideoGeneration { get; set; }
    public bool SupportsSpeechToText { get; set; }
    public bool SupportsTextToSpeech { get; set; }
    public bool SupportsRerank { get; set; }
    public IReadOnlyList<string>? InputModalities { get; set; }
    public IReadOnlyList<string>? OutputModalities { get; set; }
    [JsonRequired] public ModelCapabilitySource CapabilitySource { get; set; } = ModelCapabilitySource.Curated;
    public DateTime? CapabilitiesLastVerifiedAt { get; set; }
    public int? SpeedTokensPerSec { get; set; }
    public string? Notes { get; set; }
}

internal sealed record ProviderModelsDocument(
    int SchemaVersion, string Provider, string WebsiteUrl, string ModelCardUrl, bool SupportsAudio,
    Dictionary<string, ProviderCatalogModel> Models);

internal sealed record ProviderPricingDocument(
    int SchemaVersion, string Provider, string Currency, Dictionary<string, CatalogPrice> Models);

[JsonSourceGenerationOptions(
    GenerationMode = JsonSourceGenerationMode.Metadata,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    AllowDuplicateProperties = false,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    MaxDepth = 16,
    Converters = new[] { typeof(CatalogCapabilitySourceConverter), typeof(CatalogRateConverter), typeof(CatalogTimestampConverter) })]
[JsonSerializable(typeof(CatalogManifest))]
[JsonSerializable(typeof(ProviderModelsDocument))]
[JsonSerializable(typeof(ProviderPricingDocument))]
internal partial class ModelCatalogJsonContext : JsonSerializerContext;

internal sealed class CatalogTimestampConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String || !reader.TryGetDateTimeOffset(out var result))
            throw new JsonException("Invalid catalog timestamp.");
        var text = reader.GetString()!;
        if (text.Length < 20 || text[10] != 'T' || text[16] != ':' ||
            (text[^1] != 'Z' && (text[^6] is not ('+' or '-') || text[^3] != ':')))
            throw new JsonException("Catalog timestamps must include a time and offset.");
        return result;
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}

internal sealed class CatalogCapabilitySourceConverter : JsonConverter<ModelCapabilitySource>
{
    public override ModelCapabilitySource Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String ? reader.GetString() switch
        {
            "ProviderApi" => ModelCapabilitySource.ProviderApi,
            "Curated" => ModelCapabilitySource.Curated,
            _ => throw new JsonException("Unknown capability source.")
        } : throw new JsonException("Expected a capability source name.");

    public override void Write(Utf8JsonWriter writer, ModelCapabilitySource value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}

// Omitted rates are distinct from explicit null. Reject numbers that would be rounded
// or underflow to zero by GetDecimal before the database scale checks run.
internal sealed class CatalogRateConverter : JsonConverter<decimal?>
{
    public override bool HandleNull => true;

    public override decimal? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.Number || !reader.TryGetDecimal(out var amount))
            throw new JsonException("Expected a decimal rate.");

        var mantissa = reader.ValueSpan;
        var exponent = mantissa.IndexOfAny((byte)'e', (byte)'E');
        if (exponent >= 0) mantissa = mantissa[..exponent];
        var digits = mantissa.Trim((byte)'0').TrimStart((byte)'.').TrimStart((byte)'0');
        if (digits.Length - (digits.Contains((byte)'.') ? 1 : 0) > 18 || (amount == 0 && !digits.IsEmpty))
            throw new JsonException("Rate exceeds the supported precision.");
        return amount;
    }

    public override void Write(Utf8JsonWriter writer, decimal? value, JsonSerializerOptions options)
    {
        if (value is decimal amount) writer.WriteNumberValue(amount);
        else writer.WriteNullValue();
    }
}
