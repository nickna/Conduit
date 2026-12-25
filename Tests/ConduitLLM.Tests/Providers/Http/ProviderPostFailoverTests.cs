using System.Net;

using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Providers;
using ConduitLLM.Providers.Configuration;
using ConduitLLM.Providers.Extensions;
using ConduitLLM.Providers.Http;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Moq;

namespace ConduitLLM.Tests.Providers.Http;

[Trait("Category", "Unit")]
[Trait("Component", "Providers")]
public sealed class ProviderPostFailoverTests
{
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(false, HttpStatusCode.ServiceUnavailable)]
    [InlineData(true, HttpStatusCode.ServiceUnavailable)]
    [InlineData(false, HttpStatusCode.RequestTimeout)]
    [InlineData(true, HttpStatusCode.RequestTimeout)]
    public async Task Chat_AmbiguousPostOutcome_DoesNotReplayOnAnotherKeyOrRoute(
        bool streaming, HttpStatusCode? status)
    {
        using var fixture = new Fixture(ProviderType.OpenAICompatible, _ => status is { } error
            ? new HttpResponseMessage(error)
            : throw new HttpRequestException("Connection lost after dispatch"));

        var failure = await Assert.ThrowsAsync<LLMCommunicationException>(async () =>
        {
            if (streaming)
            {
                await using var stream = fixture.Client.StreamChatCompletionAsync(fixture.Request).GetAsyncEnumerator();
                await stream.MoveNextAsync();
            }
            else
            {
                await fixture.Client.CreateChatCompletionAsync(fixture.Request);
            }
        });

        Assert.Equal(status, LLMCommunicationException.FindWithStatus(failure)?.StatusCode);
        if (status is null)
        {
            Assert.IsType<HttpRequestException>(failure.GetBaseException());
        }
        Assert.Equal([HttpMethod.Post], fixture.Methods);
        fixture.VerifyNoFailover();
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData(HttpStatusCode.Unauthorized, 0)]
    [InlineData(HttpStatusCode.PaymentRequired, 0)]
    [InlineData(HttpStatusCode.Forbidden, 0)]
    [InlineData(HttpStatusCode.TooManyRequests, 1)]
    public async Task Chat_DnsFailureOrExplicitRejection_AllowsNextKeyOrRoute(HttpStatusCode? status, int routeChanges)
    {
        using var fixture = new Fixture(ProviderType.OpenAICompatible, _ => status is { } error
            ? new HttpResponseMessage(error)
            : throw new HttpRequestException(HttpRequestError.NameResolutionError));
        var expected = new ChatCompletionResponse
        {
            Id = "backup", Object = "chat.completion", Created = 1, Model = "model", Choices = []
        };
        fixture.Backup.Setup(x => x.CreateChatCompletionAsync(fixture.Request, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        Assert.Same(expected, await fixture.Client.CreateChatCompletionAsync(fixture.Request));
        Assert.Equal([HttpMethod.Post], fixture.Methods);
        Assert.Equal(fixture.PrimaryId + routeChanges, fixture.Request.SelectedMappingId);
        Assert.Equal(routeChanges, fixture.Request.RoutingFailoverCount);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Chat_AcceptedPredictionThenPollingFailure_DoesNotResubmit(HttpStatusCode status)
    {
        using var fixture = new Fixture(ProviderType.Replicate, method => method == HttpMethod.Post
            ? new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent("""{"id":"accepted","status":"starting"}""")
            }
            : new HttpResponseMessage(status));

        var error = await Assert.ThrowsAsync<LLMCommunicationException>(
            () => fixture.Client.CreateChatCompletionAsync(fixture.Request));

        Assert.Equal(status, LLMCommunicationException.FindWithStatus(error)?.StatusCode);
        Assert.Equal(status == HttpStatusCode.Unauthorized
            ? new[] { HttpMethod.Post, HttpMethod.Get }
            : new[] { HttpMethod.Post, HttpMethod.Get, HttpMethod.Get }, fixture.Methods);
        fixture.VerifyNoFailover();
    }

    private sealed class Fixture : IDisposable
    {
        private readonly ServiceProvider _services;
        public int PrimaryId { get; } = Random.Shared.Next(6_000_000, 7_000_000);
        public List<HttpMethod> Methods { get; } = [];
        public Mock<ILLMClient> Backup { get; } = new(MockBehavior.Strict);
        public ChatCompletionRequest Request { get; } = new()
        {
            Model = "alias", Messages = [new Message { Role = MessageRole.User, Content = "hi" }]
        };
        public RoutedChatClient Client { get; }

        public Fixture(ProviderType type, Func<HttpMethod, HttpResponseMessage> respond)
        {
            var services = new ServiceCollection();
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
            services.AddLogging();
            services.AddLLMProviderHttpClients();
            services.Configure<ProviderRetryOptions>(options =>
            {
                options.MaxRetries = 1;
                options.InitialDelaySeconds = 0;
            });
            services.AddHttpClient(ProviderHttpClientNames.Chat(type))
                .ConfigurePrimaryHttpMessageHandler(() => new Handler(Methods, respond));
            _services = services.BuildServiceProvider();

            var first = ClientCreatorRegistry.CreateClient(type,
                new Provider { Id = 1, ProviderType = type, BaseUrl = "https://provider.invalid/v1" },
                new ProviderKeyCredential { Id = 1, ProviderId = 1, ApiKey = "test" },
                "model", new ClientCreationContext
                {
                    LoggerFactory = NullLoggerFactory.Instance,
                    HttpClientFactory = _services.GetRequiredService<IHttpClientFactory>()
                });
            var keys = new ProviderKeyFailoverLLMClient([new(1, 0, () => first), new(2, 0, () => Backup.Object)]);
            Client = new RoutedChatClient([
                (new ModelProviderMapping { Id = PrimaryId }, keys),
                (new ModelProviderMapping { Id = PrimaryId + 1 }, Backup.Object)
            ], Request, null, new ModelRoutePolicy());
        }

        public void VerifyNoFailover()
        {
            Backup.VerifyNoOtherCalls();
            Assert.Equal(PrimaryId, Request.SelectedMappingId);
            Assert.Equal(0, Request.RoutingFailoverCount);
        }

        public void Dispose()
        {
            RouteCircuitRegistry.Success(PrimaryId);
            _services.Dispose();
        }
    }

    private sealed class Handler(List<HttpMethod> methods, Func<HttpMethod, HttpResponseMessage> respond)
        : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            methods.Add(request.Method);
            // Exercise propagation back through the async credential and routing scopes.
            await Task.Yield();
            return respond(request.Method);
        }
    }
}
