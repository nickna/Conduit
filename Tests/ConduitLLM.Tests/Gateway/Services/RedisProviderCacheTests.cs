using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Events;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging.Wolverine;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Gateway.Extensions;
using ConduitLLM.Gateway.Interfaces;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Tests.TestHelpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using StackExchange.Redis;
using Wolverine;

namespace ConduitLLM.Tests.Gateway.Services;

public sealed class RedisProviderCacheTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ProviderEvents_OnlyEvictLegacyIds_AndStillRefreshAndNotifyAsync(bool deleteFails, bool counterFails)
    {
        var database = new Mock<IDatabase>(MockBehavior.Strict);
        var redis = new Mock<IConnectionMultiplexer>(MockBehavior.Strict);
        redis.Setup(connection => connection.GetDatabase(-1, null)).Returns(database.Object);
        var delete = database.Setup(db => db.KeyDeleteAsync(It.IsAny<RedisKey>(), CommandFlags.None));
        if (deleteFails)
            delete.ThrowsAsync(new RedisException("Legacy cache unavailable"));
        else
            delete.ReturnsAsync(true);

        const string counter = "conduit:cache:provider:stats:invalidations";
        var increment = database.Setup(db => db.StringIncrementAsync((RedisKey)counter, 1L, CommandFlags.None));
        if (counterFails)
            increment.ThrowsAsync(new RedisException("Counter unavailable"));
        else
            increment.ReturnsAsync(1L);
        var logger = new Mock<ILogger<RedisProviderCache>>();
        var logs = logger.CaptureLogMessages();
        var settings = new Mock<ISettingsRefreshService>();
        var discovery = new Mock<IDiscoveryCacheService>();
        var mappings = new Mock<IModelMappingCacheInvalidator>();
        var notifications = new Mock<INotificationRepository>();
        var announcements = new Mock<ISystemNotificationService>();
        var options = new WolverineOptions();
        options.AddGatewayCacheInvalidationSubscriptions();
        using var services = options.Services
            .AddLogging()
            .AddSingleton(logger.Object)
            .AddSingleton(redis.Object)
            .AddSingleton<IProviderCache, RedisProviderCache>()
            .AddSingleton(settings.Object)
            .AddSingleton(discovery.Object)
            .AddSingleton(mappings.Object)
            .AddSingleton(notifications.Object)
            .AddSingleton(announcements.Object)
            .AddSingleton(Mock.Of<IProviderRepository>())
            .AddSingleton(Mock.Of<IProviderKeyCredentialRepository>())
            .BuildServiceProvider(validateScopes: true);

        await DispatchAsync(new ProviderUpdated { ProviderId = 1, ChangedProperties = ["IsEnabled"] });
        await DispatchAsync(new ProviderDeleted { ProviderId = 2 });
        await DispatchAsync(new ProviderKeyCredentialCreated { ProviderId = 3, KeyId = 100 });
        await DispatchAsync(new ProviderKeyCredentialUpdated { ProviderId = 4, KeyId = 101 });
        await DispatchAsync(new ProviderKeyCredentialDeleted { ProviderId = 5, KeyId = 102 });
        await DispatchAsync(new ProviderKeyCredentialPrimaryChanged { ProviderId = 6, NewPrimaryKeyId = 103 });
        await DispatchAsync(new ProviderKeyDisabledEvent { ProviderId = 7, KeyId = 104 });
        await DispatchAsync(new ProviderKeyReenabledEvent { ProviderId = 8, KeyId = 105 });

        // Preserve the wire keys for older Gateways. No read, population, wildcard scan
        // or deletion of provider:errors:* and other shared data is permitted.
        for (var id = 1; id <= 8; id++)
        {
            RedisKey expected = $"provider:{id}";
            database.Verify(db => db.KeyDeleteAsync(expected, CommandFlags.None), Times.Once);
        }
        database.Verify(db => db.StringIncrementAsync((RedisKey)counter, 1L, CommandFlags.None),
            deleteFails ? Times.Never() : Times.Exactly(8));
        redis.Verify(connection => connection.GetDatabase(-1, null), Times.Once);
        redis.VerifyNoOtherCalls();
        database.VerifyNoOtherCalls();
        Assert.Equal(deleteFails || counterFails ? 8 : 0,
            logs.Count(log => log.Level == LogLevel.Warning && log.Exception is RedisException));

        settings.Verify(service => service.RefreshProvidersAsync(), Times.Exactly(2));
        mappings.Verify(cache => cache.InvalidateAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        discovery.Verify(cache => cache.InvalidateAllDiscoveryAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        notifications.Verify(repo => repo.CreateAsync(It.IsAny<Notification>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2));
        announcements.Verify(service => service.NotifySystemAnnouncement(
            It.IsAny<string>(), It.IsAny<NotificationSeverity>()), Times.Exactly(2));

        async Task DispatchAsync<T>(T message) where T : class
        {
            using var scope = services.CreateScope();
            var bridge = scope.ServiceProvider.GetRequiredService<WolverineHandlerBridge<T>>();
            await bridge.Handle(message, Mock.Of<IMessageContext>(), CancellationToken.None);
        }
    }
}
