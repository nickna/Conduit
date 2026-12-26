using System.Net;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Messaging;
using MediaGenerationCompleted = ConduitLLM.Core.Events.MediaGenerationCompleted;
using ConduitLLM.Core.Utilities;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Services.Strategies;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace ConduitLLM.Tests.Core.Services;

public sealed class UrlMediaProcessorTests
{
    private const string PrivateUrl = "http://local-media-models:8000/output/test.png";
    private readonly Mock<IMediaStorageService> _storage = new();

    private async Task<ProcessedMediaItem> Process(string url, HttpStatusCode status = HttpStatusCode.OK)
    {
        using var response = new HttpResponseMessage(status) { Content = new ByteArrayContent([1, 2]) };
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient("ImageDownload")).Returns(() => new HttpClient(new Download(response)));
        var processor = new UrlMediaProcessor(factory.Object, _storage.Object, Mock.Of<IEventBus>(),
            NullLogger<UrlMediaProcessor>.Instance);
        return await processor.ProcessAsync(new ImageData { Url = url },
            new MediaProcessingContext { MediaType = MediaType.Image }, CancellationToken.None);
    }

    [Theory]
    [InlineData(PrivateUrl)]
    [InlineData("http://10.0.0.2/result.png")]
    public async Task DownloadFailure_DoesNotReturnInternalLinks(string url)
    {
        await Assert.ThrowsAsync<MediaDeliveryException>(() => Process(url, HttpStatusCode.NotFound));
    }

    [Fact]
    public async Task DownloadFailure_PreservesPublicProviderFallback()
    {
        const string url = "https://cdn.example.com/test.png";
        Assert.Equal(url, (await Process(url, HttpStatusCode.NotFound)).Url);
    }

    [Fact]
    public async Task StorageFailure_DoesNotReturnWorkerUrl()
    {
        _storage.Setup(s => s.StoreAsync(It.IsAny<Stream>(), It.IsAny<MediaMetadata>(), null))
            .ThrowsAsync(new IOException());
        await Assert.ThrowsAsync<MediaDeliveryException>(() => Process(PrivateUrl));
    }

    [Fact]
    public async Task StoredResult_DoesNotExposeInternalStorageService()
    {
        _storage.Setup(s => s.StoreAsync(It.IsAny<Stream>(), It.IsAny<MediaMetadata>(), null))
            .ReturnsAsync(new MediaStorageResult { Url = "http://local-storage:9000/test.png", StorageKey = "test.png" });
        await Assert.ThrowsAsync<MediaDeliveryException>(() => Process(PrivateUrl));
    }

    [Fact]
    public async Task StoredResult_ExposesOnlyBrowserUrl()
    {
        const string link = "http://127.0.0.1:19000/images/test.png";
        _storage.Setup(s => s.StoreAsync(It.IsAny<Stream>(), It.IsAny<MediaMetadata>(), null))
            .ReturnsAsync(new MediaStorageResult { Url = link, StorageKey = "test.png" });
        var result = await Process(PrivateUrl);
        Assert.Equal(link, result.Url);
        Assert.DoesNotContain("originalUrl", result.Metadata.Keys);
    }

    private static MediaProcessingContext MiniMaxContext() => new()
    {
        MediaType = MediaType.Image,
        ModelInfo = new GenerationModelInfo
        {
            Provider = new() { ProviderType = ProviderType.MiniMax, BaseUrl = "https://api.minimax.io" }
        }
    };

    [Fact]
    public async Task MiniMax_StoresOnlyTheLocalResultAndPublishesCompletion()
    {
        const string signed = "https://cdn.example.com/output.png?signature=private";
        const string stored = "https://storage.example.com/image.png";
        using var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2]) };
        var factory = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        factory.Setup(f => f.CreateClient(MediaRecoveryDestination.ClientName))
            .Returns(() => new HttpClient(new Download(response)));
        _storage.Setup(s => s.StoreAsync(It.IsAny<Stream>(),
                It.Is<MediaMetadata>(m => !m.CustomMetadata.ContainsKey("originalUrl")), null))
            .ReturnsAsync(new MediaStorageResult { Url = stored, StorageKey = "image.png" });
        var events = new Mock<IEventBus>();
        var logger = new Mock<Microsoft.Extensions.Logging.ILogger<UrlMediaProcessor>>();
        var processor = new UrlMediaProcessor(factory.Object, _storage.Object, events.Object, logger.Object);

        var result = await processor.ProcessAsync(new ImageData { Url = signed }, MiniMaxContext(), CancellationToken.None);

        Assert.Equal(stored, result.Url);
        Assert.DoesNotContain("originalUrl", result.Metadata.Keys);
        Assert.DoesNotContain(logger.Invocations, call => call.Arguments.Any(arg => arg?.ToString()?.Contains(signed) == true));
        events.Verify(bus => bus.PublishAsync(It.Is<MediaGenerationCompleted>(e => e.MediaUrl == stored),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("https://cdn.example.com/output.png?signature=private", 1)]
    [InlineData("https://10.0.0.1/output.png", 0)]
    [InlineData("http://127.0.0.1:57374/output.png", 0)]
    public async Task MiniMax_DoesNotFallBackToProviderUrls(string url, int downloads)
    {
        using var response = new HttpResponseMessage(HttpStatusCode.Found);
        var factory = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        factory.Setup(f => f.CreateClient(MediaRecoveryDestination.ClientName))
            .Returns(() => new HttpClient(new Download(response)));
        var processor = new UrlMediaProcessor(factory.Object, _storage.Object, Mock.Of<IEventBus>(),
            NullLogger<UrlMediaProcessor>.Instance);

        await Assert.ThrowsAsync<MediaDeliveryException>(() =>
            processor.ProcessAsync(new ImageData { Url = url }, MiniMaxContext(), CancellationToken.None));
        factory.Verify(f => f.CreateClient(It.IsAny<string>()), Times.Exactly(downloads));
    }

    private sealed class Download(HttpResponseMessage response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(response);
    }
}
