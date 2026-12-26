using System.Net;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Services.Strategies;
using ConduitLLM.Core.Utilities;
using ConduitLLM.Gateway.Endpoints;
using ConduitLLM.Gateway.UsageTracking;
using ConduitLLM.Providers.MiniMax;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace ConduitLLM.Tests.Gateway.Endpoints;

public sealed class MiniMaxImageDeliveryTests
{
    [Theory]
    [InlineData("invalid", 2)]
    [InlineData("cancel", 1)]
    [InlineData("missing", 1)]
    [InlineData("success", 1)]
    public async Task GeneratedImagesAreAccountedOnceBeforeDelivery(string mode, int count)
    {
        using var cancellation = new CancellationTokenSource();
        var accounting = new Mock<IRequestAccountingContext>();
        var storage = new Mock<IMediaStorageService>();
        var bus = Mock.Of<IEventBus>();
        var provider = new Provider { Id = 1, ProviderType = ProviderType.MiniMax, BaseUrl = "https://provider.invalid" };
        var mapping = new ModelProviderMapping
        {
            ProviderId = 1, Provider = provider, ModelAlias = "art", ProviderModelId = "image-01"
        };
        using var generation = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(mode == "invalid"
                ? """{"data":{"image_urls":["https://cdn.invalid/output.png","http://127.0.0.1/private"]}}"""
                : """{"data":{"image_urls":["https://cdn.invalid/output.png"]}}""")
        };
        using var download = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) };
        using var handler = new ImagesHandler(generation, download, () =>
        {
            Assert.Single(accounting.Invocations);
            if (mode == "cancel") cancellation.Cancel();
        });
        var http = new Mock<IHttpClientFactory>();
        http.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(handler, disposeHandler: false));
        var adapter = new MiniMaxClient(provider, new ProviderKeyCredential { Id = 2, ProviderId = 1, ApiKey = "fixture-key" },
            "image-01", NullLogger<MiniMaxClient>.Instance, http.Object);
        var clients = new Mock<ILLMClientFactory>();
        clients.Setup(f => f.GetClientAsync("art", It.IsAny<CancellationToken>())).ReturnsAsync(adapter);
        storage.Setup(s => s.StoreAsync(It.IsAny<Stream>(), It.IsAny<MediaMetadata>(), null))
            .ReturnsAsync(new MediaStorageResult { StorageKey = "image", Url = "https://stored.invalid/image" });
        using var stored = new MemoryStream([1, 2, 3]);
        storage.Setup(s => s.GetStreamAsync("image")).ReturnsAsync(mode == "missing" ? null : stored);
        var service = new ImageGeneration(clients.Object, storage.Object, Mock.Of<IMediaLifecycleService>(),
            new Base64MediaProcessor(storage.Object, bus, NullLogger<Base64MediaProcessor>.Instance),
            new UrlMediaProcessor(http.Object, storage.Object, bus, NullLogger<UrlMediaProcessor>.Instance),
            Mock.Of<IMediaTaskSubmission>(), NullLogger<ImagesEndpoints>.Instance);
        var request = new ImageGenerationRequest { Model = "art", Prompt = "fixture", N = 3, ResponseFormat = "b64_json" };

        var result = service.GenerateAsync(request, "art", mapping, 7, "request", accounting.Object, cancellation.Token);

        if (mode is "invalid" or "missing")
        {
            await Assert.ThrowsAsync<MediaDeliveryException>(() => result);
            Assert.Equal(mode == "invalid" ? 0 : 1, handler.Downloads);
        }
        else if (mode == "cancel")
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result);
            Assert.Equal(1, handler.Downloads);
        }
        else
        {
            var image = Assert.Single((await result).Data);
            Assert.Equal("AQID", image.B64Json);
            Assert.Null(image.Url);
            Assert.Equal(1, handler.Downloads);
        }
        Assert.Equal(1, handler.Generations);
        http.Verify(f => f.CreateClient(MediaRecoveryDestination.ClientName), Times.Exactly(handler.Downloads));
        accounting.Verify(a => a.RecordProviderUsage(It.Is<Usage>(u => u.ImageCount == count),
            "art", UsageEvidenceSource.Estimated), Times.Once);
        accounting.VerifyNoOtherCalls();
    }

    private sealed class ImagesHandler(HttpResponseMessage generation, HttpResponseMessage download, Action onDownload)
        : HttpMessageHandler
    {
        public int Generations { get; private set; }
        public int Downloads { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.Method == HttpMethod.Post)
            {
                Generations++;
                return Task.FromResult(generation);
            }
            Downloads++;
            Assert.Equal("cdn.invalid", request.RequestUri?.Host);
            Assert.Null(request.Headers.Authorization);
            onDownload();
            token.ThrowIfCancellationRequested();
            return Task.FromResult(download);
        }
    }
}
