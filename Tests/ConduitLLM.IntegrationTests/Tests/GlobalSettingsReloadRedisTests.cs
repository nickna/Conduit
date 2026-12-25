using System.Threading.Channels;

using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Configuration.Services;
using ConduitLLM.Core.Consumers;
using ConduitLLM.Core.Events;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Moq;

using StackExchange.Redis;

namespace ConduitLLM.IntegrationTests.Tests;

[Trait("Category", "Integration")]
[Trait("Component", "GlobalSettings")]
public sealed class GlobalSettingsReloadRedisTests(FunctionCredentialRedisFixture fixture)
    : IClassFixture<FunctionCredentialRedisFixture>
{
    [Fact]
    public async Task HandleAsync_ReversedNotificationsAndRedelivery_ReloadEachReplicaOncePerCommit()
    {
        var options = ConfigurationOptions.Parse(await fixture.GetConnectionStringAsync());
        options.ChannelPrefix = RedisChannel.Literal($"settings:{Guid.NewGuid():N}:");
        using var first = await ConnectionMultiplexer.ConnectAsync(options);
        using var second = await ConnectionMultiplexer.ConnectAsync(options);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var current = new RoutingDefaultsDto();
        await using var admin = new Replica(first.GetSubscriber(), () => Volatile.Read(ref current));
        await using var gateway = new Replica(second.GetSubscriber(), () => Volatile.Read(ref current));
        await admin.Cache.StartAsync(deadline.Token);
        await gateway.Cache.StartAsync(deadline.Token);
        var handler = new GlobalSettingCacheInvalidationHandler(admin.Cache,
            NullLogger<GlobalSettingCacheInvalidationHandler>.Instance);
        var context = Mock.Of<IEventContext>();

        async Task DeliverAsync(GlobalSettingChanged change, int expectedReads)
        {
            await handler.HandleAsync(change, context).WaitAsync(deadline.Token);
            foreach (var replica in new[] { admin, gateway })
            {
                Assert.Equal(change.ReloadRequestId, await replica.Deliveries.Reader.ReadAsync(deadline.Token));
                Assert.Equal(current, replica.Cache.GetRoutingDefaults());
                replica.Repository.Verify(r => r.ListAsync(It.IsAny<CancellationToken>()), Times.Exactly(expectedReads));
            }
        }

        var commit = Guid.NewGuid();
        var policy = new GlobalSettingChanged { SettingKey = RoutingDefaultsDto.DefaultsKey, CommitId = commit };
        var toggle = new GlobalSettingChanged { SettingKey = RoutingDefaultsDto.SwitchKey, CommitId = commit };
        Volatile.Write(ref current, current with { ChatRoutingEnabled = false, MappingPriority = 17 });
        await DeliverAsync(toggle, 2); // Startup plus the first committed change.
        await DeliverAsync(policy, 2);
        await DeliverAsync(toggle, 2);

        Volatile.Write(ref current, current with { ChatRoutingEnabled = true });
        await DeliverAsync(new GlobalSettingChanged { SettingKey = RoutingDefaultsDto.SwitchKey }, 3);
        await DeliverAsync(policy, 3);
    }

    private sealed class Replica : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        public GlobalSettingsCacheService Cache { get; }
        public Mock<IGlobalSettingRepository> Repository { get; } = new();
        public Channel<string> Deliveries { get; } = Channel.CreateUnbounded<string>();

        public Replica(ISubscriber redis, Func<RoutingDefaultsDto> read)
        {
            Repository.Setup(r => r.ListAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() =>
            {
                var snapshot = read();
                return new GlobalSetting[]
                {
                    new() { Key = RoutingDefaultsDto.DefaultsKey, Value = snapshot.SerializePolicy() },
                    new() { Key = RoutingDefaultsDto.SwitchKey, Value = snapshot.ChatRoutingEnabled.ToString() }
                };
            });
            _services = new ServiceCollection().AddSingleton(Repository.Object).BuildServiceProvider();

            // Forward every operation to Redis. With one delivery at a time and a completed
            // repository task, even a suppressed duplicate has a deterministic callback boundary.
            var subscriber = new Mock<ISubscriber>(MockBehavior.Strict);
            subscriber.Setup(s => s.SubscribeAsync(It.IsAny<RedisChannel>(),
                    It.IsAny<Action<RedisChannel, RedisValue>>(), CommandFlags.None))
                .Returns((RedisChannel channel, Action<RedisChannel, RedisValue> callback, CommandFlags flags) =>
                    redis.SubscribeAsync(channel, (received, value) =>
                    {
                        callback(received, value);
                        Deliveries.Writer.TryWrite(value.ToString());
                    }, flags));
            subscriber.Setup(s => s.PublishAsync(It.IsAny<RedisChannel>(), It.IsAny<RedisValue>(), CommandFlags.None))
                .Returns((RedisChannel channel, RedisValue value, CommandFlags flags) => redis.PublishAsync(channel, value, flags));
            subscriber.Setup(s => s.UnsubscribeAsync(It.IsAny<RedisChannel>(), null, CommandFlags.None))
                .Returns((RedisChannel channel, Action<RedisChannel, RedisValue>? callback, CommandFlags flags) =>
                    redis.UnsubscribeAsync(channel, callback, flags));
            var connection = new Mock<IConnectionMultiplexer>(MockBehavior.Strict);
            connection.Setup(m => m.GetSubscriber(It.IsAny<object>())).Returns(subscriber.Object);
            Cache = new GlobalSettingsCacheService(_services.GetRequiredService<IServiceScopeFactory>(),
                NullLogger<GlobalSettingsCacheService>.Instance, connection.Object);
        }

        public async ValueTask DisposeAsync()
        {
            try { await Cache.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)); }
            finally { await _services.DisposeAsync(); }
        }
    }
}
