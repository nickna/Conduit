using System.Net;
using System.Text;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Gateway.RateLimiting;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

using Moq;

namespace ConduitLLM.Tests.Gateway.Endpoints;

public sealed class GatewayRouteContractTests
{
    private const string Chat = """{"model":"probe","messages":[{"role":"user","content":"hello"}]}""";
    private const string Embedding = """{"model":"probe","input":"hello"}""";
    private const string Response = """{"model":"probe","input":"hello","store":false}""";
    private readonly Mock<IVirtualKeyRuntimeService> _keys = new(MockBehavior.Strict);
    private readonly Mock<ITokenRateLimitService> _tokens = new(MockBehavior.Strict);
    private readonly Mock<ILLMClientFactory> _clients = new(MockBehavior.Strict);

    [Fact]
    public async Task GatewayMap_PreservesAuthorizationAndUploadLimits()
    {
        await using var app = GatewayEndpointTestHost.CreateRouteInventory();

        var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToDictionary(endpoint => endpoint.Metadata.GetRequiredMetadata<IEndpointNameMetadata>().EndpointName);
        foreach (var (name, endpoint) in routes)
        {
            var anonymous = name is "Media_Get" or "Media_Head";
            Assert.Equal(anonymous, endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null);
            if (!anonymous)
            {
                var policy = Assert.Single(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>());
                Assert.Equal("VirtualKeyAuthentication", policy.Policy);
            }
        }

        Assert.Equal(26_214_400L, routes["Audio_CreateTranscription"].Metadata
            .GetRequiredMetadata<IRequestSizeLimitMetadata>().MaxRequestBodySize);
        Assert.Equal(524_288_000L, routes["Media_Upload"].Metadata
            .GetRequiredMetadata<IRequestSizeLimitMetadata>().MaxRequestBodySize);
    }

    [Theory]
    [InlineData("/v1/chat/completions")]
    [InlineData("/v1/conduit/chat/completions")]
    public async Task Chat_ValidatesContentBeforeCheckingBalanceOrReservingTokens(string path)
    {
        await using var host = await StartHostAsync();
        using var body = Json("""{"model":"probe","messages":[{"role":"user","content":[{"type":"text"}]}]}""");
        using var response = await host.Client.PostAsync(path, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_keys.Invocations);
        Assert.Empty(_tokens.Invocations);
    }

    [Theory]
    [InlineData("/v1/chat/completions", Chat)]
    [InlineData("/v1/conduit/chat/completions", Chat)]
    [InlineData("/v1/embeddings", Embedding)]
    [InlineData("/v1/responses", Response)]
    public async Task InsufficientBalance_RejectsBeforeReservingTokens(string path, string json)
    {
        _keys.Setup(service => service.ValidateVirtualKeyAsync("test-key", null))
            .ReturnsAsync(VirtualKeyValidationOutcome.Failure(
                VirtualKeyValidationFailureCodes.InsufficientBalance, 402, "Insufficient balance"));
        await using var host = await StartHostAsync();
        using var body = Json(json);
        using var response = await host.Client.PostAsync(path, body);

        Assert.Equal(HttpStatusCode.PaymentRequired, response.StatusCode);
        Assert.Empty(_tokens.Invocations);
    }

    [Theory]
    [InlineData("/v1/chat/completions", Chat)]
    [InlineData("/v1/conduit/chat/completions", Chat)]
    [InlineData("/v1/embeddings", Embedding)]
    [InlineData("/v1/responses", Response)]
    [InlineData("/v1/responses", """{"model":"probe","input":"hello","store":false,"stream":true}""")]
    public async Task TokenLimitedRoutes_EnforceReservationsForTheRequestedModel(string path, string json)
    {
        _keys.Setup(service => service.ValidateVirtualKeyAsync("test-key", null))
            .ReturnsAsync(VirtualKeyValidationOutcome.Success(new VirtualKey { Id = 1 }));
        _tokens.Setup(service => service.ReserveAsync(It.IsAny<HttpContext>(), "probe", It.IsAny<Func<Task<long>>>()))
            .ReturnsAsync(new TokenRateLimitDecision(false, "TPM", 100, DateTime.UtcNow.AddMinutes(1), 0));
        await using var host = await StartHostAsync();

        using var body = Json(json);
        using var response = await host.Client.PostAsync(path, body);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("TPM", Assert.Single(response.Headers.GetValues("X-RateLimit-Scope")));
        Assert.Single(_tokens.Invocations);
        Assert.Empty(_clients.Invocations);
    }

    [Fact]
    public async Task InvalidResponseInput_ReturnsValidationErrorWithoutReservingTokens()
    {
        _keys.Setup(service => service.ValidateVirtualKeyAsync("test-key", null))
            .ReturnsAsync(VirtualKeyValidationOutcome.Success(new VirtualKey { Id = 1 }));
        await using var host = await StartHostAsync();
        using var body = Json("""{"model":"probe","input":[],"store":false}""");
        using var response = await host.Client.PostAsync("/v1/responses", body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("unsupported_parameter", await response.Content.ReadAsStringAsync());
        Assert.Empty(_tokens.Invocations);
        Assert.Empty(_clients.Invocations);
    }

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private Task<GatewayEndpointTestHost> StartHostAsync() => GatewayEndpointTestHost.StartAsync(services =>
    {
        services.ConfigureHttpJsonOptions(options => GatewayJsonOptions.Configure(options.SerializerOptions));
        services.AddSingleton(GatewayJsonOptions.Create());
        services.AddSingleton(_keys.Object);
        services.AddSingleton(_tokens.Object);
        services.AddSingleton(_clients.Object);
        services.AddSingleton(Mock.Of<IModelProviderMappingService>());
        services.AddSingleton(Mock.Of<IGlobalSettingsCacheService>());
        services.AddSingleton(Mock.Of<IUsageEstimationService>());
        services.AddScoped<Conduit>();
    });
}
