using System.Net;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Utilities;
using ConduitLLM.Providers.MiniMax;
using ConduitLLM.Providers.OpenRouter;
using ConduitLLM.Providers.Replicate;
using ConduitLLM.Providers;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace ConduitLLM.Tests.Core.Services;

public sealed class MediaProviderAcceptanceTests
{
    [Theory]
    [InlineData(false, false)] [InlineData(false, true)]
    [InlineData(true, false)] [InlineData(true, true)]
    public async Task CredentialFailoverIsAllowedOnlyBeforeMediaAcceptance(bool video, bool accepted)
    {
        var primary = new Mock<ILLMClient>(); var fallback = new Mock<ILLMClient>();
        var failure = new LLMCommunicationException("Polling credential expired", HttpStatusCode.Unauthorized, null);
        async Task RejectAsync()
        {
            if (accepted) await MediaProviderOperationScope.RecordAsync(new(1, 7, "model", "provider", "original-operation"), CancellationToken.None);
            throw failure;
        }
        primary.Setup(x => x.CreateImageAsync(It.IsAny<ImageGenerationRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(async () => { await RejectAsync(); return new ImageGenerationResponse { Created = 1, Data = [] }; });
        primary.As<IVideoGenerationClient>().Setup(x => x.CreateVideoAsync(It.IsAny<VideoGenerationRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(async () => { await RejectAsync(); return new VideoGenerationResponse(); });
        fallback.Setup(x => x.CreateImageAsync(It.IsAny<ImageGenerationRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ImageGenerationResponse { Created = 1, Data = [] });
        var fallbackVideo = fallback.As<IVideoGenerationClient>();
        fallbackVideo.Setup(x => x.CreateVideoAsync(It.IsAny<VideoGenerationRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VideoGenerationResponse());
        var client = new ProviderKeyFailoverLLMClient([new(7, 0, () => primary.Object), new(8, 0, () => fallback.Object)]);
        using var scope = new MediaProviderOperationScope((_, _) => Task.CompletedTask);
        Func<Task> invoke = () => video ? client.CreateVideoAsync(new() { Model = "model", Prompt = "original" }) :
            client.CreateImageAsync(new() { Model = "model", Prompt = "original" });
        if (accepted) Assert.Same(failure, await Assert.ThrowsAsync<LLMCommunicationException>(invoke));
        else await invoke();
        if (video) fallbackVideo.Verify(x => x.CreateVideoAsync(It.IsAny<VideoGenerationRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), accepted ? Times.Never() : Times.Once());
        else fallback.Verify(x => x.CreateImageAsync(It.IsAny<ImageGenerationRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), accepted ? Times.Never() : Times.Once());
    }

    [Theory]
    [InlineData("replicate", false)] [InlineData("replicate", true)]
    [InlineData("minimax", true)] [InlineData("openrouter", true)]
    public async Task AcceptedOperationIsAwaitedBeforePolling_RecordingFailureNeverResubmits(string name, bool video)
    {
        var provider = new Provider { Id = 17, ProviderName = name, IsEnabled = true,
            ProviderType = name == "replicate" ? ProviderType.Replicate : name == "minimax" ? ProviderType.MiniMax : ProviderType.OpenRouter };
        var key = new ProviderKeyCredential { Id = 7, ProviderId = 17, ApiKey = "test-key", IsEnabled = true };
        var http = new AcceptanceHttp(name);
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(x => x.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(http, disposeHandler: false));
        const string miniMaxModel = "MiniMax-Hailuo-02";
        ILLMClient client = name switch
        {
            "replicate" => new ReplicateClient(provider, key, "owner/model", NullLogger.Instance, factory.Object),
            "minimax" => new MiniMaxClient(provider, key, miniMaxModel, NullLogger<MiniMaxClient>.Instance, factory.Object),
            _ => new OpenRouterClient(provider, key, "google/veo-3", NullLogger.Instance, factory.Object)
        };
        MediaProviderOperation? recorded = null;
        using var scope = new MediaProviderOperationScope((operation, _) =>
        {
            recorded = operation;
            throw new IOException("Injected persistence failure after provider acceptance");
        });
        var failure = await Assert.ThrowsAnyAsync<Exception>(() => video ? ((IVideoGenerationClient)client).CreateVideoAsync(new()
            { Model = name == "minimax" ? miniMaxModel : "test-model", Prompt = "capture this operation" }) : client.CreateImageAsync(new()
            { Model = "test-model", Prompt = "capture this operation" }));
        Assert.True(recorded != null, failure.ToString()); Assert.Equal("original-operation", recorded.OperationId);
        Assert.Equal(17, recorded.ProviderId); Assert.Equal(7, recorded.CredentialId);
        Assert.Equal(1, http.Posts); Assert.Equal(0, http.Gets);
    }

    private sealed class AcceptanceHttp(string provider) : HttpMessageHandler
    {
        public int Posts, Gets;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.Method == HttpMethod.Post) Posts++; else Gets++;
            var json = provider == "minimax" ? """{"task_id":"original-operation","base_resp":{"status_code":0,"status_msg":"ok"}}""" :
                """{"id":"original-operation","status":"starting"}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }
}
