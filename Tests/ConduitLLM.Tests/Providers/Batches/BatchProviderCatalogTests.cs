using ConduitLLM.Configuration;
using ConduitLLM.Core.Models.Batches;
using ConduitLLM.Providers.Batches;

namespace ConduitLLM.Tests.Providers.Batches;

public sealed class BatchProviderCatalogTests
{
    private const string Chat = "/v1/chat/completions";
    private const string GroqModel = "openai/gpt-oss-20b";

    [Fact]
    public void DiscoveryRequiresAnExplicitBatchAdapter()
    {
        foreach (var provider in Enum.GetValues<ProviderType>().Append((ProviderType)999))
        {
            var supported = provider is ProviderType.OpenAI or ProviderType.Groq or ProviderType.DeepInfra;
            Assert.Equal(supported, BatchProviderCatalog.TryGet(provider, out var capabilities));
            if (supported)
            {
                Assert.Same(capabilities, BatchProviderCatalog.Get(provider));
                Assert.Equal(provider, capabilities.ProviderType);
                Assert.True(capabilities.SupportsFileDeletion);
            }
            else
            {
                Assert.Null(capabilities);
                Assert.Throws<NotSupportedException>(() => BatchProviderCatalog.Get(provider));
            }
        }
    }

    [Theory]
    [InlineData(ProviderType.OpenAI, "gpt-4o-mini", 2000, null)]
    [InlineData(ProviderType.Groq, GroqModel, null, null)]
    [InlineData(ProviderType.DeepInfra, "meta-llama/Meta-Llama-3.1-8B-Instruct", null, 100)]
    public void ValidatesRewrittenFileBoundsAndModelOptIn(ProviderType provider, string model,
        int? hourlyLimit, int? concurrentLimit)
    {
        var caps = BatchProviderCatalog.Get(provider);
        Assert.Equal(provider == ProviderType.Groq ? 100_000_000L : 200_000_000L, caps.MaxFileBytes);
        Assert.Equal(50_000, caps.MaxRequests);
        Assert.Equal(hourlyLimit, caps.MaxBatchesPerHour);
        Assert.Equal(concurrentLimit, caps.MaxConcurrentBatches);
        Assert.Equal("24h", BatchProviderCapabilities.DefaultCompletionWindow);
        caps.Validate(model, true, Chat, BatchProviderCapabilities.DefaultCompletionWindow, 1, 1);
        caps.Validate(model, true, Chat, "24h", caps.MaxFileBytes, caps.MaxRequests);

        Assert.Throws<ArgumentException>("model", () => caps.Validate(model, false, Chat, "24h", 1, 1));
        Assert.Throws<ArgumentException>("model", () => caps.Validate(" ", true, Chat, "24h", 1, 1));
        foreach (var endpoint in new[] { "/v1/embeddings", "/v1/responses", "/openai/v1/chat/completions", Chat + "/" })
            Assert.Throws<ArgumentException>("endpoint", () => caps.Validate(model, true, endpoint, "24h", 1, 1));
        foreach (var size in new[] { -1L, 0, caps.MaxFileBytes + 1, long.MaxValue })
            Assert.Throws<ArgumentOutOfRangeException>("bytes", () => caps.Validate(model, true, Chat, "24h", size, 1));
        foreach (var count in new[] { -1, 0, caps.MaxRequests + 1, int.MaxValue })
            Assert.Throws<ArgumentOutOfRangeException>("requestCount", () => caps.Validate(model, true, Chat, "24h", 1, count));
    }

    [Theory]
    [InlineData(ProviderType.OpenAI)]
    [InlineData(ProviderType.DeepInfra)]
    public void FixedWindowProvidersRequireTheLiteral24h(ProviderType provider)
    {
        var caps = BatchProviderCatalog.Get(provider);
        foreach (var window in new[] { "1d", "25h", "7d", "24H", "" })
            Assert.Throws<ArgumentException>("completionWindow", () => caps.Validate("chat-model", true, Chat, window, 1, 1));
    }

    [Fact]
    public void GroqChecksTheExactUpstreamChatModelAndWindowRange()
    {
        var caps = BatchProviderCatalog.Get(ProviderType.Groq);
        foreach (var model in new[] { GroqModel, "openai/gpt-oss-120b", "llama-3.3-70b-versatile", "llama-3.1-8b-instant" })
            Assert.True(caps.SupportsModel(model, true));
        foreach (var model in new[] { "whisper-large-v3", "meta-llama/llama-guard-4-12b", "gpt-oss-20b", "OPENAI/GPT-OSS-20B", "unknown" })
            Assert.Throws<ArgumentException>("model", () => caps.Validate(model, true, Chat, "24h", 1, 1));

        foreach (var window in new[] { "24h", "25h", "48h", "167h", "168h", "1d", "3d", "7d" })
            caps.Validate(GroqModel, true, Chat, window, 1, 1);
        foreach (var window in new[] { "23h", "169h", "0d", "8d", "24H", " 24h", "7d ", "1.5d", "+24h", "24", "" })
            Assert.Throws<ArgumentException>("completionWindow", () => caps.Validate(GroqModel, true, Chat, window, 1, 1));
    }
}
