#if !CONDUIT_NATIVE_AOT
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace ConduitLLM.Tests;

public sealed partial class HostCompositionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GatewayOnlyAllowsMissingSpendReaderForIsolatedDirectService(bool cached)
    {
        using var variables = new CompositionEnvironment(cached ? "127.0.0.1:6379,abortConnect=false" : null);
        var builder = CreateBuilder(true, "Production");
        global::Program.ConfigureCachingServices(builder);
        builder.Services.AddScoped(_ => Mock.Of<IVirtualKeyRepository>());
        builder.Services.AddScoped(_ => Mock.Of<IVirtualKeyGroupRepository>());
        builder.Services.AddScoped(_ => Mock.Of<IVirtualKeySpendHistoryRepository>());
        if (cached)
            builder.Services.AddSingleton(Mock.Of<IVirtualKeyCache>());

        await using var provider = builder.Services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        IVirtualKeyRuntimeService Resolve() => scope.ServiceProvider.GetRequiredService<IVirtualKeyRuntimeService>();
        if (cached)
        {
            var error = Assert.Throws<InvalidOperationException>(() => Resolve());
            Assert.Contains(nameof(IBatchSpendUpdateService), error.Message);
        }
        else
        {
            Assert.IsType<DirectApiVirtualKeyService>(Resolve());
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GatewayVirtualKeyValidationChecksPendingSpendOnlyForBalance(bool cached)
    {
        using var variables = new CompositionEnvironment(cached ? "127.0.0.1:6379,abortConnect=false" : null);
        var builder = CreateBuilder(true, "Production");
        if (cached)
        {
            ConfigureHost(builder, true);
            Assert.Single(builder.Services, descriptor => descriptor.ServiceType == typeof(IBatchSpendUpdateService));
            builder.Services.AddSingleton(Mock.Of<IEventBus>());
        }
        else
        {
            // Only isolated compositions use the direct service without Redis.
            global::Program.ConfigureCachingServices(builder);
        }

        var group = new VirtualKeyGroup { Id = 12, Balance = 5m };
        // The cached key predates a group transfer. Both billing reads must use the persisted membership.
        var key = new VirtualKey { Id = 34, VirtualKeyGroupId = cached ? 99 : group.Id, IsEnabled = true };
        var groups = new Mock<IVirtualKeyGroupRepository>();
        groups.Setup(repository => repository.GetByKeyIdAsync(key.Id)).ReturnsAsync(group);
        var keys = new Mock<IVirtualKeyRepository>();
        keys.Setup(repository => repository.GetByKeyHashAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(key);
        var cache = new Mock<IVirtualKeyCache>();
        cache.Setup(value => value.GetVirtualKeyAsync(It.IsAny<string>(), It.IsAny<Func<string, Task<VirtualKey?>>>()))
            .ReturnsAsync(key);
        var spend = new Mock<IBatchSpendUpdateService>();
        spend.SetupSequence(service => service.GetPendingSpendForGroupAsync(group.Id))
            .ReturnsAsync(5m)
            .ReturnsAsync(4m);
        builder.Services.AddScoped(_ => groups.Object);
        builder.Services.AddScoped(_ => keys.Object);
        builder.Services.AddScoped(_ => Mock.Of<IVirtualKeySpendHistoryRepository>());
        if (cached)
            builder.Services.AddSingleton(cache.Object);
        builder.Services.AddSingleton(spend.Object);

        await using var provider = builder.Services.BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();
        var runtime = scope.ServiceProvider.GetRequiredService<IVirtualKeyRuntimeService>();
        Assert.Same(scope.ServiceProvider.GetRequiredService<IVirtualKeyService>(), runtime);
        Assert.IsType(cached ? typeof(CachedApiVirtualKeyService) : typeof(DirectApiVirtualKeyService), runtime);

        const string credential = "condt_composition_test";
        Assert.True((await runtime.ValidateVirtualKeyForAuthenticationAsync(credential)).IsValid);
        groups.VerifyNoOtherCalls();
        spend.VerifyNoOtherCalls();

        var depleted = await runtime.ValidateVirtualKeyAsync(credential);
        Assert.False(depleted.IsValid);
        Assert.Equal(402, depleted.HttpStatusCode);
        Assert.Equal(VirtualKeyValidationFailureCodes.InsufficientBalance, depleted.FailureCode);
        Assert.True((await runtime.ValidateVirtualKeyAsync(credential)).IsValid);
        groups.Verify(repository => repository.GetByKeyIdAsync(key.Id), Times.Exactly(2));
        spend.Verify(service => service.GetPendingSpendForGroupAsync(group.Id), Times.Exactly(2));
        spend.VerifyNoOtherCalls();
    }
}
#endif
