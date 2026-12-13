using ConduitLLM.Configuration;
using ConduitLLM.Configuration.DTOs;

namespace ConduitLLM.Core.Services;

/// <summary>Shared by the Gateway catalog, model metadata and Admin discovery preview.</summary>
public static class DiscoveryCapabilities
{
    private sealed record Filter(
        string Name,
        Func<DiscoveryModelCapabilitiesDto, bool> Matches,
        bool Advertise = true,
        string? Alias = null,
        bool AdvertiseAlias = false);

    // Keep the published list stable. Additional query spellings remain accepted.
    private static readonly Filter[] Filters =
    [
        new("chat", c => c.Chat),
        new("chat_stream", c => c.ChatStream, Alias: "streaming"),
        new("vision", c => c.Vision),
        new("video_generation", c => c.VideoGeneration),
        new("image_generation", c => c.ImageGeneration),
        new("embeddings", c => c.Embeddings),
        new("speech_to_text", c => c.SpeechToText, Alias: "audio_transcription"),
        new("text_to_speech", c => c.TextToSpeech),
        new("rerank", c => c.Rerank),
        new("function_calling", c => c.FunctionCalling, Alias: "tool_use", AdvertiseAlias: true),
        new("image_input", c => c.ImageInput, Advertise: false),
        new("video_input", c => c.VideoInput, Advertise: false),
        new("audio_input", c => c.AudioInput, Advertise: false),
        new("file_input", c => c.FileInput, Advertise: false),
        new("pdf_input", c => c.PdfInput, Advertise: false),
        new("video_understanding", c => c.VideoUnderstanding, Advertise: false)
    ];

    public static IReadOnlyList<string> Advertised { get; } = Filters
        .Where(filter => filter.Advertise)
        .SelectMany(filter => filter.AdvertiseAlias && filter.Alias is { } alias
            ? new[] { filter.Name, alias } : new[] { filter.Name })
        .ToList().AsReadOnly();

    private static Filter? Find(string value)
    {
        var name = value.Replace('-', '_').ToLowerInvariant();
        return Array.Find(Filters, filter => filter.Name == name || filter.Alias == name);
    }

    /// <summary>
    /// Returns a catalog name for logs and cache keys. Unknown filters match the empty set
    /// and cannot supply arbitrary log text or a cache key's pricing suffix.
    /// </summary>
    public static string? CanonicalName(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : Find(value)?.Name ?? "unsupported";

    public static Func<DiscoveryModelCapabilitiesDto, bool> Predicate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return static _ => true;
        return Find(value)?.Matches ?? (static _ => false);
    }

    public static DiscoveryModelCapabilitiesDto Project(
        ModelCapabilitiesDto capabilities, ProviderType? provider,
        bool? toolUse = null, int? maxTokens = null, int? maxOutputTokens = null) =>
        new(
            Chat: capabilities.SupportsChat,
            ChatStream: capabilities.SupportsStreaming,
            ImageInput: capabilities.SupportsImageInput,
            VideoInput: capabilities.SupportsVideoInput,
            AudioInput: capabilities.SupportsAudioInput,
            FileInput: capabilities.SupportsFileInput,
            Vision: capabilities.SupportsVision,
            VideoUnderstanding: capabilities.SupportsVideoUnderstanding,
            ImageGeneration: capabilities.SupportsImageGeneration,
            VideoGeneration: capabilities.SupportsVideoGeneration,
            Embeddings: capabilities.SupportsEmbeddings,
            FunctionCalling: capabilities.SupportsFunctionCalling,
            SpeechToText: capabilities.SupportsSpeechToText,
            TextToSpeech: capabilities.SupportsTextToSpeech,
            Rerank: capabilities.SupportsRerank,
            ToolUse: toolUse,
            MaxTokens: maxTokens,
            MaxOutputTokens: maxOutputTokens,
            PdfInput: capabilities.SupportsFileInput || provider == ProviderType.OpenRouter);
}
