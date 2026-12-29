using System.Net;
using System.Text;
using System.Text.Json;

using ConduitLLM.Configuration;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Services;
using ConduitLLM.Gateway.Billing;
using ConduitLLM.Gateway.Endpoints;
using ConduitLLM.Gateway.Middleware;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Gateway.UsageTracking;
using ConduitLLM.Providers.MiniMax;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace ConduitLLM.Tests.Providers;

[Trait("Category", "Unit")]
[Trait("Component", "Providers")]
public sealed class MiniMaxStreamingAccountingTests
{
    private const string ContentFrame = """
        {"id":"minimax-1","created":1,"model":"provider-model","choices":[{"index":0,"delta":{"role":"assistant","content":"ok"}}]}
        """;

    private const string FinalFrame = """
        {"id":"minimax-1","created":1,"choices":[{"index":0,"delta":{},"finish_reason":"stop"}],"usage":{"prompt_tokens":1,"completion_tokens":1,"total_tokens":2}}
        """;

    [Fact]
    public async Task StreamChatCompletionAsync_ForwardsFinalUsageAndPreservesProviderRequest()
    {
        var factory = new SseHttpClientFactory(ContentFrame, FinalFrame);
        var chunks = await ReadChunksAsync(CreateClient(factory));

        Assert.Collection(chunks,
            chunk =>
            {
                Assert.Equal("ok", Assert.Single(chunk.Choices).Delta.Content);
                Assert.Null(chunk.Usage);
            },
            chunk =>
            {
                Assert.Equal(FinishReason.Stop, Assert.Single(chunk.Choices).FinishReason);
                AssertUsage(chunk.Usage);
            });
        Assert.All(chunks, chunk =>
        {
            Assert.Equal("minimax-1", chunk.Id);
            Assert.Equal("chat.completion.chunk", chunk.Object);
            Assert.Equal(1, chunk.Created);
            Assert.Equal("test-model", chunk.Model);
        });
        Assert.Equal(HttpMethod.Post, factory.Method);
        Assert.EndsWith("/v1/text/chatcompletion_v2", factory.RequestUri.AbsolutePath);
        Assert.Equal("Bearer test-key", factory.Authorization);
        Assert.Contains("text/event-stream", factory.Accept);
        using var request = JsonDocument.Parse(factory.RequestBody);
        Assert.True(request.RootElement.GetProperty("stream").GetBoolean());
        Assert.False(request.RootElement.TryGetProperty("stream_options", out _));
        Assert.Equal("test-model", request.RootElement.GetProperty("model").GetString());
        Assert.Equal("hello", request.RootElement.GetProperty("messages")[0].GetProperty("content").GetString());
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    public async Task StreamChatCompletionAsync_ForwardsUsageOnlyFinalFrames(string choices)
    {
        var frame = $$$"""
            {"id":"minimax-1","choices":{{{choices}}},"usage":{"prompt_tokens":1,"completion_tokens":1,"total_tokens":2}}
            """;
        var chunks = await ReadChunksAsync(CreateClient(new SseHttpClientFactory(ContentFrame, frame)));

        Assert.Equal("ok", Assert.Single(chunks[0].Choices).Delta.Content);
        Assert.Empty(chunks[1].Choices);
        AssertUsage(chunks[1].Usage);
        Assert.Equal(2, chunks.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"usage\":null")]
    [InlineData(",\"usage\":{}")]
    [InlineData(",\"usage\":{\"total_characters\":2}")]
    public async Task StreamChatCompletionAsync_DoesNotInventTokenUsage(string usage)
    {
        var frame = $$$"""
            {"id":"minimax-1","choices":[{"index":0,"delta":{},"finish_reason":"stop"}]{{{usage}}}}
            """;
        var chunks = await ReadChunksAsync(CreateClient(new SseHttpClientFactory(ContentFrame, frame)));

        Assert.Equal(2, chunks.Count);
        Assert.Equal(FinishReason.Stop, Assert.Single(chunks[1].Choices).FinishReason);
        Assert.Null(chunks[1].Usage);
    }

    [Theory]
    [InlineData("{\"prompt_tokens\":0,\"completion_tokens\":0,\"total_tokens\":0}", 0, 0, 0)]
    [InlineData("{\"prompt_tokens\":0}", 0, null, null)]
    [InlineData("{\"prompt_tokens\":3}", 3, null, null)]
    [InlineData("{\"completion_tokens\":4}", null, 4, null)]
    [InlineData("{\"total_tokens\":7}", null, null, 7)]
    public async Task StreamChatCompletionAsync_PreservesReportedZeroAndPartialTokenUsage(
        string usage, int? promptTokens, int? completionTokens, int? totalTokens)
    {
        var frame = $$$"""
            {"id":"minimax-1","choices":[],"usage":{{{usage}}}}
            """;
        var chunk = Assert.Single(await ReadChunksAsync(CreateClient(new SseHttpClientFactory(frame))));

        Assert.Empty(chunk.Choices);
        Assert.NotNull(chunk.Usage);
        Assert.Equal(promptTokens, chunk.Usage.PromptTokens);
        Assert.Equal(completionTokens, chunk.Usage.CompletionTokens);
        Assert.Equal(totalTokens, chunk.Usage.TotalTokens);
    }

    [Fact]
    public async Task StreamChatCompletionAsync_RetainsUsageWhileSuppressingRedundantFinalMessage()
    {
        const string finalMessage = """
            {"id":"minimax-1","object":"chat.completion","choices":[{"index":0,"message":{"role":"assistant","content":"ok"},"finish_reason":"stop"}],"usage":{"prompt_tokens":1,"completion_tokens":1,"total_tokens":2}}
            """;
        var chunks = await ReadChunksAsync(CreateClient(new SseHttpClientFactory(ContentFrame, finalMessage)));

        Assert.Equal("ok", string.Concat(chunks.SelectMany(chunk => chunk.Choices).Select(choice => choice.Delta.Content)));
        var finalChoice = Assert.Single(chunks[1].Choices);
        Assert.Null(finalChoice.Delta.Content);
        Assert.Equal(MessageRole.Assistant, finalChoice.Delta.Role);
        Assert.Equal(FinishReason.Stop, finalChoice.FinishReason);
        Assert.Equal("chat.completion.chunk", chunks[1].Object);
        AssertUsage(chunks[1].Usage);
    }

    [Theory]
    [InlineData("delta")]
    [InlineData("message")]
    public async Task StreamChatCompletionAsync_PreservesFunctionCallsWithUsage(string field)
    {
        var frame = $$$"""
            {"id":"minimax-1","choices":[{"index":0,"{{{field}}}":{"role":"assistant","function_call":{"name":"lookup","arguments":"{\"id\":7}"}},"finish_reason":"tool_calls"}],"usage":{"prompt_tokens":1,"completion_tokens":1,"total_tokens":2}}
            """;
        var chunks = await ReadChunksAsync(CreateClient(new SseHttpClientFactory(frame)));

        var chunk = Assert.Single(chunks);
        AssertUsage(chunk.Usage);
        var choice = Assert.Single(chunk.Choices);
        Assert.Equal(FinishReason.ToolCalls, choice.FinishReason);
        var tool = Assert.Single(choice.Delta.ToolCalls);
        Assert.Equal(0, tool.Index);
        Assert.False(string.IsNullOrEmpty(tool.Id));
        Assert.Equal("function", tool.Type);
        Assert.Equal("lookup", tool.Function.Name);
        Assert.Equal("{\"id\":7}", tool.Function.Arguments);
    }

    [Theory]
    [InlineData("MiniMax-M4", null, null, 4096, "max_completion_tokens", 4096)]
    [InlineData("MiniMax-M3.1-Flash", 60000, null, 32768, "max_tokens", 32768)]
    [InlineData("MiniMax-M4", null, 50000, 32768, "max_completion_tokens", 32768)]
    [InlineData("MiniMax-M3.1-Flash", null, 32, 32, "max_completion_tokens", 32)]
    [InlineData("MiniMax-M4", 42, null, 42, "max_tokens", 42)]
    public async Task StreamChatCompletionAsync_RequestsTotalsAndHonorsEnforcedLimit(
        string model, int? legacy, int? completion, int reserved, string field, int expected)
    {
        var request = CreateRequest();
        request.Model = model;
        request.MaxTokens = legacy;
        request.MaxCompletionTokens = completion;
        request.ReasoningEffort = "low";
        request.Temperature = 0.3;
        request.TopP = 0.9;
        request.StreamOptions = new StreamOptions { IncludeUsage = false };
        var estimator = new Mock<IChatSpendEstimator>();
        estimator.Setup(item => item.EstimateMaximumCostAsync(request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatSpendEstimate(true, 1m, 32, reserved, 3));
        var reservations = new Mock<ISpendReservationService>();
        reservations.Setup(item => item.ReserveAsync(42, It.IsAny<string>(), 1m))
            .ReturnsAsync(new SpendReservationResult(SpendReservationOutcome.Reserved, 1m));
        var admission = new ChatSpendAdmission(estimator.Object, reservations.Object,
            new BillingAdmissionOptions { Mode = BillingAdmissionMode.Enforce }, NullLogger.Instance);
        Assert.Null(await admission.ReserveAsync(request, 42, new RequestAccountingContext(), CancellationToken.None));

        var factory = new SseHttpClientFactory(ContentFrame, FinalFrame);
        await foreach (var _ in CreateClient(factory).StreamChatCompletionAsync(request)) { }

        Assert.Equal("/v1/chat/completions", factory.RequestUri.AbsolutePath);
        using var document = JsonDocument.Parse(factory.RequestBody);
        var wire = document.RootElement;
        Assert.True(wire.GetProperty("stream_options").GetProperty("include_usage").GetBoolean());
        Assert.True(wire.GetProperty("stream").GetBoolean());
        Assert.Equal(expected, wire.GetProperty(field).GetInt32());
        Assert.False(wire.TryGetProperty(field == "max_tokens" ? "max_completion_tokens" : "max_tokens", out _));
        Assert.Equal(model, wire.GetProperty("model").GetString());
        Assert.Equal("low", wire.GetProperty("reasoning_effort").GetString());
        Assert.Equal(0.3, wire.GetProperty("temperature").GetDouble());
        Assert.Equal(0.9, wire.GetProperty("top_p").GetDouble());
        Assert.Equal("hello", wire.GetProperty("messages")[0].GetProperty("content").GetString());
        Assert.False(wire.GetProperty("messages")[0].TryGetProperty("name", out _));
        Assert.False(request.StreamOptions.IncludeUsage);
        Assert.Equal(legacy, request.MaxTokens);
        Assert.Equal(completion, request.MaxCompletionTokens);
        Assert.DoesNotContain("ReservedOutputTokenLimit", JsonSerializer.Serialize(request));
    }

    [Theory]
    [InlineData(false, "test-model", false)]
    [InlineData(true, "test-model", false)]
    [InlineData(true, "MiniMax-M4", false)]
    [InlineData(true, "MiniMax-M3.1-Flash", true)]
    public async Task GatewayStream_AccountsReportedUsageExactlyOnce(bool usageOnly, string model, bool includeUsage)
    {
        var chat = CreateRequest();
        chat.Model = model;
        chat.StreamOptions = new StreamOptions { IncludeUsage = includeUsage };
        var finalFrame = usageOnly
            ? """{"id":"minimax-1","choices":[],"usage":{"prompt_tokens":1,"completion_tokens":1,"total_tokens":2}}"""
            : FinalFrame;
        const string stopFrame = """{"id":"minimax-1","choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}""";
        var factory = usageOnly && model != "test-model"
            ? new SseHttpClientFactory(ContentFrame, stopFrame, finalFrame)
            : new SseHttpClientFactory(ContentFrame, finalFrame);
        var provider = CreateClient(factory);
        var clients = new Mock<ILLMClientFactory>();
        clients.Setup(service => service.GetClientAsync(model, It.IsAny<CancellationToken>()))
            .ReturnsAsync(provider);
        var estimator = new Mock<IUsageEstimationService>(MockBehavior.Strict);
        using var services = new ServiceCollection().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        GatewayTestRoutes.SetRequest(context, "/v1/chat/completions");
        context.Items["VirtualKeyId"] = 42;
        context.Items["ProviderType"] = ProviderType.MiniMax;
        context.Response.Body = new MemoryStream();
        var endpoints = new ChatEndpoints(
            new Conduit(clients.Object, NullLogger<Conduit>.Instance),
            NullLogger<ChatEndpoints>.Instance, Mock.Of<IModelProviderMappingReader>(),
            GatewayJsonOptions.Create(), Mock.Of<IEventPublisher>(),
            Mock.Of<IGlobalSettingsCacheService>(), estimator.Object,
            httpContextAccessor: new HttpContextAccessor { HttpContext = context });
        var pricing = new Mock<ICostCalculationService>();
        pricing.Setup(service => service.CalculateCostAsync(
                model, It.IsAny<Usage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0.01m);
        var spend = new Mock<IBatchSpendUpdateService>();
        spend.SetupGet(service => service.IsHealthy).Returns(true);
        spend.Setup(service => service.QueueSpendUpdateAsync(42, It.IsAny<decimal>(), It.IsAny<DateTime?>()))
            .Returns(Task.CompletedTask);
        var logs = new List<LogRequestDto>();
        var writer = new Mock<IRequestLogRuntimeWriter>();
        writer.Setup(service => service.LogRequestAsync(It.IsAny<LogRequestDto>()))
            .Callback<LogRequestDto>(logs.Add).Returns(Task.CompletedTask);
        var middleware = new UsageTrackingMiddleware(
            async _ => { await endpoints.CreateChatCompletion(chat); },
            NullLogger<UsageTrackingMiddleware>.Instance);

        await middleware.InvokeAsync(context, pricing.Object, spend.Object, writer.Object,
            Mock.Of<IVirtualKeyRuntimeService>(), Mock.Of<IBillingAuditService>(), Mock.Of<IToolCostCalculationService>());

        var accounting = context.GetRequestAccountingSnapshot();
        Assert.NotNull(accounting.ProviderUsage);
        Assert.Equal(UsageEvidenceSource.Provider, accounting.ProviderUsage.Source);
        AssertUsage(accounting.ProviderUsage.Usage);
        Assert.False(accounting.IsIndeterminate);
        Assert.Empty(estimator.Invocations);
        if (model != "test-model")
        {
            using var upstream = JsonDocument.Parse(factory.RequestBody);
            Assert.True(upstream.RootElement.GetProperty("stream_options").GetProperty("include_usage").GetBoolean());
            var sse = Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());
            Assert.Equal(includeUsage, sse.Contains("\"prompt_tokens\"", StringComparison.Ordinal));
        }
        pricing.Verify(service => service.CalculateCostAsync(model,
            It.Is<Usage>(usage => usage.PromptTokens == 1 && usage.CompletionTokens == 1 && usage.TotalTokens == 2),
            It.IsAny<CancellationToken>()), Times.Once);
        spend.Verify(service => service.QueueSpendUpdateAsync(42, 0.01m, It.IsAny<DateTime?>()), Times.Once);
        var log = Assert.Single(logs);
        Assert.Equal(1, log.InputTokens);
        Assert.Equal(1, log.OutputTokens);
        Assert.Equal(0.01m, log.Cost);
        writer.Verify(service => service.LogRequestAsync(It.IsAny<LogRequestDto>()), Times.Once);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"total_tokens\":2}")]
    [InlineData("{\"prompt_tokens\":1}")]
    [InlineData("{\"completion_tokens\":1}")]
    [InlineData("{\"prompt_tokens\":1,\"completion_tokens\":-1}")]
    [InlineData("{\"prompt_tokens\":1,\"completion_tokens\":1,\"total_tokens\":3}")]
    [InlineData("{\"prompt_tokens\":1,\"completion_tokens\":1,\"prompt_tokens_details\":{\"cached_tokens\":2}}")]
    public async Task ModernChat_RejectsUnpriceableUsageOnBothTransports(string usage)
    {
        var frame = $$$"""{"id":"m","choices":[],"usage":{{{usage}}}}""";
        var request = CreateRequest();
        request.Model = "MiniMax-M4";
        request.Stream = false;
        var client = CreateClient(new SseHttpClientFactory { Body = frame, Mime = "application/json" });
        await Assert.ThrowsAnyAsync<ConduitLLM.Core.Exceptions.ConduitException>(
            () => client.CreateChatCompletionAsync(request));
        await RejectModernStreamAsync(new SseHttpClientFactory(ContentFrame, FinalFrame, frame));
    }

    [Fact]
    public async Task ModernStream_CannotSettleFromAnEarlierFrameAfterFailure()
    {
        await RejectModernStreamAsync(new SseHttpClientFactory(ContentFrame));
        await RejectModernStreamAsync(new SseHttpClientFactory(ContentFrame, FinalFrame, "{"));
        await RejectModernStreamAsync(new SseHttpClientFactory(ContentFrame, FinalFrame, """{"error":{"message":"failed"}}"""));
        await RejectModernStreamAsync(new SseHttpClientFactory { Body = $"data: {FinalFrame}\n\n" });
    }

    private static async Task RejectModernStreamAsync(SseHttpClientFactory factory)
    {
        var request = CreateRequest();
        request.Model = "MiniMax-M3.1-Flash";
        var client = CreateClient(factory);
        await Assert.ThrowsAnyAsync<ConduitLLM.Core.Exceptions.ConduitException>(async () =>
        {
            await foreach (var chunk in client.StreamChatCompletionAsync(request))
            {
                Assert.Null(chunk.Usage);
            }
        });
    }

    [Fact]
    public async Task ModernStream_RejectsOversizedMultilineEventEvenWithValidUsage()
    {
        var padding = new string('x', 1024);
        var lines = string.Concat(Enumerable.Repeat($"data: \"{padding}\",\n", 1024));
        var body = $"data: {{\"padding\":[\n{lines}data: \"\"]}}\n\ndata: {FinalFrame}\n\ndata: [DONE]\n\n";
        await RejectModernStreamAsync(new SseHttpClientFactory { Body = body });
    }

    [Fact]
    public async Task ModernStream_PublishesOnlyTheRevisedCountsAfterStop()
    {
        const string revision = """{"id":"minimax-1","choices":[],"usage":{"prompt_tokens":3,"completion_tokens":2,"total_tokens":5,"prompt_tokens_details":{"cached_tokens":1}}}""";
        var multiline = revision.Replace(",\"usage\"", ",\ndata: \"usage\"", StringComparison.Ordinal);
        var client = CreateClient(new SseHttpClientFactory(ContentFrame, FinalFrame, multiline));
        var request = CreateRequest();
        request.Model = "MiniMax-M4";
        var reports = new List<Usage>();
        await foreach (var chunk in client.StreamChatCompletionAsync(request))
        {
            if (chunk.Usage is { } usage) reports.Add(usage);
        }
        var final = Assert.Single(reports);
        Assert.Equal(3, final.PromptTokens);
        Assert.Equal(2, final.CompletionTokens);
        Assert.Equal(5, final.TotalTokens);
        Assert.Equal(1, final.CachedInputTokens);
    }

    private static void AssertUsage(Usage usage)
    {
        Assert.NotNull(usage);
        Assert.Equal(1, usage.PromptTokens);
        Assert.Equal(1, usage.CompletionTokens);
        Assert.Equal(2, usage.TotalTokens);
    }

    private static ChatCompletionRequest CreateRequest() => new()
    {
        Model = "test-model", Stream = true,
        Messages = [new Message { Role = MessageRole.User, Content = "hello" }]
    };

    private static MiniMaxClient CreateClient(SseHttpClientFactory factory) => new(
        new Provider { Id = 1, ProviderType = ProviderType.MiniMax, ProviderName = "MiniMax" },
        new ProviderKeyCredential { Id = 1, ProviderId = 1, ApiKey = "test-key" },
        "provider-model", NullLogger<MiniMaxClient>.Instance, factory);

    private static async Task<List<ChatCompletionChunk>> ReadChunksAsync(MiniMaxClient client)
    {
        var chunks = new List<ChatCompletionChunk>();
        await foreach (var chunk in client.StreamChatCompletionAsync(CreateRequest())) chunks.Add(chunk);
        return chunks;
    }

    private sealed class SseHttpClientFactory(params string[] frames) : IHttpClientFactory
    {
        public string Body { get; init; }
        public string Mime { get; init; } = "text/event-stream";
        private string ResponseBody { get; } =
            string.Join("\n\n", frames.Select(frame => $"data: {frame}")) + "\n\ndata: [DONE]\n\n";

        public HttpMethod Method { get; private set; }
        public Uri RequestUri { get; private set; }
        public string Authorization { get; private set; }
        public string Accept { get; private set; }
        public string RequestBody { get; private set; }

        public HttpClient CreateClient(string name) => new(new SseHandler(this));

        private sealed class SseHandler(SseHttpClientFactory fixture) : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
            {
                fixture.Method = request.Method;
                fixture.RequestUri = request.RequestUri;
                fixture.Authorization = request.Headers.Authorization?.ToString();
                fixture.Accept = request.Headers.Accept.ToString();
                fixture.RequestBody = await request.Content.ReadAsStringAsync(cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        fixture.Body ?? fixture.ResponseBody,
                        Encoding.UTF8, fixture.Mime)
                };
            }
        }
    }
}
