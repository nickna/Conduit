using System.Net;
using ConduitLLM.Configuration.Messaging;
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

    private sealed class Download(HttpResponseMessage response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(response);
    }
}
