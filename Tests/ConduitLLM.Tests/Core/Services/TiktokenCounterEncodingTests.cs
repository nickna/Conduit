using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;

using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Serialization;
using ConduitLLM.Core.Services;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Moq;

using Xunit;

namespace ConduitLLM.Tests.Core.Services
{
    /// <summary>
    /// Verifies that <see cref="TiktokenCounter"/> resolves tokenizers without exception-driven
    /// control flow, and that a resolution is attempted at most once per tokenizer (#1051).
    /// </summary>
    public class TiktokenCounterEncodingTests
    {
        private static readonly List<Message> Messages = new()
        {
            new Message { Role = MessageRole.User, Content = "The quick brown fox jumps over the lazy dog." }
        };

        private static (TiktokenCounter Counter, Mock<ILogger<TiktokenCounter>> Logger) CreateCounter(string? tokenizerType)
        {
            var logger = new Mock<ILogger<TiktokenCounter>>();
            var capabilities = new Mock<IModelCapabilityService>();
            capabilities
                .Setup(c => c.GetTokenizerTypeAsync(It.IsAny<string>()))
                .ReturnsAsync(tokenizerType);

            return (new TiktokenCounter(logger.Object, capabilities.Object), logger);
        }

        private static int CountLogs(Mock<ILogger<TiktokenCounter>> logger, LogLevel level) =>
            logger.Invocations.Count(i =>
                i.Method.Name == nameof(ILogger.Log) && (LogLevel)i.Arguments[0] == level);

        [Fact]
        public async Task BoundCounterUsesMappingVocabularyWithoutLookupsAndOrdinaryChatStillRefreshes()
        {
            var capabilities = new Mock<IModelCapabilityService>();
            capabilities.Setup(c => c.GetTokenizerTypeAsync("alias")).ReturnsAsync("LLaMA3");
            ITokenCounter counter = new TiktokenCounter(Mock.Of<ILogger<TiktokenCounter>>(), capabilities.Object);
            var estimate = counter.BindMessages("alias", TokenizerType.Cl100KBase);
            Assert.Equal(0, (await estimate([])).Tokens);
            capabilities.VerifyNoOtherCalls();

            var first = await estimate(Messages);
            Assert.Equal(TokenCountFidelity.Exact, first.Fidelity);
            for (var row = 0; row < 100; row++)
                Assert.Equal(first, await estimate(Messages));

            var nextFile = counter.BindMessages("alias", TokenizerType.LLaMA3);
            Assert.Equal(TokenCountFidelity.ApproximateVocabulary, (await nextFile(Messages)).Fidelity);
            capabilities.VerifyNoOtherCalls();
            Assert.Equal(TokenCountFidelity.ApproximateVocabulary, (await counter.EstimateTokenCountAsync("alias", Messages)).Fidelity);
            capabilities.Verify(c => c.GetTokenizerTypeAsync("alias"), Times.Once);
        }

        [Fact]
        public async Task BindingOtherCountersForwardsModelMessagesAndTools()
        {
            var counter = new Mock<ITokenCounter>(MockBehavior.Strict);
            var tools = new List<Tool>();
            var expected = new TokenCount(17, TokenCountFidelity.ApproximateVocabulary);
            counter.Setup(c => c.EstimateTokenCountAsync("alias", Messages, tools)).ReturnsAsync(expected);
            var estimate = counter.Object.BindMessages("alias", TokenizerType.Cl100KBase);
            Assert.Equal(expected, await estimate(Messages, tools));
        }

        [Theory]
        [InlineData("Cl100KBase")]
        [InlineData("O200KBase")]
        [InlineData("P50KBase")]
        [InlineData("Claude")]
        [InlineData("Gemini")]
        [InlineData("LLaMA3")]
        [InlineData("O200KHarmony")]
        [InlineData("R50KBase")]
        public async Task EstimateTokenCountAsync_KnownTokenizer_CountsWithoutWarningOrError(string tokenizerType)
        {
            var (counter, logger) = CreateCounter(tokenizerType);

            var count = await counter.EstimateTokenCountAsync($"model-{tokenizerType}", Messages);

            Assert.True(count.Tokens > 0, $"{tokenizerType} produced no tokens");
            Assert.NotEqual(TokenCountFidelity.CharacterHeuristic, count.Fidelity);
            Assert.Equal(0, CountLogs(logger, LogLevel.Warning));
            Assert.Equal(0, CountLogs(logger, LogLevel.Error));
        }

        [Fact]
        public async Task EstimateTokenCountAsync_DefaultTokenizer_MatchesExplicitCl100KBase()
        {
            var (defaulted, _) = CreateCounter("Cl100KBase");
            var (approximated, _) = CreateCounter("LLaMA3");

            var exact = await defaulted.EstimateTokenCountAsync("model-exact", Messages);
            var approximate = await approximated.EstimateTokenCountAsync("model-approx", Messages);

            // LLaMA3 has no Tiktoken equivalent and is documented as a cl100k_base approximation,
            // so the two must agree — a divergence would mean the approximation silently changed.
            Assert.Equal(exact.Tokens, approximate.Tokens);

            // Same number, different trust: the stand-in vocabulary must be labeled as such (#1233).
            Assert.Equal(TokenCountFidelity.Exact, exact.Fidelity);
            Assert.Equal(TokenCountFidelity.ApproximateVocabulary, approximate.Fidelity);
        }

