using System.Net;
using System.Text;
using System.Text.Json;

using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Serialization;
using ConduitLLM.Core.Services.Strategies;
using ConduitLLM.Core.Utilities;
using ConduitLLM.Providers.MiniMax;

using Microsoft.Extensions.Logging.Abstractions;

namespace ConduitLLM.SerializationTests;

public sealed class MiniMaxMediaSerializationTests
{
    [Theory]
    [InlineData("urls", false)]
    [InlineData("urls", true)]
    [InlineData("base64", true)]
    [InlineData("images", true)]
    public async Task ImageGeneration_UsesGeneratedHttpContracts(string responseShape, bool base64)
    {
        using var handler = new MediaHandler(responseShape);
        var response = await CreateClient(handler).CreateImageAsync(new ImageGenerationRequest
        {
            Model = "image-01", Prompt = "fixture image", Size = "1024x1024", N = 1,
            ResponseFormat = base64 ? "b64_json" : "url"
        });

        var image = Assert.Single(response.Data);
        Assert.Equal(base64 ? "AQID" : null, image.B64Json);
        Assert.Equal(base64 ? null : "https://cdn.invalid/image.png", image.Url);
        using var document = JsonDocument.Parse(handler.SubmittedBody!);
        var submitted = document.RootElement;
        Assert.Equal("image-01", submitted.GetProperty("model").GetString());
        Assert.Equal("fixture image", submitted.GetProperty("prompt").GetString());
        Assert.Equal("1:1", submitted.GetProperty("aspect_ratio").GetString());
        Assert.Equal("url", submitted.GetProperty("response_format").GetString());
        Assert.Equal(1, submitted.GetProperty("n").GetInt32());
        Assert.True(submitted.GetProperty("prompt_optimizer").GetBoolean());
        Assert.Equal(base64 && responseShape == "urls" ? 2 : 1, handler.Requests.Count);
    }

    [Theory]
    [InlineData("https://10.0.0.1/result.png")]
    [InlineData("https://[::1]/result.png")]
    [InlineData("http://cdn.invalid/result.png")]
    [InlineData("https://cdn.invalid:8443/result.png")]
    [InlineData("https://fixture@cdn.invalid/result.png")]
    [InlineData("http://127.0.0.1:57375/result.png")]
    public async Task ImageGeneration_RejectsDisallowedMediaUrlBeforeDownload(string url)
    {
        using var handler = new MediaHandler("urls", url);
        await Assert.ThrowsAsync<LLMCommunicationException>(() => CreateClient(handler, "http://127.0.0.1:57374")
            .CreateImageAsync(new ImageGenerationRequest
            {
                Model = "image-01", Prompt = "fixture", ResponseFormat = "b64_json"
            }));
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData("url")]
    [InlineData("b64_json")]
    public async Task ImageGeneration_DeferredDeliveryPreservesCountAndOperationWithoutFetchingUntrustedMedia(
        string format)
    {
        using var handler = new MediaHandler("mixed");
        var operations = new List<MediaProviderOperation>();
        using var scope = new MediaProviderOperationScope((operation, _) =>
        {
            operations.Add(operation);
            return Task.CompletedTask;
        });

        var response = await CreateClient(handler).CreateImageAsync(new ImageGenerationRequest
        {
            Model = "image-01", Prompt = "fixture", N = 3, ResponseFormat = format, DeferImageDelivery = true
        });

        Assert.Single(handler.Requests);
        Assert.Empty(operations); // Synchronous completion is handed to the worker, not recorded as a pending poll.
        var operation = Assert.IsType<MediaProviderOperation>(response.CompletedOperation);
        Assert.Equal("image_01-fixture", operation.OperationId);
        Assert.Equal(1, operation.ProviderId);
        Assert.Equal(1, operation.CredentialId);
        Assert.DoesNotContain("image_01-fixture", JsonSerializer.Serialize(response, ConduitLLM.Gateway.Serialization.GatewayHttpJsonContext.Default.ImageGenerationResponse));
        Assert.Equal(2, response.Data.Count);
        Assert.Equal("https://cdn.invalid/image.png", response.Data[0].Url);
        Assert.Null(response.Data[0].B64Json);
        Assert.Null(response.Data[1].Url);
        Assert.Null(response.Data[1].B64Json);
        var error = Assert.Throws<MediaDeliveryException>(response.ThrowIfUndeliverable);
        Assert.DoesNotContain("private-fixture", error.ToString());
    }

