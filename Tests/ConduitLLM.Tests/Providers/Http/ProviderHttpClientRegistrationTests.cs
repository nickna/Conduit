using System.Net;

using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Services;
using ConduitLLM.Providers.Configuration;
using ConduitLLM.Providers.Extensions;
using ConduitLLM.Providers.Http;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Moq;

using Xunit.Abstractions;

namespace ConduitLLM.Tests.Providers.Http
{
    /// <summary>
    /// An unknown name silently gets a default HttpClient without the provider retry policy.
    /// Check both the registered names and the transport used by each adapter.
    /// </summary>
    [Trait("Category", "Unit")]
    [Trait("Component", "Providers")]
    public class ProviderHttpClientRegistrationTests : TestBase
    {
        public ProviderHttpClientRegistrationTests(ITestOutputHelper output) : base(output)
        {
        }

        /// <summary>
        /// Pin the case-sensitive client names independently of the production registry.
        /// </summary>
        public static TheoryData<ProviderType, string> RuntimeClientNames => new()
        {
            { ProviderType.OpenAI, "OpenAILLMClient" },
            { ProviderType.Groq, "groqLLMClient" },
            { ProviderType.Replicate, "ReplicateLLMClient" },
            { ProviderType.Fireworks, "FireworksLLMClient" },
            { ProviderType.OpenAICompatible, "OpenAICompatibleLLMClient" },
            { ProviderType.MiniMax, "minimaxLLMClient" },
            { ProviderType.Cerebras, "cerebrasLLMClient" },
            { ProviderType.SambaNova, "sambanovaLLMClient" },
            { ProviderType.DeepInfra, "DeepInfraLLMClient" },
            { ProviderType.Cloudflare, "CloudflareLLMClient" },
            { ProviderType.OpenRouter, "OpenRouterLLMClient" },
            { ProviderType.Meta, "metaLLMClient" },
            { ProviderType.Azure, "AzureLLMClient" },
            { ProviderType.Bedrock, "bedrockLLMClient" },
            { ProviderType.Vertex, "VertexLLMClient" },
        };

        public static TheoryData<ProviderType> ConfigurableProviders => new(ProviderTypeCatalog.ConfigurableTypes);

        private static ServiceProvider BuildServiceProvider(
            IProviderErrorTrackingService? errorTracker = null,
            Action<IServiceCollection>? configure = null)
        {
            var services = new ServiceCollection();
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
            services.AddLogging();
            if (errorTracker != null)
            {
                services.AddSingleton(errorTracker);
            }
            services.AddLLMProviderHttpClients();
            configure?.Invoke(services);
            return services.BuildServiceProvider();
        }

        [Theory]
        [MemberData(nameof(RuntimeClientNames))]
        public void AddLLMProviderHttpClients_RegistersPolicyHandlers_ForRuntimeClientName(
            ProviderType providerType, string clientName)
        {
            Assert.Equal(clientName, ProviderHttpClientNames.Chat(providerType));
            using var provider = BuildServiceProvider();

            var optionsMonitor = provider.GetRequiredService<IOptionsMonitor<HttpClientFactoryOptions>>();
            var options = optionsMonitor.Get(clientName);

            Assert.True(
                options.HttpMessageHandlerBuilderActions.Count > 0,
                $"Named client '{clientName}' has no message handler configuration — " +
                "resilience policies are NOT attached to it.");
        }

        [Fact]
        public void AddLLMProviderHttpClients_RegistersEveryTypeInProviderHttpClientNames()
        {
            Assert.Equal(ProviderTypeCatalog.ConfigurableTypes.Order(), ProviderHttpClientNames.RegisteredTypes.Order());
            using var provider = BuildServiceProvider();
            var optionsMonitor = provider.GetRequiredService<IOptionsMonitor<HttpClientFactoryOptions>>();

            foreach (var providerType in ProviderHttpClientNames.RegisteredTypes)
            {
                var name = ProviderHttpClientNames.Chat(providerType);
                Assert.True(
                    optionsMonitor.Get(name).HttpMessageHandlerBuilderActions.Count > 0,
                    $"'{name}' ({providerType}) is not registered with policies.");
            }
        }