        [Theory]
        [InlineData("Cl100KBase", TokenCountFidelity.Exact)]
        [InlineData("P50KBase", TokenCountFidelity.Exact)]
        [InlineData("P50KEdit", TokenCountFidelity.Exact)]
        [InlineData("R50KBase", TokenCountFidelity.Exact)]
        [InlineData("O200KBase", TokenCountFidelity.Exact)]
        [InlineData("Claude3", TokenCountFidelity.ApproximateVocabulary)]
        [InlineData("Gemini", TokenCountFidelity.ApproximateVocabulary)]
        [InlineData("LLaMA3", TokenCountFidelity.ApproximateVocabulary)]
        [InlineData("O200KHarmony", TokenCountFidelity.ApproximateVocabulary)]
        [InlineData("None", TokenCountFidelity.ApproximateVocabulary)]
        public async Task EstimateTokenCountAsync_ReportsFidelityMatchingTheResolutionTier(
            string tokenizerType, TokenCountFidelity expected)
        {
            var (counter, _) = CreateCounter(tokenizerType);

            var count = await counter.EstimateTokenCountAsync($"model-{tokenizerType}", Messages);

            Assert.Equal(expected, count.Fidelity);
        }

        [Fact]
        public async Task EstimateTokenCountAsync_UnknownTokenizer_WarnsOnceAcrossManyCalls()
        {
            // A tokenizer name no TokenizerType parses to, unique to this test so it gets its
            // own slot in TiktokenCounter's process-wide encoding cache.
            const string Unknown = "conduit-test-unknown-tokenizer-1051";
            var (counter, logger) = CreateCounter(Unknown);

            for (var i = 0; i < 25; i++)
            {
                var count = await counter.EstimateTokenCountAsync("model-unknown", Messages);
                Assert.True(count.Tokens > 0);
                Assert.Equal(TokenCountFidelity.ApproximateVocabulary, count.Fidelity);
            }

            // Before #1051 the failed resolution was cached under the *resolved* name while the
            // lookup used the *requested* name, so every call re-threw and re-logged.
            Assert.Equal(1, CountLogs(logger, LogLevel.Warning));
            Assert.Equal(0, CountLogs(logger, LogLevel.Error));
        }

        [Fact]
        public async Task MissingVocabulary_CountsTypedAndWireMediaWithoutCountingEncodedPayload()
        {
            // Simulate a deployment missing the vocabulary package without touching files or
            // contaminating the process-wide tokenizer cache used by other tests.
            var context = new MissingVocabularyContext();
            try
            {
                using var bindingScope = context.EnterContextualReflection();
                var counterType = context.LoadFromAssemblyPath(typeof(TiktokenCounter).Assembly.Location)
                    .GetType(typeof(TiktokenCounter).FullName!, throwOnError: true)!;
                using var services = new ServiceCollection().AddLogging().AddSingleton(typeof(ITokenCounter), counterType)
                    .BuildServiceProvider();
                var counter = services.GetRequiredService<ITokenCounter>();
                var request = new ChatCompletionRequest
                {
                    Model = "vision",
                    Messages = [new Message
                    {
                        Role = "user", Name = "alice",
                        Content = new List<object>
                        {
                            new TextContentPart { Text = "hello!" },
                            new ImageUrlContentPart { ImageUrl = new ImageUrl { Url = "data:image/png;base64," + new string('A', 2048), Detail = "low" } },
                            new InputAudioContentPart { InputAudio = new InputAudio { Data = "AA==", Format = "wav" } },
                            new VideoUrlContentPart { VideoUrl = new VideoUrl { Url = "https://example.com/v.mp4" } },
                            new FileContentPart { File = new FileContent { FileId = "example" } },
                            new ProviderContentPart
                            {
                                Type = "image_url",
                                ExtensionData = new() { ["image_url"] = JsonDocument.Parse("""{"url":"https://example.com/a.png","detail":"low"}""").RootElement.Clone() }
                            },
                            new ProviderContentPart { Type = "custom_part" }
                        },
                        ToolCalls = [new ToolCall { Id = "call-1", Function = new FunctionCall { Name = "tool", Arguments = "{}" } }]
                    }],
                    Tools = [new Tool { Function = new FunctionDefinition { Name = "tool", Description = "example" } }]
                };
                var wire = JsonSerializer.Deserialize(JsonSerializer.Serialize(request, CoreHttpJsonContext.Default.ChatCompletionRequest),
                    CoreHttpJsonContext.Default.ChatCompletionRequest)!;

                // 32 characters from message metadata, text, tool call and tool definition.
                var expected = new TokenCount(32 / 4 + 85 + 8192 + 16384 + 16384 + 85 + 1024, TokenCountFidelity.CharacterHeuristic);
                Assert.Equal(expected, await counter.EstimateTokenCountAsync(request.Model, request.Messages, request.Tools));
                Assert.Equal(expected, await counter.EstimateTokenCountAsync(wire.Model, wire.Messages, wire.Tools));

                // The reservations fit in Int32 tokens but exceed it when expressed as characters.
                var files = Enumerable.Repeat(new FileContentPart { File = new FileContent { FileId = "a" } }, 32_768).ToList();
                var large = await counter.EstimateTokenCountAsync(request.Model, [new Message { Role = "user", Content = files }]);
                Assert.Equal(1 + 32_768 * 16_384, large.Tokens);
            }
            finally
            {
                context.Unload();
            }
        }

        private sealed class MissingVocabularyContext() : AssemblyLoadContext(isCollectible: true)
        {
            protected override Assembly? Load(AssemblyName name)
            {
                if (name.Name == "Microsoft.ML.Tokenizers")
                    return LoadFromAssemblyPath(typeof(Microsoft.ML.Tokenizers.Tokenizer).Assembly.Location);
                if (name.Name?.StartsWith("Microsoft.ML.Tokenizers.Data.", StringComparison.Ordinal) == true)
                    throw new FileLoadException("Vocabulary package unavailable.", name.Name);
                return null;
            }
        }
    }
}
