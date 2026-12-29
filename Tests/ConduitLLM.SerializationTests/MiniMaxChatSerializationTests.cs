using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Models;
using ConduitLLM.Providers.MiniMax;

using Microsoft.Extensions.Logging;

namespace ConduitLLM.SerializationTests;

public sealed class MiniMaxChatSerializationTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DebugChatAndStreaming_SerializeToolsAndMultimodalContentWithoutReflection(bool stream, bool jsonContent)
    {
        using var content = JsonDocument.Parse("""[{"type":"text","text":"fixture question"},{"type":"image_url","image_url":{"url":"https://cdn.invalid/image.png"}}]""");
        using var handler = new ChatHandler(stream);
        var logger = new DebugLogger();
        var client = new MiniMaxClient(
            new Provider { Id = 1, ProviderName = "fixture", ProviderType = ProviderType.MiniMax, BaseUrl = "https://provider.invalid" },
            new ProviderKeyCredential { Id = 1, ProviderId = 1, ApiKey = "fixture-key" },
            "fixture-model", logger, new ClientFactory(handler));
        var request = new ChatCompletionRequest
        {
            Model = "fixture-model",
            Messages = [new Message
            {
                Role = "user", Content = jsonContent ? content.RootElement.Clone() : new List<object>
                {
                    new TextContentPart { Text = "fixture question" },
                    new ImageUrlContentPart { ImageUrl = new ImageUrl { Url = "https://cdn.invalid/image.png" } }
                }
            }],
            Tools = [new Tool { Function = new FunctionDefinition
            {
                Name = "get_weather",
                Parameters = JsonNode.Parse("""{"type":"object","properties":{"city":{"type":"string"}},"required":["city"]}""")!.AsObject()
            }}],
            ToolChoice = ToolChoice.Function("get_weather"), ResponseFormat = ResponseFormat.Json()
        };

        if (stream)
        {
            var chunks = new List<ChatCompletionChunk>();
            await foreach (var chunk in client.StreamChatCompletionAsync(request)) chunks.Add(chunk);
            Assert.Equal("ok", string.Concat(chunks.SelectMany(chunk => chunk.Choices).Select(choice => choice.Delta.Content)));
            Assert.Equal("stop", chunks.Last().Choices.Single().FinishReason);
            Assert.Equal(2, chunks.Count);
            Assert.Null(chunks[0].Usage);
            Assert.Equal(1, chunks[1].Usage!.PromptTokens);
            Assert.Equal(1, chunks[1].Usage!.CompletionTokens);
            Assert.Equal(2, chunks[1].Usage!.TotalTokens);
            Assert.Equal(1, chunks[1].Usage!.CachedInputTokens);
            Assert.True(chunks[1].Usage!.CachedInputTokensIncludedInPrompt);
        }
        else
        {
            var response = await client.CreateChatCompletionAsync(request);
            Assert.Equal("ok", response.Choices.Single().Message.Content);
            Assert.Equal(2, response.Usage!.TotalTokens);
            Assert.Equal(1, response.Usage.CachedInputTokens);
            Assert.True(response.Usage.CachedInputTokensIncludedInPrompt);
        }

        Assert.Contains(logger.Messages, message => message.Contains("get_weather", StringComparison.Ordinal));
        Assert.Equal(stream ? "/v1/text/chatcompletion_v2" : "/v1/chat/completions", handler.Endpoint!.AbsolutePath);
        using var document = JsonDocument.Parse(handler.SubmittedBody!);
        var submitted = document.RootElement;
        Assert.Equal(stream, submitted.GetProperty("stream").GetBoolean());
        Assert.Equal("get_weather", submitted.GetProperty("tool_choice").GetProperty("function").GetProperty("name").GetString());
        var schema = submitted.GetProperty("tools")[0].GetProperty("function").GetProperty("parameters");
        Assert.Equal("string", schema.GetProperty("properties").GetProperty("city").GetProperty("type").GetString());
        Assert.Equal("city", schema.GetProperty("required")[0].GetString());
        var message = submitted.GetProperty("messages")[0];
        Assert.Equal("fixture question", message.GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Equal("https://cdn.invalid/image.png", message.GetProperty("content")[1].GetProperty("image_url").GetProperty("url").GetString());
        Assert.Equal("json_schema", submitted.GetProperty("reply_constraints").GetProperty("guidance_type").GetString());
        Assert.Equal("object", submitted.GetProperty("reply_constraints").GetProperty("json_schema").GetProperty("type").GetString());
        if (stream)
        {
            Assert.Equal("user", message.GetProperty("name").GetString());
        }
        else
        {
            Assert.False(message.TryGetProperty("name", out _));
        }
        Assert.False(submitted.TryGetProperty("max_tokens", out _));
    }

    [Theory]
    [InlineData("MiniMax-M4", false)]
    [InlineData("MiniMax-M4", true)]
    [InlineData("MiniMax-M3.1-Flash", false)]
    [InlineData("MiniMax-M3.1-Flash", true)]
    public async Task CurrentModels_PreserveOptionsAndOnlyRequestStreamUsageWhenStreaming(string model, bool stream)
    {
        using var handler = new ChatHandler(stream);
        var client = new MiniMaxClient(
            new Provider { Id = 1, ProviderName = "fixture", ProviderType = ProviderType.MiniMax, BaseUrl = "https://provider.invalid" },
            new ProviderKeyCredential { Id = 1, ProviderId = 1, ApiKey = "fixture-key" },
            model == "MiniMax-M4" ? "MiniMax-M3.1-Flash" : "MiniMax-M4",
            new DebugLogger(), new ClientFactory(handler));
        var request = new ChatCompletionRequest
        {
            Model = model,
            MaxCompletionTokens = 17,
            ReasoningEffort = "medium",
            Messages = [new Message { Role = "user", Content = "test" }]
        };

        if (stream)
        {
            var totals = new List<Usage>();
            await foreach (var chunk in client.StreamChatCompletionAsync(request))
                if (chunk.Usage != null) totals.Add(chunk.Usage);
            Assert.Equal(1, Assert.Single(totals).CachedInputTokens);
        }
        else
        {
            var response = await client.CreateChatCompletionAsync(request);
            Assert.Equal(1, response.Usage!.CachedInputTokens);
        }

        Assert.Equal("https://provider.invalid/v1/chat/completions", handler.Endpoint!.AbsoluteUri);
        using var document = JsonDocument.Parse(handler.SubmittedBody!);
        var body = document.RootElement;
        Assert.Equal(model, body.GetProperty("model").GetString());
        Assert.Equal(17, body.GetProperty("max_completion_tokens").GetInt32());
        Assert.False(body.TryGetProperty("max_tokens", out _));
        Assert.Equal("medium", body.GetProperty("reasoning_effort").GetString());
        Assert.Equal(stream, body.GetProperty("stream").GetBoolean());
        Assert.Equal(stream, body.TryGetProperty("stream_options", out var streamOptions));
        if (stream) Assert.True(streamOptions.GetProperty("include_usage").GetBoolean());
        Assert.Null(request.StreamOptions);
    }

    [Theory]
    [InlineData("MiniMax-M4", "public-fast", false, 100, 17)]
    [InlineData("MiniMax-M4", "public-fast", true, null, 17)]
    [InlineData("MiniMax-M3.1-Flash", "MiniMax-M4", false, null, 17)]
    [InlineData("MiniMax-M3.1-Flash", "MiniMax-M4", true, 12, 12)]
    public async Task MappedAlias_UsesProviderModelAndReservationWhilePreservingCallerModel(
        string providerModel, string alias, bool stream, int? declared, int expected)
    {
        using var handler = new ChatHandler(stream);
        var client = new MiniMaxClient(
            new Provider { Id = 1, ProviderName = "fixture", ProviderType = ProviderType.MiniMax, BaseUrl = "https://provider.invalid" },
            new ProviderKeyCredential { Id = 1, ProviderId = 1, ApiKey = "fixture-key" },
            providerModel, new DebugLogger(), new ClientFactory(handler));
        var request = new ChatCompletionRequest
        {
            Model = alias,
            SelectedMappingId = 42,
            MaxCompletionTokens = declared,
            ReservedOutputTokenLimit = 17,
            StreamOptions = new StreamOptions { IncludeUsage = false },
            Messages = [new Message { Role = "user", Content = "test" }]
        };

        if (stream)
        {
            var chunks = new List<ChatCompletionChunk>();
            await foreach (var chunk in client.StreamChatCompletionAsync(request))
                chunks.Add(chunk);
            Assert.NotEmpty(chunks);
            Assert.All(chunks, chunk => Assert.Equal(alias, chunk.Model));
        }
        else
        {
            Assert.Equal(alias, (await client.CreateChatCompletionAsync(request)).Model);
        }

        Assert.Equal("/v1/chat/completions", handler.Endpoint!.AbsolutePath);
        using var document = JsonDocument.Parse(handler.SubmittedBody!);
        var body = document.RootElement;
        Assert.Equal(providerModel, body.GetProperty("model").GetString());
        Assert.Equal(expected, body.GetProperty("max_completion_tokens").GetInt32());
        Assert.False(body.TryGetProperty("max_tokens", out _));
        Assert.Equal(stream, body.TryGetProperty("stream_options", out var options));
        if (stream) Assert.True(options.GetProperty("include_usage").GetBoolean());
        Assert.Equal(alias, request.Model);
        Assert.Equal(declared, request.MaxCompletionTokens);
        Assert.False(request.StreamOptions.IncludeUsage);
    }

    [Theory]
    [InlineData("", 42, "MiniMax-M4", "MiniMax-M4", true)]
    [InlineData("Unknown", 42, "MiniMax-M4", "MiniMax-M4", true)]
    [InlineData("default-model-id", null, "MiniMax-M4", "MiniMax-M4", true)]
    [InlineData("provider-model", null, "legacy", "legacy", false)]
    [InlineData("MiniMax-M4", null, "MiniMax-M3.1-Flash", "MiniMax-M3.1-Flash", true)]
    [InlineData("MiniMax-M4", null, "legacy", "legacy", false)]
    [InlineData("MiniMax-M4", 42, "public-fast", "MiniMax-M4", true)]
    [InlineData("legacy", 42, "MiniMax-M4", "legacy", false)]
    public async Task StreamProtocol_FollowsMappedModelOrUnmappedRequestFallback(
        string providerModel, int? mappingId, string alias, string expectedModel, bool modern)
    {
        using var handler = new ChatHandler(true);
        var client = new MiniMaxClient(
            new Provider { Id = 1, ProviderName = "fixture", ProviderType = ProviderType.MiniMax, BaseUrl = "https://provider.invalid" },
            new ProviderKeyCredential { Id = 1, ProviderId = 1, ApiKey = "fixture-key" },
            providerModel, new DebugLogger(), new ClientFactory(handler));
        var request = new ChatCompletionRequest
        {
            Model = alias, SelectedMappingId = mappingId, MaxTokens = 9,
            Messages = [new Message { Role = "user", Content = "test" }]
        };

        await foreach (var _ in client.StreamChatCompletionAsync(request)) { }

        Assert.Equal(modern ? "/v1/chat/completions" : "/v1/text/chatcompletion_v2", handler.Endpoint!.AbsolutePath);
        using var document = JsonDocument.Parse(handler.SubmittedBody!);
        var body = document.RootElement;
        Assert.Equal(expectedModel, body.GetProperty("model").GetString());
        Assert.Equal(9, body.GetProperty("max_tokens").GetInt32());
        Assert.Equal(modern, body.TryGetProperty("stream_options", out _));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, """{"object":"list","data":[{"id":"MiniMax-M4","owned_by":"minimax"}]}""", true)]
    [InlineData(HttpStatusCode.OK, """{"base_resp":{"status_code":1004},"object":"list","data":[]}""", false)]
    [InlineData(HttpStatusCode.OK, """{"object":"list","data":[{}]}""", false)]
    [InlineData(HttpStatusCode.OK, """{"choices":[]}""", false)]
    [InlineData(HttpStatusCode.OK, "invalid", false)]
    [InlineData(HttpStatusCode.Unauthorized, "rejected", false)]
    public async Task Authentication_UsesAuthenticatedModelListWithoutGeneratingTokens(
        HttpStatusCode status, string body, bool success)
    {
        using var verification = new HttpResponseMessage(status) { Content = new StringContent(body) };
        using var discovery = new HttpResponseMessage(status) { Content = new StringContent(body) };
        using var handler = new ModelsHandler(verification, discovery);
        var client = new MiniMaxClient(
            new Provider { Id = 1, ProviderName = "fixture", ProviderType = ProviderType.MiniMax, BaseUrl = "https://provider.invalid" },
            new ProviderKeyCredential { Id = 1, ProviderId = 1, ApiKey = "fixture-key" },
            "fixture-model", new DebugLogger(), new ClientFactory(handler));

        Assert.Equal("https://provider.invalid/v1/models", client.GetHealthCheckUrl());
        var result = await client.VerifyAuthenticationAsync("override-key", "https://override.invalid/");
        Assert.Equal(success, result.IsSuccess);
        Assert.Equal(("https://override.invalid/v1/models", "Bearer override-key"), Assert.Single(handler.Calls));
        if (success)
        {
            Assert.Equal("MiniMax-M4", Assert.Single(await client.GetModelsAsync()).Id);
            Assert.Equal(("https://provider.invalid/v1/models", "Bearer fixture-key"), handler.Calls.Last());
        }
    }

    private sealed class ModelsHandler(HttpResponseMessage verification, HttpResponseMessage discovery) : HttpMessageHandler
    {
        public List<(string Url, string Authorization)> Calls { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Null(request.Content);
            Assert.Equal("application/json", Assert.Single(request.Headers.Accept).MediaType);
            Calls.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization!.ToString()));
            return Task.FromResult(Calls.Count == 1 ? verification : discovery);
        }
    }

    private sealed class DebugLogger : ILogger<MiniMaxClient>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Add(formatter(state, exception));
    }

    private sealed class ClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class ChatHandler(bool stream) : HttpMessageHandler
    {
        public string? SubmittedBody { get; private set; }
        public Uri? Endpoint { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Endpoint = request.RequestUri;
            SubmittedBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            var response = stream
                ? "data: {\"id\":\"fixture\",\"choices\":[{\"index\":0,\"delta\":{\"role\":\"assistant\",\"content\":\"ok\"}}]}\n\ndata: {\"id\":\"fixture\",\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":1,\"prompt_tokens_details\":{\"cached_tokens\":1},\"completion_tokens\":1,\"total_tokens\":2}}\n\ndata: [DONE]\n\n"
                : """{"id":"fixture","choices":[{"index":0,"message":{"role":"assistant","content":"ok"},"finish_reason":"stop"}],"usage":{"prompt_tokens":1,"prompt_tokens_details":{"cached_tokens":1},"completion_tokens":1,"total_tokens":2}}""";
            return new(HttpStatusCode.OK) { Content = new StringContent(response, Encoding.UTF8, stream ? "text/event-stream" : "application/json") };
        }
    }
}
