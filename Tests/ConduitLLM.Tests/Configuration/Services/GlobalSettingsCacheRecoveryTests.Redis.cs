#nullable enable

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Services;

using Microsoft.Extensions.Logging;

using Moq;

using StackExchange.Redis;

namespace ConduitLLM.Tests.Configuration.Services;

public sealed partial class GlobalSettingsCacheRecoveryTests
{
    [Fact]
    public async Task Reconnect_FailureCallbackArrivesAfterRestoreWasProcessed_ReloadsMissedEdit()
    {
        var redis = new ReloadSubscription();
        await using var fixture = new Fixture(redis.Connection.Object);
        fixture.Load = (attempt, _) =>
        {
            if (attempt == 1)
            {
                // The startup query already has its snapshot when the connection comes back.
                // Queue the restore before the worker starts so it consumes the signal
                // synchronously before StartAsync returns, with both versions still equal.
                redis.Restore();
                return Task.FromResult(Settings(17, false));
            }
            return Task.FromResult(Settings(23, true));
        };
        await fixture.Service.StartAsync(default);
        Assert.Equal(0, fixture.Clock.TimerCount);
        Assert.Equal(17, await fixture.Service.GetMaxAgenticIterationsAsync());

        redis.Disconnect(); // Delayed failure callback, with no further restore or broadcast.
        fixture.Clock.Advance(await fixture.Clock.NextDelayAsync());

        await AssertSettingsEventuallyAsync(fixture.Service, 23, true);
        Assert.Equal(2, fixture.ListCalls);
        Assert.Single(redis.Callbacks);
    }

    [Fact]
    public async Task StartAsync_SubscriptionUnavailable_RetriesWithoutPollingSqlThenReadsMissedEdit()
    {
        var redis = new ReloadSubscription { FailuresRemaining = 2 };
        await using var fixture = new Fixture(redis.Connection.Object);
        await fixture.Service.StartAsync(default);
        fixture.Load = (_, _) => Task.FromResult(Settings(23, true));

        fixture.Clock.Advance(await fixture.Clock.NextDelayAsync());
        var next = await fixture.Clock.NextDelayAsync();
        Assert.Equal(TimeSpan.FromSeconds(2), next);
        Assert.Equal(1, fixture.ListCalls);
        Assert.Equal(17, await fixture.Service.GetMaxAgenticIterationsAsync());

        // No connection or reload event follows a failed subscription on a healthy connection.
        fixture.Clock.Advance(next);
        await AssertSettingsEventuallyAsync(fixture.Service, 23, true);
        Assert.Equal(2, fixture.ListCalls);
        Assert.Equal(3, redis.Attempts);
        Assert.Single(redis.Callbacks);
        fixture.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(2, fixture.ListCalls);
    }

