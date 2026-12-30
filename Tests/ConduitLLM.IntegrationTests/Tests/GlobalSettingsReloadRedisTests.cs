using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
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
using StackExchange.Redis.Configuration;

namespace ConduitLLM.IntegrationTests.Tests;

[Trait("Category", "Integration")]
[Trait("Component", "GlobalSettings")]
public sealed class GlobalSettingsReloadRedisTests(FunctionCredentialRedisFixture fixture)
    : IClassFixture<FunctionCredentialRedisFixture>
{
    [Fact]
    public async Task ConnectionRestored_MissedEdit_ReloadsOnceAndReceivesSubsequentBroadcast()
    {
        var options = ConfigurationOptions.Parse(await fixture.GetConnectionStringAsync());
        options.ChannelPrefix = RedisChannel.Literal($"settings:{Guid.NewGuid():N}:");
        options.SharedSubscriptionConnection = false;
        var transport = new SubscriptionTransport();
        options.Tunnel = transport;
        using var connection = await ConnectionMultiplexer.ConnectAsync(options);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var original = new RoutingDefaultsDto();
        var current = original;
        await using var replica = new Replica(connection.GetSubscriber(), () => Volatile.Read(ref current));
        await replica.Cache.StartAsync(deadline.Token);
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.ConnectionFailed += (_, failure) =>
        {
            if (failure.ConnectionType == ConnectionType.Subscription)
                disconnected.TrySetResult();
        };

        try
        {
            transport.Disconnect();
            await disconnected.Task.WaitAsync(deadline.Token);
            Volatile.Write(ref current, original with { ChatRoutingEnabled = false, MappingPriority = 17 });
            // PUBLISH still uses the healthy interactive socket. Redis cannot replay
            // the message that this replica missed on its disconnected subscription.
            await replica.Cache.PublishReloadAsync("missed").WaitAsync(deadline.Token);
            Assert.Equal(original, replica.Cache.GetRoutingDefaults());
        }
        finally
        {
            transport.Reconnect();
        }

        while (replica.Cache.GetRoutingDefaults() != current)
            await Task.Delay(20, deadline.Token);
        Assert.False(replica.Deliveries.Reader.TryRead(out _));
        replica.Repository.Verify(r => r.ListAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));

        Volatile.Write(ref current, current with { ChatRoutingEnabled = true });
        await replica.Cache.PublishReloadAsync("next").WaitAsync(deadline.Token);
        Assert.Equal("next", await replica.Deliveries.Reader.ReadAsync(deadline.Token));
        Assert.Equal(current, replica.Cache.GetRoutingDefaults());
        replica.Repository.Verify(r => r.ListAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
    }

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

    // Interrupt only this multiplexer. The fixture may be shared with other tests.
    private sealed class SubscriptionTransport : Tunnel
    {
        private readonly TaskCompletionSource _resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Socket? _subscription;
        private volatile bool _paused;

        public override async ValueTask BeforeSocketConnectAsync(EndPoint endpoint, ConnectionType connectionType,
            Socket? socket, CancellationToken cancellationToken)
        {
            if (connectionType != ConnectionType.Subscription)
                return;
            if (_paused)
                await _resume.Task.WaitAsync(cancellationToken);
            Volatile.Write(ref _subscription, socket);
        }

        public void Disconnect()
        {
            _paused = true;
            var socket = Volatile.Read(ref _subscription);
            Assert.NotNull(socket);
            socket.Shutdown(SocketShutdown.Both);
        }

        public void Reconnect() => _resume.TrySetResult();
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
            var wrappers = new ConcurrentDictionary<Action<RedisChannel, RedisValue>, Action<RedisChannel, RedisValue>>();
            var subscriber = new Mock<ISubscriber>(MockBehavior.Strict);
            subscriber.Setup(s => s.SubscribeAsync(It.IsAny<RedisChannel>(),
                    It.IsAny<Action<RedisChannel, RedisValue>>(), CommandFlags.None))
                .Returns((RedisChannel channel, Action<RedisChannel, RedisValue> callback, CommandFlags flags) =>
                    redis.SubscribeAsync(channel, wrappers.GetOrAdd(callback, handler => (received, value) =>
                    {
                        handler(received, value);
                        Deliveries.Writer.TryWrite(value.ToString());
                    }), flags));
            subscriber.Setup(s => s.PublishAsync(It.IsAny<RedisChannel>(), It.IsAny<RedisValue>(), CommandFlags.None))
                .Returns((RedisChannel channel, RedisValue value, CommandFlags flags) => redis.PublishAsync(channel, value, flags));
            subscriber.Setup(s => s.UnsubscribeAsync(It.IsAny<RedisChannel>(),
                    It.IsAny<Action<RedisChannel, RedisValue>>(), CommandFlags.None))
                .Returns((RedisChannel channel, Action<RedisChannel, RedisValue> callback, CommandFlags flags) =>
                    redis.UnsubscribeAsync(channel, wrappers[callback], flags));
            var connection = new Mock<IConnectionMultiplexer>(MockBehavior.Strict);
            connection.Setup(m => m.GetSubscriber(It.IsAny<object>())).Returns(subscriber.Object);
            connection.SetupAdd(m => m.ConnectionFailed += It.IsAny<EventHandler<ConnectionFailedEventArgs>>())
                .Callback<EventHandler<ConnectionFailedEventArgs>>(handler => redis.Multiplexer.ConnectionFailed += handler);
            connection.SetupRemove(m => m.ConnectionFailed -= It.IsAny<EventHandler<ConnectionFailedEventArgs>>())
                .Callback<EventHandler<ConnectionFailedEventArgs>>(handler => redis.Multiplexer.ConnectionFailed -= handler);
            connection.SetupAdd(m => m.ConnectionRestored += It.IsAny<EventHandler<ConnectionFailedEventArgs>>())
                .Callback<EventHandler<ConnectionFailedEventArgs>>(handler => redis.Multiplexer.ConnectionRestored += handler);
            connection.SetupRemove(m => m.ConnectionRestored -= It.IsAny<EventHandler<ConnectionFailedEventArgs>>())
                .Callback<EventHandler<ConnectionFailedEventArgs>>(handler => redis.Multiplexer.ConnectionRestored -= handler);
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