    [Fact]
    public async Task ImageGeneration_DeferredDeliveryRejectsUrlAsOperationIdAndLeavesValidMediaForStorage()
    {
        using var handler = new MediaHandler("unsafe-id");
        var operations = new List<MediaProviderOperation>();
        using var scope = new MediaProviderOperationScope((operation, _) =>
        {
            operations.Add(operation);
            return Task.CompletedTask;
        });
        var response = await CreateClient(handler).CreateImageAsync(new ImageGenerationRequest
        {
            Model = "image-01", Prompt = "fixture", ResponseFormat = "b64_json", DeferImageDelivery = true
        });

        Assert.Empty(operations);
        Assert.Null(Assert.IsType<MediaProviderOperation>(response.CompletedOperation).OperationId);
        Assert.Single(handler.Requests);
        Assert.Equal("https://cdn.invalid/image.png", Assert.Single(response.Data).Url);
        response.ThrowIfUndeliverable();
    }

    [Fact]
    public void ImageGeneration_DeferredDeliveryIsNotAWireOption()
    {
        var contract = CoreHttpJsonContext.Default.ImageGenerationRequest;
        var request = JsonSerializer.Deserialize("""{"prompt":"fixture","defer_image_delivery":true}""", contract)!;
        Assert.False(request.DeferImageDelivery);
        var internalRequest = new ImageGenerationRequest { Prompt = "fixture", DeferImageDelivery = true };
        Assert.DoesNotContain("defer", JsonSerializer.Serialize(internalRequest, contract), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ImageGeneration_LoopbackFixtureCanServeItsOwnMedia()
    {
        using var handler = new MediaHandler("urls", "http://127.0.0.1:57374/result.png");
        var response = await CreateClient(handler, "http://127.0.0.1:57374").CreateImageAsync(
            new ImageGenerationRequest { Model = "image-01", Prompt = "fixture", ResponseFormat = "b64_json" });
        Assert.Equal("AQID", Assert.Single(response.Data).B64Json);
        Assert.Equal("ImageDownload", handler.ClientNames.Last());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VideoGeneration_SubmitsAndPollsThroughGeneratedHttpContracts(bool base64)
    {
        using var extension = JsonDocument.Parse("""{"strength":0.5,"enabled":false}""");
        using var handler = new MediaHandler("video");
        var response = await CreateClient(handler).CreateVideoAsync(new VideoGenerationRequest
        {
            Model = "T2V-01", Prompt = "fixture video", Duration = 6, Size = "1280x720",
            ResponseFormat = base64 ? "b64_json" : "url",
            ExtensionData = new() { ["camera"] = extension.RootElement.Clone() }
        });

        var video = Assert.Single(response.Data);
        Assert.Equal(base64 ? "AQID" : null, video.B64Json);
        Assert.Equal(base64 ? null : "https://cdn.invalid/video.mp4", video.Url);
        Assert.Equal(640, video.Metadata!.Width);
        Assert.Equal(480, video.Metadata.Height);
        Assert.Equal(6, response.Usage!.TotalDurationSeconds);
        Assert.Null(response.Usage.EstimatedCost);
        Assert.Equal(base64 ? 4 : 3, handler.Requests.Count);
        Assert.Equal("/v1/query/video_generation?task_id=task-fixture", handler.Requests[1].PathAndQuery);
        Assert.Equal("/v1/files/retrieve?file_id=file-fixture", handler.Requests[2].PathAndQuery);
        using var document = JsonDocument.Parse(handler.SubmittedBody!);
        var submitted = document.RootElement;
        Assert.Equal("T2V-01", submitted.GetProperty("model").GetString());
        Assert.Equal("fixture video", submitted.GetProperty("prompt").GetString());
        Assert.Equal(6, submitted.GetProperty("duration").GetInt32());
        Assert.False(submitted.TryGetProperty("video_length", out _));
        Assert.Equal("720P", submitted.GetProperty("resolution").GetString());
        Assert.Equal(0.5, submitted.GetProperty("camera").GetProperty("strength").GetDouble());
        Assert.False(submitted.GetProperty("camera").GetProperty("enabled").GetBoolean());
    }

    [Theory]
    [InlineData("T2V-01-Director", null, null, "720P", 6)]
    [InlineData("MiniMax-Hailuo-02", "768p", 10, "768P", 10)]
    [InlineData("MiniMax-Hailuo-2.3", "1920x1080", 6, "1080P", 6)]
    public async Task VideoGeneration_UsesOnlySupportedTiers(
        string model, string? size, int? duration, string expectedResolution, int expectedDuration)
    {
        using var handler = new MediaHandler("video");
        var result = await CreateClient(handler).CreateVideoAsync(
            new VideoGenerationRequest { Model = model, Size = size, Duration = duration, Prompt = "fixture" });
        using var document = JsonDocument.Parse(handler.SubmittedBody!);
        Assert.Equal(expectedDuration, document.RootElement.GetProperty("duration").GetInt32());
        Assert.Equal(expectedResolution, document.RootElement.GetProperty("resolution").GetString());
        Assert.Equal(expectedDuration, result.Usage!.TotalDurationSeconds);
    }

    [Theory]
    [InlineData("video-01", "1280x720", 6)]
    [InlineData("T2V-01", "1280x720", 10)]
    [InlineData("T2V-01", "768P", 6)]
    [InlineData("T2V-01", "512x512", 6)]
    [InlineData("MiniMax-Hailuo-2.3", "1920x1080", 10)]
    [InlineData("MiniMax-Hailuo-02", "768P", 5)]
    public async Task VideoGeneration_RejectsIncompatibleTierBeforeSubmission(string model, string size, int duration)
    {
        using var handler = new MediaHandler("video");
        await Assert.ThrowsAsync<ArgumentException>(() => CreateClient(handler).CreateVideoAsync(
            new VideoGenerationRequest { Model = model, Size = size, Duration = duration, Prompt = "fixture" }));
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("resolution")]
    [InlineData("duration")]
    [InlineData("video_length")]
    [InlineData("MODEL")]
    public async Task VideoGeneration_RejectsConflictingExtensionFields(string field)
    {
        using var handler = new MediaHandler("video");
        using var extension = JsonDocument.Parse("10");
        await Assert.ThrowsAsync<ArgumentException>(() => CreateClient(handler).CreateVideoAsync(
            new VideoGenerationRequest
            {
                Model = "T2V-01", Prompt = "fixture",
                ExtensionData = new() { [field] = extension.RootElement.Clone() }
            }));
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("video")]
    [InlineData("no-download")]
    [InlineData("private-download")]
    [InlineData("no-file-id")]
    public async Task VideoGeneration_DeferredDeliveryReturnsUsageBeforeFileLookup(string shape)
    {
        using var handler = new MediaHandler(shape);
        var request = new VideoGenerationRequest
        {
            Model = "T2V-01", Prompt = "fixture", ResponseFormat = "b64_json", DeferVideoDelivery = true
        };
        var response = await CreateClient(handler).CreateVideoAsync(request);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(6, response.Usage!.TotalDurationSeconds);
        var video = Assert.Single(response.Data);
        Assert.Equal(640, video.Metadata!.Width);
        Assert.Null(video.Url);
        Assert.Null(video.B64Json);
        var resolve = Assert.IsType<Func<CancellationToken, Task<string>>>(video.ResolveDownloadUrlAsync);
        var contract = CoreHttpJsonContext.Default;
        Assert.DoesNotContain("defer", JsonSerializer.Serialize(request, contract.VideoGenerationRequest), StringComparison.OrdinalIgnoreCase);
        var json = JsonSerializer.Serialize(response, contract.VideoGenerationResponse);
        Assert.DoesNotContain("file-fixture", json);
        Assert.DoesNotContain("resolve", json, StringComparison.OrdinalIgnoreCase);

        if (shape == "video")
        {
            Assert.Equal("https://cdn.invalid/video.mp4", await resolve(CancellationToken.None));
        }
        else
        {
            await Assert.ThrowsAsync<LLMCommunicationException>(() => resolve(CancellationToken.None));
        }
        Assert.Equal(shape == "no-file-id" ? 2 : 3, handler.Requests.Count);
        Assert.Null(video.Url);
    }

    [Fact]
    public async Task VideoGeneration_RejectsMissingDownloadUrl()
    {
        using var handler = new MediaHandler("no-download");
        await Assert.ThrowsAsync<LLMCommunicationException>(() => CreateClient(handler).CreateVideoAsync(
            new VideoGenerationRequest { Model = "T2V-01", Prompt = "fixture" }));
        Assert.Equal(3, handler.Requests.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MediaProviderError_PreservesCommunicationError(bool video)
    {
        using var handler = new MediaHandler("error");
        var client = CreateClient(handler);
        var error = video
            ? await Assert.ThrowsAsync<LLMCommunicationException>(() => client.CreateVideoAsync(
                new VideoGenerationRequest { Model = "T2V-01", Prompt = "fixture" }))
            : await Assert.ThrowsAsync<LLMCommunicationException>(() => client.CreateImageAsync(
                new ImageGenerationRequest { Model = "image-01", Prompt = "fixture" }));
        Assert.Contains("fixture rejection", error.Message);
        Assert.Single(handler.Requests);
    }

    private static MiniMaxClient CreateClient(MediaHandler handler, string origin = "https://provider.invalid") => new(
        new Provider { Id = 1, ProviderName = "fixture", ProviderType = ProviderType.MiniMax, BaseUrl = origin },
        new ProviderKeyCredential { Id = 1, ProviderId = 1, ApiKey = "fixture-key" },
        "fixture-model", NullLogger<MiniMaxClient>.Instance, new ClientFactory(handler));

    private sealed class ClientFactory(MediaHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            handler.ClientNames.Add(name);
            return new HttpClient(handler, disposeHandler: false);
        }
    }

    private sealed class MediaHandler(string shape, string imageUrl = "https://cdn.invalid/image.png") : HttpMessageHandler
    {
        public List<string> ClientNames { get; } = [];
        public string? SubmittedBody { get; private set; }
        public List<Uri> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            if (request.RequestUri!.Host == "cdn.invalid" || request.RequestUri.AbsolutePath == "/result.png")
            {
                Assert.Null(request.Headers.Authorization);
                if (!request.RequestUri.IsLoopback)
                    Assert.Equal(MediaRecoveryDestination.ClientName, ClientNames.Last());
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) };
            }
            Assert.True(request.RequestUri.Host == "provider.invalid" || request.RequestUri.IsLoopback);
            Assert.Equal("Bearer fixture-key", request.Headers.Authorization?.ToString());
            string json;
            if (request.Method == HttpMethod.Post)
            {
                SubmittedBody = await request.Content!.ReadAsStringAsync(cancellationToken);
                json = shape switch
                {
                    "urls" => $$$"""{"data":{"image_urls":["{{{imageUrl}}}"]},"base_resp":{"status_code":0}}""",
                    "mixed" => """
                        {"id":"image_01-fixture","data":{"image_urls":[
                            "https://cdn.invalid/image.png","https://10.0.0.1/bad?token=private-fixture"
                        ]},"base_resp":{"status_code":0}}
                        """,
                    "unsafe-id" => """
                        {"id":"https://cdn.invalid/media?token=private-fixture",
                         "data":{"image_urls":["https://cdn.invalid/image.png"]},"base_resp":{"status_code":0}}
                        """,
                    "base64" => """{"data":{"image_base64":["AQID"]},"base_resp":{"status_code":0}}""",
                    "images" => """{"data":{"images":[{"b64":"AQID"}]},"base_resp":{"status_code":0}}""",
                    "video" or "no-download" or "private-download" or "no-file-id" => """{"task_id":"task-fixture","base_resp":{"status_code":0}}""",
                    "error" => """{"base_resp":{"status_code":1004,"status_msg":"fixture rejection"}}""",
                    _ => throw new InvalidOperationException("Unexpected fixture shape")
                };
            }
            else if (request.RequestUri.AbsolutePath == "/v1/query/video_generation")
                json = shape == "no-file-id"
                    ? """{"status":"Success","video_width":640,"video_height":480,"base_resp":{"status_code":0}}"""
                    : """{"status":"Success","file_id":"file-fixture","video_width":640,"video_height":480,"base_resp":{"status_code":0}}""";
            else if (request.RequestUri.AbsolutePath == "/v1/files/retrieve")
                json = shape switch
                {
                    "no-download" => """{"file":{},"base_resp":{"status_code":0}}""",
                    "private-download" => """{"file":{"download_url":"https://10.0.0.1/clip.mp4"},"base_resp":{"status_code":0}}""",
                    _ => """{"file":{"download_url":"https://cdn.invalid/video.mp4"},"base_resp":{"status_code":0}}"""
                };
            else throw new InvalidOperationException($"Unexpected fixture request: {request.RequestUri}");
            return new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }
}
