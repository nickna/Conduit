using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ConduitLLM.Configuration.DTOs;
using Microsoft.AspNetCore.Http;
using Moq;
using static ConduitLLM.IntegrationTests.Tests.SmokeGatewayFixture;

namespace ConduitLLM.IntegrationTests.Tests;

[Collection("OpenAiSdkSmoke")]
[Trait("Component", "OpenAiSdkSmoke")]
public sealed class ImageGenerationStreamingTests(SmokeGatewayFixture gateway)
{
    private const string Path = "/v1/images/generations";
    private const string AsyncPath = "/v1/conduit/images/generations/async";
    private const string Model = "image-stream-model";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    [Fact]
    public async Task Delivers_preview_before_provider_can_finish_and_accounts_for_one_image()
    {
        var trackedBefore = gateway.Counters["media.tracked"];
        var previewRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var logged = new TaskCompletionSource<LogRequestDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock.Get(gateway.RequestLogs)
            .Setup(service => service.LogRequestAsync(It.Is<LogRequestDto>(row => row.ModelName == Model)))
            .Returns((LogRequestDto row) =>
            {
                logged.TrySetResult(row);
                return Task.CompletedTask;
            });
        gateway.GenerateImage = async context =>
        {
            await WritePartialImageAsync(context);
            await previewRead.Task.WaitAsync(context.RequestAborted);
            await WriteCompletedImageAsync(context);
        };

        using var deadline = new CancellationTokenSource(Timeout);
        using var request = StreamingRequest();
        try
        {
            using var response = await gateway.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(deadline.Token));
            var preview = await ReadEventAsync(reader, deadline.Token);
            Assert.Equal("image_generation.partial_image", preview.GetProperty("type").GetString());
            Assert.Equal(0, preview.GetProperty("partial_image_index").GetInt32());
            Assert.Equal(PreviewBase64, preview.GetProperty("b64_json").GetString());
            Assert.Equal(trackedBefore, gateway.Counters["media.tracked"]);

            previewRead.SetResult();
            var completed = await ReadEventAsync(reader, deadline.Token);
            Assert.Equal("image_generation.completed", completed.GetProperty("type").GetString());
            Assert.Equal(PngBase64, completed.GetProperty("b64_json").GetString());
            Assert.Equal(1700000001, completed.GetProperty("created_at").GetInt32());
            var usage = completed.GetProperty("usage");
            Assert.Equal(7, usage.GetProperty("total_tokens").GetInt32());
            Assert.Equal(2, usage.GetProperty("input_tokens_details").GetProperty("text_tokens").GetInt32());
            Assert.False(usage.TryGetProperty("cost", out _));
            Assert.Null(await reader.ReadLineAsync(deadline.Token));

            var row = await logged.Task.WaitAsync(deadline.Token);
            Assert.Equal("image", row.RequestType);
            Assert.Equal(1, row.Metadata!["imageCount"].GetInt32());
            Assert.Equal(2, row.InputTokens);
            Assert.Equal(5, row.OutputTokens);
            Assert.Equal(trackedBefore + 1, gateway.Counters["media.tracked"]);
        }
        finally
        {
            previewRead.TrySetResult();
        }
    }

    [Theory]
    [InlineData(Path, "image-model", """{"stream":true}""", "stream")]
    [InlineData(Path, Model, """{"partial_images":1}""", "partial_images")]
    [InlineData(Path, Model, """{"stream":false,"partial_images":1}""", "partial_images")]
    [InlineData(Path, Model, """{"stream":true,"partial_images":-1}""", "partial_images")]
    [InlineData(Path, Model, """{"stream":true,"partial_images":4}""", "partial_images")]
    [InlineData(Path, Model, """{"stream":true,"n":2}""", "n")]
    [InlineData(Path, Model, """{"stream":true,"response_format":"url"}""", "response_format")]
    [InlineData(AsyncPath, Model, """{"stream":true}""", "stream")]
    [InlineData(AsyncPath, Model, """{"partial_images":1}""", "partial_images")]
    public async Task Rejects_unsupported_options_before_dispatch(string path, string model, string options, string parameter)
    {
        var calls = 0;
        var bufferedCalls = gateway.Counters["images"];
        gateway.GenerateImage = _ =>
        {
            Interlocked.Increment(ref calls);
            return Task.CompletedTask;
        };
        var body = JsonSerializer.Deserialize<Dictionary<string, object>>(options)!;
        body["prompt"] = "A small blue square";
        body["model"] = model;
        using var deadline = new CancellationTokenSource(Timeout);
        using var response = await gateway.Client.PostAsJsonAsync(path, body, deadline.Token);
        Assert.Equal(0, calls);
        Assert.Equal(bufferedCalls, gateway.Counters["images"]);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = (await response.Content.ReadFromJsonAsync<JsonElement>(deadline.Token)).GetProperty("error");
        Assert.Equal("invalid_request_error", error.GetProperty("type").GetString());
        Assert.Equal(parameter, error.GetProperty("param").GetString());
        Assert.False(string.IsNullOrWhiteSpace(error.GetProperty("message").GetString()));
    }

    [Fact]
    public async Task Zero_previews_allows_a_completion_only_stream()
    {
        gateway.GenerateImage = async context =>
        {
            var upstream = await context.Request.ReadFromJsonAsync<JsonElement>(context.RequestAborted);
            Assert.True(upstream.GetProperty("stream").GetBoolean());
            Assert.Equal(0, upstream.GetProperty("partial_images").GetInt32());
            context.Response.ContentType = "text/event-stream";
            await WriteCompletedImageAsync(context);
        };
        using var deadline = new CancellationTokenSource(Timeout);
        using var request = StreamingRequest(partialImages: 0);
        using var response = await gateway.Client.SendAsync(request, deadline.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(deadline.Token));
        Assert.Equal("image_generation.completed", (await ReadEventAsync(reader, deadline.Token)).GetProperty("type").GetString());
        Assert.Null(await reader.ReadLineAsync(deadline.Token));
    }

    [Theory]
    [InlineData(400, "stream", HttpStatusCode.BadRequest)]
    [InlineData(422, "partial_images", HttpStatusCode.BadRequest)]
    [InlineData(200, null, HttpStatusCode.BadGateway)]
    public async Task Upstream_rejection_or_unexpected_JSON_does_not_start_a_stream(
        int upstreamStatus, string? parameter, HttpStatusCode expectedStatus)
    {
        gateway.GenerateImage = async context =>
        {
            context.Response.StatusCode = upstreamStatus;
            if (upstreamStatus == 200)
                await context.Response.WriteAsJsonAsync(new { created = 1, data = new[] { new { b64_json = PngBase64 } } },
                    context.RequestAborted);
            else
                await context.Response.WriteAsJsonAsync(new { error = new { message = "private upstream diagnostic", param = parameter } },
                    context.RequestAborted);
        };
        using var deadline = new CancellationTokenSource(Timeout);
        using var request = StreamingRequest();
        using var response = await gateway.Client.SendAsync(request, deadline.Token);
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var error = (await response.Content.ReadFromJsonAsync<JsonElement>(deadline.Token)).GetProperty("error");
        Assert.DoesNotContain("private upstream diagnostic", error.GetRawText());
        if (parameter is not null)
        {
            Assert.Equal("invalid_request_error", error.GetProperty("type").GetString());
            Assert.Equal(parameter, error.GetProperty("param").GetString());
        }
        else
        {
            Assert.Equal("stream", error.GetProperty("param").GetString());
            Assert.Contains("did not return an image stream", error.GetProperty("message").GetString());
            Assert.Equal("false", Assert.Single(response.Headers.GetValues("x-should-retry")));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Missing_completion_or_provider_error_after_preview_ends_with_a_safe_error(bool sendsErrorEvent)
    {
        gateway.GenerateImage = async context =>
        {
            await WritePartialImageAsync(context);
            if (sendsErrorEvent)
                await context.Response.WriteAsync("event: error\ndata: {\"error\":{\"message\":\"private upstream diagnostic\"}}\n\n",
                    context.RequestAborted);
        };

        using var deadline = new CancellationTokenSource(Timeout);
        using var request = StreamingRequest();
        using var response = await gateway.Client.SendAsync(request, deadline.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(deadline.Token));
        Assert.Equal("image_generation.partial_image", (await ReadEventAsync(reader, deadline.Token)).GetProperty("type").GetString());
        var error = (await ReadEventAsync(reader, deadline.Token)).GetProperty("error");
        Assert.Equal("server_error", error.GetProperty("type").GetString());
        Assert.Equal("provider_response_error", error.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(error.GetProperty("message").GetString()));
        Assert.DoesNotContain("private upstream diagnostic", error.GetRawText());
        Assert.Null(await reader.ReadLineAsync(deadline.Token));
    }

    [Fact]
    public async Task Disconnect_after_preview_aborts_upstream_generation()
    {
        var aborted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        gateway.GenerateImage = async context =>
        {
            await WritePartialImageAsync(context);
            using var registration = context.RequestAborted.Register(() => aborted.TrySetResult());
            await aborted.Task.WaitAsync(Timeout + Timeout);
        };

        using var deadline = new CancellationTokenSource(Timeout);
        using var request = StreamingRequest();
        using (var client = new HttpClient(new SocketsHttpHandler { MaxResponseDrainSize = 0 }) { BaseAddress = gateway.Client.BaseAddress })
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(deadline.Token));
            Assert.Equal("image_generation.partial_image", (await ReadEventAsync(reader, deadline.Token)).GetProperty("type").GetString());
        }
        await aborted.Task.WaitAsync(deadline.Token);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Omitted_or_false_stream_returns_an_ordinary_JSON_image(bool includeFlag)
    {
        gateway.GenerateImage = async context =>
        {
            var request = await context.Request.ReadFromJsonAsync<JsonElement>(context.RequestAborted);
            Assert.Equal("gpt-image-1", request.GetProperty("model").GetString());
            Assert.False(request.TryGetProperty("stream", out var stream) && stream.GetBoolean());
            await context.Response.WriteAsJsonAsync(new { created = 1, data = new[] { new { b64_json = PngBase64 } } },
                context.RequestAborted);
        };
        var body = new Dictionary<string, object>
        {
            ["model"] = Model, ["prompt"] = "A small blue square", ["response_format"] = "b64_json"
        };
        if (includeFlag) body["stream"] = false;
        using var deadline = new CancellationTokenSource(Timeout);
        using var response = await gateway.Client.PostAsJsonAsync(Path, body, deadline.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var image = await response.Content.ReadFromJsonAsync<JsonElement>(deadline.Token);
        Assert.Equal(1, image.GetProperty("created").GetInt32());
        Assert.Equal(PngBase64, Assert.Single(image.GetProperty("data").EnumerateArray()).GetProperty("b64_json").GetString());
    }

    private static HttpRequestMessage StreamingRequest(int partialImages = 1) => new(HttpMethod.Post, Path)
    {
        Content = JsonContent.Create(new { model = Model, prompt = "A small blue square", stream = true, partial_images = partialImages }),
        Headers = { Authorization = new AuthenticationHeaderValue("Bearer", "smoke-key") }
    };
}
