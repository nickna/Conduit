using System.Security.Claims;

using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Functions.Entities;
using ConduitLLM.Functions.Enums;
using ConduitLLM.Functions.Exceptions;
using ConduitLLM.Functions.Interfaces;
using ConduitLLM.Gateway.Endpoints;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Moq;

namespace ConduitLLM.Tests;

public sealed partial class HostCompositionTests
{
    [SkippableFact]
    public async Task GatewayFunctionConsumersAuthorizeBeforeReadingTheSelectedStore()
    {
        var redis = Environment.GetEnvironmentVariable("CONDUIT_CACHE_TEST_REDIS");
        Skip.If(string.IsNullOrEmpty(redis), "Set CONDUIT_CACHE_TEST_REDIS for real Redis host composition.");
        using var variables = new CompositionEnvironment(redis);
        var builder = ConfigureHost(true, "Production");
        var calls = new List<string>();
        var keys = new Mock<IVirtualKeyRuntimeStore>(MockBehavior.Strict);
        var configurations = new Mock<IFunctionExecutionConfigurationStore>(MockBehavior.Strict);
        var key = new VirtualKeyRuntimeRecord
        {
            Id = 7, KeyName = "fixture", KeyHash = "fixture-hash", IsEnabled = true,
            AllowedFunctionConfigurationIds = "42",
            Group = new VirtualKeyGroupRuntimeRecord { Id = 1, GroupName = "fixture" }
        };
        keys.Setup(store => store.GetByIdAsync(7, default)).Callback(() => calls.Add("access")).ReturnsAsync(key);
        configurations.Setup(store => store.GetConfigurationAsync(42, default))
            .Callback(() => calls.Add("single")).ReturnsAsync((FunctionConfiguration?)null);
        configurations.Setup(store => store.GetConfigurationsAsync(
                It.Is<IReadOnlyList<int>>(ids => ids.Count == 1 && ids[0] == 42), default))
            .Callback(() => calls.Add("set")).ReturnsAsync(Array.Empty<FunctionConfiguration>());

        builder.Services.Replace(ServiceDescriptor.Singleton(keys.Object));
        builder.Services.Replace(ServiceDescriptor.Singleton(configurations.Object));
        builder.Services.Replace(ServiceDescriptor.Singleton(Mock.Of<IModelProviderMappingReader>()));
        await using var app = builder.Build();
        using var scope = app.Services.CreateScope();
        var services = scope.ServiceProvider;
        var accessor = services.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext
        {
            RequestServices = services,
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("VirtualKeyId", "7")], "fixture"))
        };
        try
        {
            var functions = services.GetRequiredService<FunctionsEndpoints>();
            var chat = services.GetRequiredService<ChatEndpoints>();
            var discovery = services.GetRequiredService<IFunctionDiscoveryService>();
            var execution = services.GetRequiredService<IFunctionExecutionService>();

            Task<IResult> Direct(int id) => functions.ExecuteFunction(
                new FunctionsEndpoints.FunctionExecutionRequest { FunctionConfigurationId = id }, null);
            Task<IResult> Chat(int id) => chat.CreateChatCompletion(new ChatCompletionRequest
            {
                Model = "fixture", Messages = [new Message { Role = "user", Content = "Hi" }],
                FunctionConfigurationIds = [id]
            });
            static int? Status(IResult result) => Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode;

            Assert.Equal(403, Status(await Direct(99)));
            Assert.Equal(403, Status(await Chat(99)));
            await Assert.ThrowsAsync<FunctionAccessDeniedException>(() => discovery.GetFunctionNameToIdMappingAsync([99], 7));
            await Assert.ThrowsAsync<FunctionAccessDeniedException>(() => execution.ExecuteAsync(99, 7, []));
            Assert.Equal(["access", "access", "access", "access"], calls);
            configurations.VerifyNoOtherCalls();

            calls.Clear();
            Assert.Equal(404, Status(await Direct(42)));
            Assert.Equal(400, Status(await Chat(42)));
            Assert.Empty(await discovery.GetFunctionNameToIdMappingAsync([42], 7));
            await Assert.ThrowsAsync<InvalidOperationException>(() => execution.ExecuteAsync(42, 7, []));
            Assert.Equal(["access", "single", "access", "set", "access", "set", "access", "single"], calls);

            calls.Clear();
            var clients = services.GetRequiredService<IFunctionClientFactory>();
            await Assert.ThrowsAsync<InvalidOperationException>(() => clients.GetClientAsync(FunctionProviderType.Exa, 42));
            Assert.Equal(["single"], calls);
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }
}