        [Theory]
        [MemberData(nameof(ConfigurableProviders))]
        public async Task ClientCreatedViaRegistry_RequestsTheRegisteredClientName(ProviderType providerType)
        {
            var attempts = new List<string?>();
            using var services = BuildServiceProvider(configure: collection =>
            {
                collection.Configure<ProviderRetryOptions>(options =>
                {
                    options.MaxRetries = 1;
                    options.InitialDelaySeconds = 0;
                });
                // Keep the registered handlers and intercept even an accidentally unregistered name.
                collection.PostConfigureAll<HttpClientFactoryOptions>(options =>
                    options.HttpMessageHandlerBuilderActions.Add(builder =>
                    {
                        builder.PrimaryHandler = new ScriptedHandler(() =>
                        {
                            attempts.Add(builder.Name);
                            return new HttpResponseMessage(HttpStatusCode.InternalServerError)
                            {
                                Content = new StringContent("{}"),
                            };
                        });
                    }));
            });

            var provider = new Provider
            {
                Id = 1,
                ProviderName = "UserFacingDisplayName", // must NOT influence the client name
                ProviderType = providerType,
                IsEnabled = true,
                BaseUrl = "http://localhost:59999",
                Settings = providerType switch
                {
                    ProviderType.Bedrock => new() { ["region"] = "us-east-1" },
                    ProviderType.Vertex => new() { ["project_id"] = "test-project", ["location"] = "us-central1" },
                    _ => null
                },
            };
            var keyCredential = new ProviderKeyCredential
            {
                Id = 1,
                ProviderId = 1,
                ApiKey = "test-key",
                IsPrimary = true,
                IsEnabled = true,
            };

            if (providerType == ProviderType.Vertex)
            {
                keyCredential.SecretSettings = new()
                {
                    ["service_account_json"] = """{"type":"service_account","client_email":"test@example.invalid","private_key":"unused"}"""
                };
            }

            var creator = ClientCreatorRegistry.GetCreator(providerType);
            Assert.NotNull(creator);

            var client = creator!(provider, keyCredential, "test-model", new ClientCreationContext
            {
                LoggerFactory = services.GetRequiredService<ILoggerFactory>(),
                HttpClientFactory = services.GetRequiredService<IHttpClientFactory>(),
            });

            var request = new ChatCompletionRequest
            {
                Model = "test-model",
                Messages = new List<Message> { new Message { Role = MessageRole.User, Content = "hi" } },
            };

            // Bypass the Vertex token exchange so only chat requests reach the transport.
            var token = providerType == ProviderType.Vertex ? "test-access-token" : null;
            await Assert.ThrowsAnyAsync<ConduitException>(() => client.CreateChatCompletionAsync(request, token));

            var expected = ProviderHttpClientNames.Chat(providerType);
            Assert.Equal([expected, expected], attempts);
        }

        [Fact]
        public async Task RegisteredClient_RetriesTransientErrors_AndSucceeds()
        {
            var attempts = 0;
            using var provider = BuildServiceProvider(configure: services =>
            {
                services.AddHttpClient("OpenAILLMClient")
                    .ConfigurePrimaryHttpMessageHandler(() => new ScriptedHandler(() =>
                    {
                        attempts++;
                        return attempts < 3
                            ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                            : new HttpResponseMessage(HttpStatusCode.OK)
                            {
                                Content = new StringContent("{}"),
                            };
                    }));
            });

            var factory = provider.GetRequiredService<IHttpClientFactory>();
            var client = factory.CreateClient("OpenAILLMClient");

            var response = await client.GetAsync("http://localhost:59999/v1/models");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(3, attempts);
        }

        [Fact]
        public async Task RegisteredClient_TrackedStreamingRetry_DoesNotReadDiscardedErrorBody()
        {
            var name = ProviderHttpClientNames.Chat(ProviderType.OpenAICompatible);
            var tracker = new Mock<IProviderErrorTrackingService>();
            var attempts = 0;
            using var body = new ReadTrackingContent();
            using var provider = BuildServiceProvider(tracker.Object, services =>
            {
                services.Configure<ProviderRetryOptions>(options =>
                {
                    options.MaxRetries = 1;
                    options.InitialDelaySeconds = 0;
                });
                services.AddHttpClient(name).ConfigurePrimaryHttpMessageHandler(() =>
                    new ScriptedHandler(() => ++attempts == 1
                        ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = body }
                        : new HttpResponseMessage(HttpStatusCode.OK)));
            });

            using var key = ProviderKeyContext.Set(keyId: 42, providerId: 7);
            using var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(name);
            using var request = new HttpRequestMessage(HttpMethod.Post, "http://localhost:59999/v1/chat/completions");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(2, attempts);
            Assert.False(body.WasRead);
            tracker.Verify(x => x.TrackErrorAsync(It.IsAny<ProviderErrorInfo>()), Times.Never);
        }

        [Fact]
        public async Task RegisteredClient_WithErrorTracking_AttributesRateLimitErrorsToCurrentKey()
        {
            var trackedErrors = new List<ProviderErrorInfo>();
            var trackerMock = new Mock<IProviderErrorTrackingService>();
            trackerMock
                .Setup(x => x.TrackErrorAsync(Capture.In(trackedErrors)))
                .Returns(Task.CompletedTask);

            using var provider = BuildServiceProvider(trackerMock.Object, services =>
            {
                services.AddHttpClient("groqLLMClient")
                    .ConfigurePrimaryHttpMessageHandler(() => new ScriptedHandler(() =>
                        new HttpResponseMessage(HttpStatusCode.TooManyRequests)));
            });

            var factory = provider.GetRequiredService<IHttpClientFactory>();
            var client = factory.CreateClient("groqLLMClient");

            using (ProviderKeyContext.Set(keyId: 42, providerId: 7))
            {
                var response = await client.GetAsync("http://localhost:59999/v1/chat");
                Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
            }

            Assert.NotEmpty(trackedErrors);
            Assert.All(trackedErrors, e =>
            {
                Assert.Equal(42, e.KeyCredentialId);
                Assert.Equal(7, e.ProviderId);
                Assert.Equal(ProviderErrorType.RateLimitExceeded, e.ErrorType);
            });
        }

        private sealed class ReadTrackingContent : HttpContent
        {
            public bool WasRead { get; private set; }

            protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
            {
                WasRead = true;
                return Task.CompletedTask;
            }

            protected override bool TryComputeLength(out long length)
            {
                length = 0;
                return false;
            }
        }

        private sealed class ScriptedHandler : HttpMessageHandler
        {
            private readonly Func<HttpResponseMessage> _responseFactory;

            public ScriptedHandler(Func<HttpResponseMessage> responseFactory)
            {
                _responseFactory = responseFactory;
            }

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(_responseFactory());
        }
    }
}
