using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Models;

namespace ConduitLLM.Configuration.ModelCatalogs;

/// <summary>Maps provider metadata without changing routing, identity, or price associations.</summary>
public static class CatalogModelMapper
{
    // PostgreSQL timestamps are stored at microsecond precision. JSONB also reorders
    // properties, so compare normalized values to avoid updates on every import.
    private static DateTime? VerifiedAt(ProviderCatalogModel model) =>
        model.CapabilitiesLastVerifiedAt is { } t ? t.AddTicks(-(t.Ticks % 10)) : null;

    public static bool NeedsRefresh(ModelProviderTypeAssociation link, ProviderCatalogModel source) =>
        link.CapabilitySource != ModelCapabilitySource.Manual &&
        ((CanRefreshCanonical(link.Model) && link.Model.TokenizerType != MapTokenizer(source.TokenizerType)) ||
         link.CapabilitySource != source.CapabilitySource ||
         link.CapabilitiesLastVerifiedAt != VerifiedAt(source) ||
         link.MaxInputTokens != source.MaxInputTokens || link.MaxOutputTokens != source.MaxOutputTokens ||
         ModelModalities.Serialize(ModelModalities.Parse(link.InputModalitiesJson)) != ModelModalities.Serialize(source.InputModalities) ||
         ModelModalities.Serialize(ModelModalities.Parse(link.OutputModalitiesJson)) != ModelModalities.Serialize(source.OutputModalities) ||
         ModelCapabilityResolver.SerializeOverrides(ModelCapabilityResolver.DeserializeOverrides(link.OperationalCapabilitiesJson)) !=
            ModelCapabilityResolver.SerializeOverrides(ToProviderOverrides(source)));

    public static bool CanRefreshCanonical(Model model) =>
        model.Identifiers.Count == 1 &&
        model.CapabilitySource is ModelCapabilitySource.Unknown or ModelCapabilitySource.LegacyInferred or ModelCapabilitySource.ProviderApi;

    public static void Apply(
        Model model,
        ProviderCatalogModel catalog,
        TokenizerType tokenizerType)
    {
        model.TokenizerType = tokenizerType;
        model.SupportsChat = catalog.SupportsChat;
        model.SupportsStreaming = catalog.SupportsStreaming;
        model.SupportsVision = catalog.SupportsVision;
        model.SupportsImageGeneration = catalog.SupportsImageGeneration;
        model.SupportsVideoGeneration = catalog.SupportsVideoGeneration;
        model.SupportsEmbeddings = catalog.SupportsEmbeddings;
        model.SupportsFunctionCalling = catalog.SupportsFunctionCalling;
        model.SupportsSpeechToText = catalog.SupportsSpeechToText;
        model.SupportsTextToSpeech = catalog.SupportsTextToSpeech;
        model.SupportsRerank = catalog.SupportsRerank;
        model.InputModalitiesJson = ModelModalities.Serialize(catalog.InputModalities);
        model.OutputModalitiesJson = ModelModalities.Serialize(catalog.OutputModalities);
        model.CapabilitySource = catalog.CapabilitySource;
        model.CapabilitiesLastVerifiedAt = VerifiedAt(catalog);
        model.MaxInputTokens = catalog.MaxInputTokens;
        model.MaxOutputTokens = catalog.MaxOutputTokens;
        model.UpdatedAt = DateTime.UtcNow;
    }

    public static void Apply(
        ModelProviderTypeAssociation association,
        ProviderCatalogModel catalog)
    {
        association.InputModalitiesJson = ModelModalities.Serialize(catalog.InputModalities);
        association.OutputModalitiesJson = ModelModalities.Serialize(catalog.OutputModalities);
        association.OperationalCapabilitiesJson =
            ModelCapabilityResolver.SerializeOverrides(ToProviderOverrides(catalog));
        association.CapabilitySource = catalog.CapabilitySource;
        association.CapabilitiesLastVerifiedAt = VerifiedAt(catalog);
        association.MaxInputTokens = catalog.MaxInputTokens;
        association.MaxOutputTokens = catalog.MaxOutputTokens;
    }

    private static ProviderOperationalCapabilities ToProviderOverrides(ProviderCatalogModel model) => new()
    {
        SupportsChat = model.SupportsChat,
        SupportsStreaming = model.SupportsStreaming,
        SupportsVision = model.SupportsVision,
        SupportsImageGeneration = model.SupportsImageGeneration,
        SupportsVideoGeneration = model.SupportsVideoGeneration,
        SupportsEmbeddings = model.SupportsEmbeddings,
        SupportsFunctionCalling = model.SupportsFunctionCalling,
        SupportsSpeechToText = model.SupportsSpeechToText,
        SupportsTextToSpeech = model.SupportsTextToSpeech,
        SupportsRerank = model.SupportsRerank
    };

    public static TokenizerType? MapTokenizer(string? value) => value switch
    {
        null or "" or "None" => TokenizerType.None,
        "Cl100KBase" or "cl100k_base" => TokenizerType.Cl100KBase,
        "P50KBase" or "p50k_base" => TokenizerType.P50KBase,
        "P50KEdit" => TokenizerType.P50KEdit,
        "R50KBase" => TokenizerType.R50KBase,
        "O200KBase" or "o200k_base" => TokenizerType.O200KBase,
        "O200KHarmony" => TokenizerType.O200KHarmony,
        "Claude" => TokenizerType.Claude,
        "Claude3" => TokenizerType.Claude3,
        "Gemini" => TokenizerType.Gemini,
        "PaLM" => TokenizerType.PaLM,
        "LLaMA" or "Llama" => TokenizerType.LLaMA,
        "LLaMA2" => TokenizerType.LLaMA2,
        "LLaMA3" => TokenizerType.LLaMA3,
        "Mistral" => TokenizerType.Mistral,
        "Cohere" => TokenizerType.Cohere,
        "Kimi" => TokenizerType.Kimi,
        "Groq" => TokenizerType.Groq,
        "Cerebras" => TokenizerType.Cerebras,
        "MiniMax" => TokenizerType.MiniMax,
        "SentencePiece" or "T5" => TokenizerType.SentencePiece,
        "BPE" or "ByteLevelBPE" or "GPTNeoX" => TokenizerType.BPE,
        "WordPiece" => TokenizerType.WordPiece,
        "Tiktoken" or "tiktoken" => TokenizerType.Tiktoken,
        _ => null
    };
}
