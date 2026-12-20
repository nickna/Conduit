using System.Net;
using System.Text;
using System.Text.Json;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Providers;
using ConduitLLM.Providers.OpenAI;
using Microsoft.Extensions.Logging.Abstractions;

namespace ConduitLLM.Tests.Providers;

[Trait("Category", "Unit")]
[Trait("Component", "Providers")]
public sealed class OpenAIImageStreamingTests
{
    private const string Preview = "event: image_generation.partial_image\r\n" +
        "data: {\"type\":\"image_generation.partial_image\",\r\ndata: \"partial_image_index\":0,\"b64_json\":\"AQID\"}\r\n\r\n";
    private const string Complete = """
        data: {"type":"image_generation.completed","b64_json":"BAUG","created_at":1700000000,"usage":{"input_tokens":3,"output_tokens":8,"total_tokens":11,"cost":0.05}}
        """ + "\n\n";

    [Theory]
    [InlineData(ProviderType.OpenAI)]
    [InlineData(ProviderType.Azure)]
    [InlineData(ProviderType.OpenAICompatible)]
    public async Task StreamsImagesAndKeepsProviderCostPrivate(ProviderType provider)
    {
        using var upstream = new Upstream(": keepalive\r\n\r\n" + Preview + Complete + "data: invalid\n\n");
        upstream.Response.Headers.Add("X-Generation-Id", "generation-1");
        var request = Request();
        request.Style = "natural";
        var frames = await ReadAsync(Client(upstream, provider), request);

        Assert.Equal(1, upstream.Calls);
        Assert.EndsWith("/images/generations", upstream.Endpoint.AbsolutePath);
        Assert.True(upstream.AcceptsEvents);
        Assert.Equal("gpt-image-1", upstream.Request.GetProperty("model").GetString());
        Assert.Equal("low", upstream.Request.GetProperty("quality").GetString());
        Assert.Equal("natural", upstream.Request.GetProperty("style").GetString());
        Assert.True(upstream.Request.GetProperty("stream").GetBoolean());
        Assert.Equal(1, upstream.Request.GetProperty("partial_images").GetInt32());
        Assert.False(upstream.Request.TryGetProperty("response_format", out _));

        Assert.Equal(2, frames.Count);
        Assert.Null(frames[0].CompletedImage);
        Assert.Null(frames[0].Usage);
        Assert.Equal(Preview.Replace("\r\n", "\n"), frames[0].Frame);
        Assert.Equal("BAUG", frames[1].CompletedImage);
        Assert.DoesNotContain("cost", frames[1].Frame);
        Assert.Contains("\"input_tokens\":3", frames[1].Frame);
        var usage = frames[1].Usage;
        Assert.Equal(1, usage.ImageCount);
        Assert.Equal(3, usage.PromptTokens);
        Assert.Equal(8, usage.CompletionTokens);
        Assert.Equal(11, usage.TotalTokens);
        Assert.Equal(0.05m, usage.ProviderReportedCostUsd);
        Assert.Equal("generation-1", usage.Metadata["generation_id"]);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => upstream.Response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData(Preview)]
    [InlineData(Preview + "data: [DONE]\n\n")]
    [InlineData("data: {\"type\":\"image_generation.completed\",\"b64_json\":\"AQID\"}\n")]
    [InlineData("data: invalid\n\n")]
    [InlineData("data: {\"type\":\"image_generation.completed\",\"b64_json\":\"%\"}\n\n")]
    [InlineData("data: {\"type\":\"image_generation.partial_image\",\"b64_json\":\"AQID\"}\n\n" + Complete)]
    [InlineData("event: image_generation.partial_image\n" + Complete)]
    [InlineData(Complete, "application/json")]
    public async Task InvalidOrTruncatedStreamsFail(string frames, string contentType = "text/event-stream")
    {
        using var upstream = new Upstream(frames, contentType);
        await Assert.ThrowsAsync<LLMCommunicationException>(() => ReadAsync(Client(upstream)));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => upstream.Response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task PreviewsDoNotCountAsImagesAndMissingUsageIsLeftForGatewayEstimation()
    {
        using var upstream = new Upstream(
            "data: {\"type\":\"image_generation.partial_image\",\"partial_image_index\":0,\"b64_json\":\"AQID\",\"usage\":{\"image_count\":1}}\n\n" +
            "data: {\"type\":\"image_generation.completed\",\"b64_json\":\"AQID\"}\n\n");
        var frames = await ReadAsync(Client(upstream));
        Assert.Null(frames[0].Usage.ImageCount);
        Assert.Null(frames[1].Usage);
    }

    [Fact]
    public async Task ExplicitErrorTerminatesStreamWithoutExposingPrivateInformation()
    {
        using var upstream = new Upstream(Preview +
            "event: error\ndata: {\"error\":{\"message\":\"private\"},\"usage\":{\"input_tokens\":2,\"image_count\":1}}\n\n" + Complete);
        var frames = await ReadAsync(Client(upstream));
        Assert.Equal(2, frames.Count);
        Assert.Contains("private", frames[1].ErrorData);
        Assert.DoesNotContain("private", frames[1].Frame);
        Assert.Null(frames[1].CompletedImage);
        Assert.Equal(2, frames[1].Usage.PromptTokens);
        Assert.Null(frames[1].Usage.ImageCount);
    }

    [Theory]
    [InlineData(400, "stream")]
    [InlineData(422, "partial_images")]
    public async Task TranslatesExplicitParameterRejections(int status, string parameter)
    {
        using var upstream = new Upstream($$$"""{"error":{"param":"{{{parameter}}}","message":"private"}}""", "application/json");
        upstream.Response.StatusCode = (HttpStatusCode)status;
        var error = await Assert.ThrowsAsync<InvalidRequestException>(() => ReadAsync(Client(upstream)));
        Assert.Equal(parameter, error.Param);
        Assert.Equal("unsupported_parameter", error.ErrorCode);
        Assert.DoesNotContain("private", error.Message);
    }

    [Theory]
    [InlineData(400, "not JSON")]
    [InlineData(422, """{"error":{"param":"size"}}""")]
    [InlineData(500, """{"error":{"param":"stream"}}""")]
    public async Task OtherFailuresRetainUpstreamStatus(int status, string body)
    {
        using var upstream = new Upstream(body, "application/json");
        upstream.Response.StatusCode = (HttpStatusCode)status;
        var error = await Assert.ThrowsAsync<LLMCommunicationException>(() => ReadAsync(Client(upstream)));
        Assert.Equal((HttpStatusCode)status, error.StatusCode);
        Assert.Equal(body, error.ResponseBody);
        Assert.DoesNotContain(body, error.Message);
    }

    [Fact]
    public async Task CancellationStopsBeforeBufferedCompletion()
    {
        using var upstream = new Upstream(Preview + Complete);
        using var cancellation = new CancellationTokenSource();
        await using var stream = Client(upstream).StreamImageGenerationAsync(Request()).GetAsyncEnumerator(cancellation.Token);
        Assert.True(await stream.MoveNextAsync());
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stream.MoveNextAsync().AsTask());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => upstream.Response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task UnsupportedOptionsAreRejectedBeforeSendingRequests()
    {
        using var upstream = new Upstream(Complete);
        var client = Assert.IsType<OpenAIClient>(Client(upstream));
        var request = Request();
        await Assert.ThrowsAsync<NotSupportedException>(() => client.CreateImageAsync(request));
        request.N = 2;
        await Assert.ThrowsAsync<NotSupportedException>(() => ReadAsync(client, request));
        request.N = 1;
        request.PartialImages = 4;
        await Assert.ThrowsAsync<NotSupportedException>(() => ReadAsync(client, request));
        request.PartialImages = 0;
        request.ResponseFormat = "url";
        await Assert.ThrowsAsync<NotSupportedException>(() => ReadAsync(client, request));
        Assert.Equal(0, upstream.Calls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public async Task OrdinaryRequestsStillUseJson(bool? stream)
    {
        using var upstream = new Upstream("""{"created":1700000000,"data":[{"b64_json":"BAUG"}]}""", "application/json");
        var client = Assert.IsType<OpenAIClient>(Client(upstream));
        var request = Request();
        request.Stream = stream;
        request.PartialImages = null;
        var result = await client.CreateImageAsync(request);
        Assert.Equal("BAUG", Assert.Single(result.Data).B64Json);
        Assert.Equal("b64_json", upstream.Request.GetProperty("response_format").GetString());
        Assert.Equal(stream.HasValue, upstream.Request.TryGetProperty("stream", out var option));
        if (stream.HasValue) Assert.False(option.GetBoolean());
        Assert.False(upstream.AcceptsEvents);
    }

    private static ImageGenerationRequest Request() => new()
    {
        Model = "gpt-image-1", Prompt = "test", Stream = true, Quality = "low", PartialImages = 1, ResponseFormat = "b64_json"
    };

    private static async Task<List<ImageGenerationStreamEvent>> ReadAsync(
        IStreamingImageGenerationClient client, ImageGenerationRequest? request = null)
    {
        var events = new List<ImageGenerationStreamEvent>();
        await foreach (var item in client.StreamImageGenerationAsync(request ?? Request())) events.Add(item);
        return events;
    }

    private static IStreamingImageGenerationClient Client(Upstream factory, ProviderType type = ProviderType.OpenAI)
    {
        var provider = new Provider { Id = 1, ProviderType = type, ProviderName = "test", BaseUrl = "https://test.invalid/v1" };
        var key = new ProviderKeyCredential { Id = 1, ProviderId = 1, ApiKey = "test", BaseUrl = provider.BaseUrl };
        return type == ProviderType.OpenAICompatible
            ? new OpenAICompatibleGenericClient(provider, key, "gpt-image-1", NullLogger<OpenAICompatibleGenericClient>.Instance, factory)
            : new OpenAIClient(provider, key, "gpt-image-1", NullLogger<OpenAIClient>.Instance, factory);
    }

    private sealed class Upstream(string body, string contentType = "text/event-stream") : HttpMessageHandler, IHttpClientFactory
    {
        public int Calls { get; private set; }
        public Uri Endpoint { get; private set; }
        public bool AcceptsEvents { get; private set; }
        public JsonElement Request { get; private set; }
        public HttpResponseMessage Response { get; } = new(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, contentType)
        };
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            Endpoint = request.RequestUri;
            AcceptsEvents = request.Headers.Accept.Any(h => h.MediaType == "text/event-stream");
            Request = JsonSerializer.Deserialize<JsonElement>(await request.Content.ReadAsStringAsync(token));
            return Response;
        }
    }
}
