using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ConduitLLM.Configuration.DTOs;
using Microsoft.AspNetCore.Http;
using Moq;

namespace ConduitLLM.IntegrationTests.Tests;

[Collection("OpenAiSdkSmoke")]
[Trait("Component", "OpenAiSdkSmoke")]
public sealed class AudioTranscriptionStreamingTests(SmokeGatewayFixture gateway)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    [Fact]
    public async Task Delivers_delta_before_provider_can_send_done()
    {
        var deltaRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var logged = new TaskCompletionSource<LogRequestDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        Mock.Get(gateway.RequestLogs)
            .Setup(service => service.LogRequestAsync(It.Is<LogRequestDto>(row => row.ModelName == "transcription-model")))
            .Returns((LogRequestDto row) =>
            {
                logged.TrySetResult(row);
                return Task.CompletedTask;
            });
        gateway.Transcribe = async context =>
        {
            await SmokeGatewayFixture.WriteDeltaAsync(context);
            await deltaRead.Task.WaitAsync(context.RequestAborted);
            await SmokeGatewayFixture.WriteDoneAsync(context);
        };

        using var deadline = new CancellationTokenSource(Timeout);
        using var request = CreateStreamingRequest();
        try
        {
            using var response = await gateway.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(deadline.Token));
            var delta = await ReadEventAsync(reader, deadline.Token);
            Assert.Equal("transcript.text.delta", delta.GetProperty("type").GetString());
            Assert.Equal("hello", delta.GetProperty("delta").GetString());

            deltaRead.SetResult();
            var done = await ReadEventAsync(reader, deadline.Token);
            Assert.Equal("transcript.text.done", done.GetProperty("type").GetString());
            Assert.Equal("hello", done.GetProperty("text").GetString());
            Assert.Equal(3, done.GetProperty("usage").GetProperty("total_tokens").GetInt32());
            Assert.Null(await reader.ReadLineAsync(deadline.Token));

            var billingRow = await logged.Task.WaitAsync(deadline.Token);
            Assert.Equal(2, billingRow.InputTokens);
            Assert.Equal(1, billingRow.OutputTokens);
            Assert.Equal("transcription", billingRow.RequestType);
            Assert.Equal("transcription", billingRow.Metadata!["type"].GetString());
        }
        finally
        {
            // Release the upstream even if an assertion fails before acknowledging the delta.
            deltaRead.TrySetResult();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Upstream_failure_after_a_delta_sends_an_OpenAI_error_and_no_done(bool sendsErrorEvent)
    {
        gateway.Transcribe = async context =>
        {
            await SmokeGatewayFixture.WriteDeltaAsync(context);
            if (sendsErrorEvent)
                await context.Response.WriteAsync("event: error\ndata: {\"error\":{\"message\":\"upstream diagnostic\"}}\n\n",
                    context.RequestAborted);
        };
        using var deadline = new CancellationTokenSource(Timeout);
        using var request = CreateStreamingRequest();
        using var response = await gateway.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(deadline.Token));
        var delta = await ReadEventAsync(reader, deadline.Token);
        Assert.Equal("transcript.text.delta", delta.GetProperty("type").GetString());
        var error = (await ReadEventAsync(reader, deadline.Token)).GetProperty("error");
        Assert.Equal("server_error", error.GetProperty("type").GetString());
        Assert.Equal("provider_response_error", error.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(error.GetProperty("message").GetString()));
        Assert.DoesNotContain("upstream diagnostic", error.GetRawText());
        Assert.Null(await reader.ReadLineAsync(deadline.Token));
    }

    [Fact]
    public async Task Disconnecting_after_first_delta_cancels_upstream_request()
    {
        var aborted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        gateway.Transcribe = async context =>
        {
            await SmokeGatewayFixture.WriteDeltaAsync(context);
            using var registration = context.RequestAborted.Register(() => aborted.TrySetResult());
            await aborted.Task.WaitAsync(Timeout + Timeout);
        };

        using var deadline = new CancellationTokenSource(Timeout);
        using var request = CreateStreamingRequest();
        // Closing an unfinished HTTP/1 response must close the socket immediately, without draining it.
        using (var client = new HttpClient(new SocketsHttpHandler { MaxResponseDrainSize = 0 }) { BaseAddress = gateway.Client.BaseAddress })
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(deadline.Token));
            var delta = await ReadEventAsync(reader, deadline.Token);
            Assert.Equal("transcript.text.delta", delta.GetProperty("type").GetString());
        }
        await aborted.Task.WaitAsync(deadline.Token);
    }

    [Theory]
    [InlineData(400, HttpStatusCode.BadRequest)]
    [InlineData(200, HttpStatusCode.BadGateway)]
    public async Task Upstream_errors_and_unexpected_JSON_do_not_start_an_event_stream(int upstreamStatus, HttpStatusCode expectedStatus)
    {
        gateway.Transcribe = async context =>
        {
            context.Response.StatusCode = upstreamStatus;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(upstreamStatus == 200
                ? """{"text":"unexpected buffered response"}"""
                : """{"error":{"message":"invalid audio","type":"invalid_request_error"}}""");
        };
        using var deadline = new CancellationTokenSource(Timeout);
        using var request = CreateStreamingRequest();
        using var response = await gateway.Client.SendAsync(request, deadline.Token);
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(deadline.Token));
        Assert.False(string.IsNullOrWhiteSpace(body.RootElement.GetProperty("error").GetProperty("message").GetString()));
    }

    [Fact]
    public async Task Whisper_alias_with_stream_flag_still_returns_buffered_transcription()
    {
        gateway.Transcribe = async context =>
        {
            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            Assert.Equal("whisper-1", form["model"].ToString());
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync("""{"text":"buffered transcript"}""");
        };
        using var deadline = new CancellationTokenSource(Timeout);
        using var request = CreateStreamingRequest("whisper-alias");
        using var response = await gateway.Client.SendAsync(request, deadline.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(deadline.Token));
        Assert.Equal("buffered transcript", body.RootElement.GetProperty("text").GetString());
    }

    private static HttpRequestMessage CreateStreamingRequest(string model = "transcription-model")
    {
        var audio = new ByteArrayContent("RIFF"u8.ToArray());
        audio.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        var request = new HttpRequestMessage(HttpMethod.Post, "/v1/audio/transcriptions")
        {
            Content = new MultipartFormDataContent
            {
                { audio, "file", "sample.wav" },
                { new StringContent(model), "model" },
                { new StringContent("true"), "stream" }
            }
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "smoke-key");
        return request;
    }

    private static async Task<JsonElement> ReadEventAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        string? data = null;
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (line.Length == 0 && data is not null)
            {
                using var document = JsonDocument.Parse(data);
                return document.RootElement.Clone();
            }
            if (line.StartsWith("data:", StringComparison.Ordinal))
                data = line[5..];
        }
        throw new EndOfStreamException("The transcription stream ended before a complete SSE event arrived.");
    }
}
