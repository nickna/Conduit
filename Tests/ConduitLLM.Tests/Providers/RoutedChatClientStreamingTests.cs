using System.Runtime.CompilerServices;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Providers;

using Microsoft.Extensions.Caching.Distributed;

using Moq;

namespace ConduitLLM.Tests.Providers;

public sealed class RoutedChatClientStreamingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AffinityWriteTimeout_PreservesCompletedResponseAndDoesNotFailOver(bool streaming)
    {
        var fixture = new AffinityWriteFixture(new TimeoutException("cache unavailable"));

        if (streaming)
        {
            var ids = new List<string?>();
            await foreach (var chunk in fixture.Client.StreamChatCompletionAsync(fixture.Request))
                ids.Add(chunk.Id);
            Assert.Equal(new[] { "first", "second" }, ids);
        }
        else
        {
            Assert.Same(fixture.Response, await fixture.Client.CreateChatCompletionAsync(fixture.Request));
        }

        fixture.VerifySingleInvocation();
    }

    [Fact]
    public async Task CreateChatCompletionAsync_UnexpectedAffinityError_PropagatesWithoutReplayingProvider()
    {
        // TransientErrorPolicy follows inner exceptions. This is not a provider failure.
        var error = new InvalidOperationException("unexpected cache error", new TimeoutException());
        var fixture = new AffinityWriteFixture(error);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.Client.CreateChatCompletionAsync(fixture.Request));

        Assert.Same(error, thrown);
        fixture.VerifySingleInvocation();
    }

    [Fact]
    public async Task CreateChatCompletionAsync_CancelledDuringAffinityWrite_PropagatesWithoutReplayingProvider()
    {
        using var cancellation = new CancellationTokenSource();
        var fixture = new AffinityWriteFixture(new OperationCanceledException(cancellation.Token), cancellation);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => fixture.Client.CreateChatCompletionAsync(fixture.Request, cancellationToken: cancellation.Token));

        fixture.VerifySingleInvocation();
    }

    private sealed class AffinityWriteFixture
    {
        private readonly Mock<ILLMClient> _backup = new(MockBehavior.Strict);
        private readonly Mock<IDistributedCache> _cache = new(MockBehavior.Strict);
        private readonly int _primaryId = Random.Shared.Next(2_000_001, 3_000_000);
        public ChatCompletionRequest Request { get; } = CreateRequest();
        public ChatCompletionResponse Response { get; }
        public RoutedChatClient Client { get; }

        public AffinityWriteFixture(Exception error, CancellationTokenSource? cancelOnWrite = null)
        {
            Response = new ChatCompletionResponse
            {
                Id = "primary", Model = Request.Model, Created = 1, Object = "chat.completion",
                Choices = [], Usage = new Usage { PromptTokens = 17 }
            };
            var primary = new Mock<ILLMClient>(MockBehavior.Strict);
            primary.Setup(client => client.CreateChatCompletionAsync(Request, null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(Response);
            primary.Setup(client => client.StreamChatCompletionAsync(Request, null, It.IsAny<CancellationToken>()))
                .Returns(CompletedStream());
            _cache.Setup(store => store.SetAsync(It.IsAny<string>(), It.IsAny<byte[]>(),
                    It.IsAny<DistributedCacheEntryOptions>(), It.IsAny<CancellationToken>()))
                .Callback(() => cancelOnWrite?.Cancel())
                .ThrowsAsync(error);
            var first = new ModelProviderMapping { Id = _primaryId };
            var second = new ModelProviderMapping { Id = _primaryId + 1 };
            Client = new RoutedChatClient([(first, primary.Object), (second, _backup.Object)],
                Request, _cache.Object, new ModelRoutePolicy());
        }

        public void VerifySingleInvocation()
        {
            _cache.Verify(store => store.SetAsync(It.IsAny<string>(), It.IsAny<byte[]>(),
                It.IsAny<DistributedCacheEntryOptions>(), It.IsAny<CancellationToken>()), Times.Once);
            Assert.Equal(_primaryId, Request.SelectedMappingId);
            Assert.Equal(0, Request.RoutingFailoverCount);
            Assert.True(RouteCircuitRegistry.IsAvailable(_primaryId));
            _backup.VerifyNoOtherCalls();
        }
    }

    [Fact]
    public async Task StreamChatCompletionAsync_DefersSuccessAndAffinityUntilStreamCompletes()
    {
        var mapping = new ModelProviderMapping { Id = Random.Shared.Next(100_000, 1_000_000) };
        RouteCircuitRegistry.Success(mapping.Id);
        var provider = new Mock<ILLMClient>();
        provider
            .Setup(client => client.StreamChatCompletionAsync(
                It.IsAny<ChatCompletionRequest>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .Returns(CompletedStream());
        var cache = CreateCache();
        var request = CreateRequest();
        var client = new RoutedChatClient(
            [(mapping, provider.Object)],
            request,
            cache.Object,
            new ModelRoutePolicy { CacheAffinityEnabled = true, AffinityTtlSeconds = 1800 });

        await using var enumerator = client.StreamChatCompletionAsync(request).GetAsyncEnumerator();

        Assert.True(await enumerator.MoveNextAsync());
        cache.Verify(store => store.SetAsync(
            It.IsAny<string>(), It.IsAny<byte[]>(), It.IsAny<DistributedCacheEntryOptions>(),
            It.IsAny<CancellationToken>()), Times.Never);
        Assert.True(await enumerator.MoveNextAsync());
        Assert.False(await enumerator.MoveNextAsync());
        cache.Verify(store => store.SetAsync(
            RoutedChatClient.AffinityCacheKey(request.Model, request.RoutingAffinityKey!),
            It.IsAny<byte[]>(),
            It.Is<DistributedCacheEntryOptions>(options => options.SlidingExpiration == TimeSpan.FromSeconds(1800)),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task StreamChatCompletionAsync_MidStreamFailuresOpenCircuitWithoutWritingAffinity()
    {
        var mapping = new ModelProviderMapping { Id = Random.Shared.Next(1_000_001, 2_000_000) };
        RouteCircuitRegistry.Success(mapping.Id);
        var provider = new Mock<ILLMClient>();
        provider
            .Setup(client => client.StreamChatCompletionAsync(
                It.IsAny<ChatCompletionRequest>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .Returns(() => FailingStream());
        var cache = CreateCache();
        var request = CreateRequest();
        var client = new RoutedChatClient(
            [(mapping, provider.Object)],
            request,
            cache.Object,
            new ModelRoutePolicy { CacheAffinityEnabled = true });

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await Assert.ThrowsAsync<HttpRequestException>(async () =>
            {
                await foreach (var _ in client.StreamChatCompletionAsync(request)) { }
            });
        }

        Assert.False(RouteCircuitRegistry.IsAvailable(mapping.Id));
        cache.Verify(store => store.SetAsync(
            It.IsAny<string>(), It.IsAny<byte[]>(), It.IsAny<DistributedCacheEntryOptions>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    private static Mock<IDistributedCache> CreateCache()
    {
        var cache = new Mock<IDistributedCache>();
        cache
            .Setup(store => store.SetAsync(
                It.IsAny<string>(), It.IsAny<byte[]>(), It.IsAny<DistributedCacheEntryOptions>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        return cache;
    }

    private static ChatCompletionRequest CreateRequest() => new()
    {
        Model = "routed-model",
        RoutingAffinityKey = Guid.NewGuid().ToString(),
        Messages = [new Message { Role = "user", Content = "hello" }]
    };

    private static async IAsyncEnumerable<ChatCompletionChunk> CompletedStream(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        yield return new ChatCompletionChunk { Id = "first" };
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        yield return new ChatCompletionChunk { Id = "second" };
    }

    private static async IAsyncEnumerable<ChatCompletionChunk> FailingStream()
    {
        yield return new ChatCompletionChunk { Id = "first" };
        await Task.Yield();
        throw new HttpRequestException("provider disconnected");
    }
}