    [Fact]
    public async Task StartAsync_RestoredDuringSubscriptionRetry_OnlyReadsOneCatchUpSnapshot()
    {
        var redis = new ReloadSubscription { FailuresRemaining = 1 };
        await using var fixture = new Fixture(redis.Connection.Object);
        await fixture.Service.StartAsync(default);
        redis.Disconnect();
        redis.BeforeSubscribe = () =>
        {
            redis.Restore();
            return Task.CompletedTask;
        };
        fixture.Load = (_, _) => Task.FromResult(Settings(27, true));
        fixture.Clock.Advance(await fixture.Clock.NextDelayAsync());
        await AssertSettingsEventuallyAsync(fixture.Service, 27, true);

        // A second outage needs its own full read even if it follows the first immediately.
        redis.Disconnect();
        redis.Restore();
        fixture.Load = (_, _) => Task.FromResult(Settings(31, false));
        fixture.Clock.Advance(await fixture.Clock.NextDelayAsync());
        await AssertSettingsEventuallyAsync(fixture.Service, 31, false);
        await fixture.Service.StopAsync(default);
        Assert.Equal(2, fixture.Clock.TimerCount);
        Assert.Equal(3, redis.Attempts);
        Assert.Equal(3, fixture.ListCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reconnect_DuplicateSignalsAndDatabaseOutage_RetriesOnlyMissingSnapshot(bool interveningReload)
    {
        var redis = new ReloadSubscription();
        var logger = new Mock<ILogger<GlobalSettingsCacheService>>();
        await using var fixture = new Fixture(redis.Connection.Object, logger.Object);
        await fixture.Service.StartAsync(default);
        fixture.Load = (attempt, _) => attempt == 2
            ? Task.FromException<IReadOnlyList<GlobalSetting>>(new TimeoutException())
            : Task.FromResult(Settings(23, true));

        redis.Disconnect();
        redis.Restore();
        redis.Restore();
        fixture.Clock.Advance(await fixture.Clock.NextDelayAsync());
        var retry = await fixture.Clock.NextDelayAsync();
        Assert.Equal(17, await fixture.Service.GetMaxAgenticIterationsAsync());
        Assert.Equal(2, fixture.ListCalls);
        Assert.Single(redis.Callbacks);
        if (interveningReload)
        {
            Assert.Single(redis.Callbacks)(ReloadSubscription.Channel, "edit");
            await AssertSettingsEventuallyAsync(fixture.Service, 23, true);
        }
        fixture.Clock.Advance(retry);
        await EventuallyAsync(() => Task.FromResult(logger.Invocations.Any(i => i.Method.Name == "Log" &&
            i.Arguments[2]?.ToString() == "Global settings reload subscription and snapshot recovered")));
        await AssertSettingsEventuallyAsync(fixture.Service, 23, true);
        Assert.Equal(3, fixture.ListCalls);
        Assert.Equal(2, redis.Attempts);
        Assert.Single(redis.Callbacks);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reconnect_EditDuringCatchUp_ObservesBroadcastOrAnotherOutage(bool broadcast)
    {
        var redis = new ReloadSubscription();
        await using var fixture = new Fixture(redis.Connection.Object);
        await fixture.Service.StartAsync(default);
        var entered = Signal();
        var release = Signal();
        fixture.Load = async (attempt, _) =>
        {
            if (attempt != 2)
                return Settings(37, true);
            entered.TrySetResult();
            await release.Task;
            return Settings(23, false);
        };

        redis.Disconnect();
        redis.Restore();
        fixture.Clock.Advance(await fixture.Clock.NextDelayAsync());
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            redis.Restore(); // Duplicate while the first read is in flight.
            if (broadcast)
                Assert.Single(redis.Callbacks)(ReloadSubscription.Channel, "concurrent-edit");
            else
            {
                redis.Disconnect();
                redis.Restore();
            }
            Assert.Equal(17, await fixture.Service.GetMaxAgenticIterationsAsync());
        }
        finally { release.TrySetResult(); }

        if (!broadcast)
            fixture.Clock.Advance(await fixture.Clock.NextDelayAsync());
        await AssertSettingsEventuallyAsync(fixture.Service, 37, true);
        Assert.Equal(1, fixture.MaximumActiveCalls);
        Assert.Equal(3, fixture.ListCalls);
        Assert.Equal(broadcast ? 1 : 2, fixture.Clock.TimerCount);
        Assert.Single(redis.Callbacks);
    }

    [Fact]
    public async Task StopAsync_DuringResubscription_DrainsLateCallbackAndIgnoresFurtherSignals()
    {
        var redis = new ReloadSubscription();
        await using var fixture = new Fixture(redis.Connection.Object);
        await fixture.Service.StartAsync(default);
        var entered = Signal();
        var release = Signal();
        redis.BeforeSubscribe = async () =>
        {
            entered.TrySetResult();
            await release.Task;
        };
        redis.Disconnect();
        redis.Restore();
        fixture.Clock.Advance(await fixture.Clock.NextDelayAsync());
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var stopping = fixture.Service.StopAsync(default);
        try { Assert.False(stopping.IsCompleted); }
        finally { release.TrySetResult(); }
        await stopping.WaitAsync(TimeSpan.FromSeconds(5));

        redis.Disconnect();
        redis.Restore();
        fixture.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Empty(redis.Callbacks);
        Assert.Equal(1, fixture.ListCalls);
        Assert.Equal(0, (await fixture.Service.GetCacheStatsAsync()).EntryCount);
        redis.Connection.VerifyRemove(c => c.ConnectionRestored -= It.IsAny<EventHandler<ConnectionFailedEventArgs>>(), Times.Once);
        redis.Connection.VerifyRemove(c => c.ConnectionFailed -= It.IsAny<EventHandler<ConnectionFailedEventArgs>>(), Times.Once);
    }

    private sealed class ReloadSubscription
    {
        public static readonly RedisChannel Channel = RedisChannel.Literal("conduit:global-settings:reload");
        public Mock<IConnectionMultiplexer> Connection { get; } = new();
        public List<Action<RedisChannel, RedisValue>> Callbacks { get; } = [];
        public int Attempts { get; private set; }
        public int FailuresRemaining { get; set; }
        public Func<Task> BeforeSubscribe { get; set; } = () => Task.CompletedTask;

        public ReloadSubscription()
        {
            var subscriber = new Mock<ISubscriber>(MockBehavior.Strict);
            Connection.Setup(c => c.GetSubscriber(It.IsAny<object>())).Returns(subscriber.Object);
            subscriber.Setup(s => s.SubscribeAsync(Channel, It.IsAny<Action<RedisChannel, RedisValue>>(), CommandFlags.None))
                .Returns(async (RedisChannel _, Action<RedisChannel, RedisValue> callback, CommandFlags _) =>
                {
                    Attempts++;
                    await BeforeSubscribe();
                    // The client registers the local callback before waiting for the server.
                    Callbacks.Add(callback);
                    if (FailuresRemaining > 0)
                    {
                        FailuresRemaining--;
                        throw new TimeoutException();
                    }
                });
            subscriber.Setup(s => s.UnsubscribeAsync(Channel, It.IsAny<Action<RedisChannel, RedisValue>>(), CommandFlags.None))
                .Callback<RedisChannel, Action<RedisChannel, RedisValue>, CommandFlags>((_, callback, _) => Callbacks.Remove(callback))
                .Returns(Task.CompletedTask);
        }

        public void Disconnect() => Connection.Raise(c => c.ConnectionFailed += null,
            Event(ConnectionFailureType.SocketClosed));

        public void Restore() => Connection.Raise(c => c.ConnectionRestored += null, Event(ConnectionFailureType.None));

        private ConnectionFailedEventArgs Event(ConnectionFailureType failure) =>
            new(Connection.Object, new System.Net.DnsEndPoint("localhost", 6379), ConnectionType.Subscription,
                failure, new IOException("Synthetic connection interruption"), "test");
    }
}
