using System.Net;
using System.Text;
using System.Text.Json;

using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Models;
using ConduitLLM.Providers;
using ConduitLLM.Providers.OpenAI;

using Microsoft.Extensions.Logging.Abstractions;

namespace ConduitLLM.Tests.Providers;

[Trait("Category", "Unit")]
[Trait("Component", "Providers")]
public sealed class OpenAIStreamingChunkTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StandardClientsPreserveDeltasUsageAndFraming(bool generic)
    {
        const string frames = """
            event: message
            data: null

            data:   {"id":"one","model":"upstream","choices":[{"delta":{"content":"世界","reasoning":"why","vendor":{"n":3},"tool_calls":[{"index":2,"function":{"name":"lookup","arguments":"{"}}]}}]}

            data:{"choices":[],"usage":{"prompt_tokens":10,"completion_tokens":5,"total_tokens":15}}

            data: [DONE]

            data: invalid


            """;
        var chunks = await Read(Client(frames, generic));
        Assert.Equal(2, chunks.Count);
        Assert.All(chunks, chunk =>
        {
            Assert.Equal("alias", chunk.Model);
            Assert.Equal("alias", chunk.OriginalModelAlias);
        });
        var delta = Assert.Single(chunks[0].Choices).Delta;
        Assert.Equal("世界", delta.Content);
        Assert.Equal("why", delta.Reasoning);
        Assert.Equal(3, delta.ExtensionData!["vendor"].GetProperty("n").GetInt32());
        var call = Assert.Single(delta.ToolCalls!);
        Assert.Equal(2, call.Index);
        Assert.Equal("lookup", call.Function!.Name);
        Assert.Equal("{", call.Function.Arguments);
        Assert.Equal(15, chunks[1].Usage!.TotalTokens);
    }

    [Theory]
    [InlineData("invalid", typeof(InvalidOperationException))]
    [InlineData("{\"created\":\"wrong\",", typeof(InvalidOperationException))]
    [InlineData("{\"created\":\"wrong\"}", typeof(JsonException))]
    public async Task InvalidFramesStillFailLikeTheOriginalMapper(string data, Type cause)
    {
        var frames = $"data: {data}\n\ndata: {{}}\n\n";
        foreach (var generic in new[] { false, true })
        {
            var failure = await Assert.ThrowsAsync<LLMCommunicationException>(() => Read(Client(frames, generic)));
            Assert.IsType(cause, failure.InnerException);
        }
    }

    [Fact]
    public async Task SubclassesStillReceiveUndefinedAndCanTransformOrSuppressFrames()
    {
        var factory = new Factory("data: invalid\n\ndata: {\"skip\":true}\n\ndata: {}\n\n");
        var client = new CustomClient(factory);
        var chunks = await Read(client);
        Assert.Equal(new[] { "recovered", "transformed" }, chunks.Select(chunk => chunk.Id));
    }

    [Fact]
    public async Task CancellationStopsBeforeTheNextBufferedFrame()
    {
        using var cancellation = new CancellationTokenSource();
        var client = Client("data: {}\n\ndata: invalid\n\n", false);
        await using var reader = client.StreamChatCompletionAsync(Request(), cancellationToken: cancellation.Token)
            .GetAsyncEnumerator();
        Assert.True(await reader.MoveNextAsync());
        cancellation.Cancel();
        Assert.False(await reader.MoveNextAsync());
    }

    private static Provider Provider(bool generic) => new()
    {
        Id = 1, ProviderType = generic ? ProviderType.OpenAICompatible : ProviderType.OpenAI,
        ProviderName = "OpenAI", BaseUrl = "https://example.invalid/v1/"
    };

    private static ProviderKeyCredential Credential() => new() { Id = 1, ProviderId = 1, ApiKey = "test" };

    private static BaseLLMClient Client(string frames, bool generic) => generic
        ? new OpenAICompatibleGenericClient(Provider(true), Credential(), "model",
            NullLogger<OpenAICompatibleGenericClient>.Instance, new Factory(frames))
        : new OpenAIClient(Provider(false), Credential(), "model",
            NullLogger<OpenAIClient>.Instance, new Factory(frames));

    private static ChatCompletionRequest Request() => new()
    {
        Model = "alias", Messages = [new Message { Role = "user", Content = "hello" }]
    };

    private static async Task<List<ChatCompletionChunk>> Read(BaseLLMClient client)
    {
        var chunks = new List<ChatCompletionChunk>();
        await foreach (var chunk in client.StreamChatCompletionAsync(Request())) chunks.Add(chunk);
        return chunks;
    }

    private sealed class CustomClient(IHttpClientFactory factory)
        : OpenAIClient(Provider(false), Credential(), "model", NullLogger<OpenAIClient>.Instance, factory)
    {
        protected override ChatCompletionChunk? MapStreamingChunk(JsonElement chunk)
        {
            if (chunk.ValueKind == JsonValueKind.Undefined) return new() { Id = "recovered" };
            return chunk.TryGetProperty("skip", out _) ? null : base.MapStreamingChunk(chunk);
        }

        protected override string TransformChunkJson(JsonElement chunk) => """{"id":"transformed"}""";
    }

    private sealed class Factory(string frames) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(frames))
        {
            BaseAddress = new Uri("https://example.invalid/v1/")
        };
    }

    private sealed class Handler(string frames) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(frames, Encoding.UTF8, "text/event-stream")
            });
    }
}
