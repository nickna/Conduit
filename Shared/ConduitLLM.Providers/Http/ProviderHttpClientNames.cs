using ConduitLLM.Configuration;

namespace ConduitLLM.Providers.Http;

/// <summary>
/// Single source of truth for the named-HttpClient strings used for LLM provider traffic.
/// </summary>
/// <remarks>
/// <para>
/// Both registration and <c>BaseLLMClient.CreateHttpClient</c> use <see cref="Chat"/>
/// with the provider type. Names are case-sensitive and independent of adapter labels
/// and user-configured display names. An unknown name silently bypasses the retry policy.
/// </para>
/// <para>
/// <see cref="ProviderType.Ultravox"/> and <see cref="ProviderType.ElevenLabs"/> are excluded:
/// no client implementations exist for them.
/// </para>
/// </remarks>
public static class ProviderHttpClientNames
{
    /// <summary>Single-attempt batch transport. Account headers are attached per request.</summary>
    public const string Batch = "ConduitBatchProvider";

    private static readonly IReadOnlyDictionary<ProviderType, string> Prefixes =
        new Dictionary<ProviderType, string>
        {
            [ProviderType.OpenAI] = "OpenAI",
            [ProviderType.Groq] = "groq",
            [ProviderType.Replicate] = "Replicate",
            [ProviderType.Fireworks] = "Fireworks",
            [ProviderType.OpenAICompatible] = "OpenAICompatible",
            [ProviderType.MiniMax] = "minimax",
            [ProviderType.Cerebras] = "cerebras",
            [ProviderType.SambaNova] = "sambanova",
            [ProviderType.DeepInfra] = "DeepInfra",
            [ProviderType.Cloudflare] = "Cloudflare",
            [ProviderType.OpenRouter] = "OpenRouter",
            [ProviderType.Meta] = "meta",
            [ProviderType.Azure] = "Azure",
            [ProviderType.Bedrock] = "bedrock",
            [ProviderType.Vertex] = "Vertex",
        };

    /// <summary>
    /// Named client used for a provider's primary LLM traffic (chat, embeddings, images).
    /// </summary>
    public static string Chat(ProviderType providerType) => Prefixes[providerType] + "LLMClient";

    /// <summary>
    /// Named client used for authentication/key verification calls.
    /// </summary>
    public static string Auth(ProviderType providerType) => Prefixes[providerType] + "AuthVerification";

    /// <summary>
    /// Named client used for long-running video generation calls.
    /// </summary>
    public static string Video(ProviderType providerType) => Prefixes[providerType] + "VideoClient";

    /// <summary>
    /// Provider types that have a client implementation and therefore a registered named client.
    /// </summary>
    public static IEnumerable<ProviderType> RegisteredTypes => Prefixes.Keys;
}
