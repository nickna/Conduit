using System.Net;
using System.Text.Json;
using ConduitLLM.Configuration.Constants;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Gateway.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using StackExchange.Redis;
using StackExchange.Redis.KeyspaceIsolation;

namespace ConduitLLM.Tests.Gateway.Services;

public sealed class RedisModelCostCacheTests
{
    private static readonly RedisChannel SingleChannel = RedisChannel.Literal(CacheKeys.ModelCost.InvalidationChannel);
    private static readonly RedisChannel BatchChannel = RedisChannel.Literal(CacheKeys.ModelCost.BatchInvalidationChannel);

    [Fact]
    public async Task IdInvalidationReadsBothLegacyShapesAndLeavesUnrelatedEntriesAloneAsync()
    {
        var redis = new RedisFixture();
        redis.Entries[CacheKeys.ModelCost.ByPattern("incomplete")] = "{";
        redis.Entries[CacheKeys.ModelCost.ByPattern("cached")] =
            """{"Id":7,"ParsedPricingConfiguration":{"Rates":{"720p_5":0.25}}}""";
        redis.Entries[CacheKeys.ModelCost.ByModelId("direct")] =
            """{"id":7,"pricingModel":1,"pricingConfiguration":"{}"}""";
        redis.Entries[CacheKeys.ModelCost.ById(8)] = """{"Id":8}""";
        redis.Entries["modelcost:unrelated"] = """{"Id":7}""";
        redis.Entries["costs:generation:modelcost:id:7"] = """{"Id":7}""";
        using var cache = redis.CreateCache();

        await cache.InvalidateModelCostAsync(7);

        Assert.False(redis.Entries.ContainsKey(CacheKeys.ModelCost.ByPattern("cached")));
        Assert.False(redis.Entries.ContainsKey(CacheKeys.ModelCost.ByModelId("direct")));
        Assert.True(redis.Entries.ContainsKey(CacheKeys.ModelCost.ByPattern("incomplete")));
        Assert.True(redis.Entries.ContainsKey(CacheKeys.ModelCost.ById(8)));
        Assert.True(redis.Entries.ContainsKey("modelcost:unrelated"));
        Assert.True(redis.Entries.ContainsKey("costs:generation:modelcost:id:7"));
        Assert.Empty(redis.Published);
    }

    [Fact]
    public async Task IdInvalidationScansEveryPrimaryAndSkipsReplicasAsync()
    {
        var redis = new RedisFixture();
        var replica = new Mock<IServer>(MockBehavior.Strict);
        replica.SetupGet(server => server.IsReplica).Returns(true);
        var second = new Mock<IServer>();
        RedisKey alias = CacheKeys.ModelCost.ByPattern("second-primary");
        redis.Entries[alias] = """{"Id":7}""";
        second.Setup(server => server.KeysAsync(7, "modelcost:pattern:*", It.IsAny<int>(), It.IsAny<long>(),
            It.IsAny<int>(), It.IsAny<CommandFlags>())).Returns(new[] { alias }.ToAsyncEnumerable());
        using var cache = redis.CreateCache();
        redis.Connection.Setup(c => c.GetServers()).Returns([redis.Server.Object, replica.Object, second.Object]);
        redis.Server.Setup(server => server.KeysAsync(7, "modelcost:pattern:*", It.IsAny<int>(), It.IsAny<long>(),
            It.IsAny<int>(), It.IsAny<CommandFlags>())).Returns(AsyncEnumerable.Empty<RedisKey>());

        await cache.InvalidateModelCostsAsync(new HashSet<int> { 7 });

        Assert.Empty(redis.Entries);
        Assert.Empty(redis.Published);
    }

    [Fact]
    public async Task QueuedIdsUseOneScanWithoutPublishingToOlderGatewaysAsync()
    {
        var redis = new RedisFixture();
        redis.Entries[CacheKeys.ModelCost.ById(7)] = """{"Id":7}""";
        redis.Entries[CacheKeys.ModelCost.ByPattern("alias")] = """{"Id":8}""";
        using var cache = redis.CreateCache();

        await cache.InvalidateModelCostsAsync(new HashSet<int> { 7, 8 });

        Assert.Empty(redis.Entries);
        Assert.Equal(1, redis.Scans);
        Assert.Empty(redis.Published);
        Assert.Equal(2, (await cache.GetStatsAsync()).InvalidationCount);
    }

    [Fact]
    public async Task QueuedIdsPropagateTransientReadFailuresButSkipNonStringKeysAsync()
    {
        var redis = new RedisFixture();
        RedisKey unrelated = CacheKeys.ModelCost.ByPattern("unrelated");
        RedisKey alias = CacheKeys.ModelCost.ByPattern("alias");
        redis.Entries[CacheKeys.ModelCost.ById(7)] = """{"Id":7}""";
        redis.Entries[unrelated] = RedisValue.EmptyString;
        redis.Entries[alias] = """{"Id":8}""";
        using var cache = redis.CreateCache();
        redis.Database.Setup(db => db.StringGetAsync(unrelated, CommandFlags.None))
            .ThrowsAsync(new RedisServerException(RedisErrorKind.WrongType, CommandFlags.None, "WRONGTYPE not a string"));
        var retry = new RedisServerException(RedisErrorKind.TryAgain, CommandFlags.None, "TRYAGAIN later");
        redis.Database.SetupSequence(db => db.StringGetAsync(alias, CommandFlags.None))
            .ThrowsAsync(retry).ReturnsAsync(redis.Entries[alias]);
        var ids = new HashSet<int> { 7, 8 };

        Assert.Same(retry, await Assert.ThrowsAsync<RedisServerException>(() => cache.InvalidateModelCostsAsync(ids)));
        await cache.InvalidateModelCostsAsync(ids);

        Assert.Equal(unrelated, Assert.Single(redis.Entries).Key);
        Assert.Equal(2, redis.Scans);
        Assert.Equal(2, (await cache.GetStatsAsync()).InvalidationCount);
        Assert.Empty(redis.Published);
    }

    [Fact]
    public async Task DirectAndSubscribedInvalidationsAreBestEffortOnReadFailureAsync()
    {
        var redis = new RedisFixture();
        RedisKey key = CacheKeys.ModelCost.ById(7);
        redis.Entries[key] = """{"Id":7}""";
        using var cache = redis.CreateCache();
        redis.Database.Setup(db => db.StringGetAsync(key, CommandFlags.None))
            .ThrowsAsync(new TimeoutException("Redis read timed out"));

        await cache.InvalidateModelCostAsync(7);
        redis.Handlers[SingleChannel](SingleChannel, "7");
        redis.Handlers[BatchChannel](BatchChannel, """{"CostIds":["7"]}""");

        Assert.Equal(3, redis.Scans);
        Assert.Single(redis.Entries);
        Assert.Empty(redis.Published);
    }

    [Fact]
    public async Task LocalBatchScansOnceAndPublishesTheLegacyEnvelopeOnceAsync()
    {
        var redis = new RedisFixture();
        redis.Entries[CacheKeys.ModelCost.ById(7)] = """{"Id":7}""";
        redis.Entries[CacheKeys.ModelCost.ByPattern("other")] = """{"Id":8}""";
        redis.Entries[CacheKeys.ModelCost.ByPattern("alias")] = """{"Id":9}""";
        using var cache = redis.CreateCache();
        var result = await cache.InvalidateBatchAsync(
        [
            new() { EntityType = "ModelCost", EntityId = "7" },
            new() { EntityType = "ModelCost", EntityId = "8" },
            new() { EntityType = "ModelCost", EntityId = "ALIAS" },
            new() { EntityType = "VirtualKey", EntityId = "unrelated" }
        ]);

        Assert.True(result.Success, result.Error);
        Assert.Equal(3, result.ProcessedCount);
        Assert.Empty(redis.Entries);
        Assert.Equal(1, redis.Scans);
        var (channel, message) = Assert.Single(redis.Published);
        Assert.Equal(BatchChannel, channel);
        using var json = JsonDocument.Parse(message.ToString());
        Assert.Equal(new[] { "7", "8", "ALIAS" },
            json.RootElement.GetProperty("CostIds").EnumerateArray().Select(id => id.GetString()));
        Assert.Equal(DateTimeKind.Utc, json.RootElement.GetProperty("Timestamp").GetDateTime().Kind);
    }

    [Fact]
    public void ReceivedMessagesInvalidateWithoutRebroadcastAndDisposeRemovesHandlers()
    {
        var redis = new RedisFixture();
        redis.Entries[CacheKeys.ModelCost.ById(7)] = """{"Id":7}""";
        redis.Entries[CacheKeys.ModelCost.ById(8)] = """{"Id":8}""";
        redis.Entries[CacheKeys.ModelCost.ByPattern("alias")] = """{"Id":9}""";
        using var cache = redis.CreateCache();
        var single = redis.Handlers[SingleChannel];
        var batch = redis.Handlers[BatchChannel];
        single(SingleChannel, "7");
        Assert.False(redis.Entries.ContainsKey(CacheKeys.ModelCost.ById(7)));
        batch(BatchChannel, """{"costIds":["8","Alias"]}""");
        Assert.Empty(redis.Entries);
        Assert.Empty(redis.Published);

        cache.Dispose();
        Assert.Empty(redis.Handlers);
        redis.Entries[CacheKeys.ModelCost.ById(7)] = """{"Id":7}""";
        single(SingleChannel, "7");
        batch(BatchChannel, """{"CostIds":["7"]}""");
        Assert.Single(redis.Entries);
    }

    [Fact]
    public void SubscriptionFailureReleasesEarlierHandler()
    {
        var redis = new RedisFixture();
        Assert.Throws<InvalidOperationException>(() => redis.CreateCache(failBatchSubscription: true));
        Assert.Empty(redis.Handlers);
    }

    [Fact]
    public async Task PatternAndBulkInvalidationRespectLegacyNamespaceAndExposeExistingStatsAsync()
    {
        var redis = new RedisFixture();
        redis.Entries[CacheKeys.ModelCost.ByPattern("a")] = """{"Id":7}""";
        redis.Entries[CacheKeys.ModelCost.ByModelId("a-v2")] = """{"Id":7}""";
        redis.Entries[CacheKeys.ModelCost.ByModelId("other")] = """{"Id":8}""";
        redis.Entries[CacheKeys.ModelCost.ById(8)] = """{"Id":8}""";
        redis.Entries[CacheKeys.Stats.PatternMatches()] = 9;
        using var cache = redis.CreateCache();

        await cache.InvalidateModelCostByPatternAsync("A");

        Assert.False(redis.Entries.ContainsKey(CacheKeys.ModelCost.ByPattern("a")));
        Assert.False(redis.Entries.ContainsKey(CacheKeys.ModelCost.ByModelId("a-v2")));
        Assert.True(redis.Entries.ContainsKey(CacheKeys.ModelCost.ByModelId("other")));
        Assert.True(redis.Entries.ContainsKey(CacheKeys.ModelCost.ById(8)));
        var stats = await cache.GetStatsAsync();
        Assert.Equal(2, stats.EntryCount);
        Assert.Equal(1, stats.InvalidationCount);
        Assert.Equal(9, stats.PatternMatchCount);
        await cache.ClearAllModelCostsAsync();
        Assert.Equal(CacheKeys.Stats.PatternMatches(), Assert.Single(redis.Entries).Key.ToString());
    }

    [SkippableFact]
    public async Task RedisLegacyBatchDeliveryDeletesAliasAndDoesNotEchoAsync()
    {
        var configuration = Environment.GetEnvironmentVariable("CONDUIT_CACHE_TEST_REDIS");
        Skip.If(string.IsNullOrWhiteSpace(configuration), "Set CONDUIT_CACHE_TEST_REDIS for Redis contracts.");
        var prefix = $"test:modelcost:{Guid.NewGuid():N}:";
        var options = ConfigurationOptions.Parse(configuration!);
        options.ChannelPrefix = RedisChannel.Literal(prefix);
        await using var connection = await ConnectionMultiplexer.ConnectAsync(options);
        // Isolate both the physical data and all pub/sub channels, including cache statistics.
        var database = connection.GetDatabase().WithKeyPrefix(prefix);
        var subscriber = connection.GetSubscriber();
        var scoped = new Mock<IConnectionMultiplexer>();
        scoped.Setup(value => value.GetDatabase(It.IsAny<int>(), It.IsAny<object>())).Returns(database);
        scoped.Setup(value => value.GetSubscriber(It.IsAny<object>())).Returns(subscriber);
        var key = CacheKeys.ModelCost.ByPattern("alias");
        var observer = await subscriber.SubscribeAsync(BatchChannel);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            using var cache = new RedisModelCostCache(scoped.Object, NullLogger<RedisModelCostCache>.Instance);
            await database.StringSetAsync(key, """{"Id":7}""", TimeSpan.FromMinutes(1));
            const string message = """{"CostIds":["Alias"]}""";
            await subscriber.PublishAsync(BatchChannel, message);
            Assert.Equal(message, (await observer.ReadAsync(timeout.Token)).Message.ToString());
            while (await database.KeyExistsAsync(key))
                await Task.Delay(10, timeout.Token);

            // The next observed message should be our own marker.
            await subscriber.PublishAsync(BatchChannel, "{}");
            Assert.Equal("{}", (await observer.ReadAsync(timeout.Token)).Message.ToString());
        }
        finally
        {
            await observer.UnsubscribeAsync();
            await database.KeyDeleteAsync([key, CacheKeys.Stats.ResetTime(CacheKeys.Stats.ModelCostService),
                CacheKeys.Stats.Invalidations(CacheKeys.Stats.ModelCostService)]);
        }
    }

    private sealed class RedisFixture
    {
        public readonly Mock<IConnectionMultiplexer> Connection = new();
        public readonly Mock<IServer> Server = new();
        public readonly Mock<IDatabase> Database = new();
        public readonly Dictionary<RedisKey, RedisValue> Entries = new();
        public readonly Dictionary<RedisChannel, Action<RedisChannel, RedisValue>> Handlers = new();
        public readonly List<(RedisChannel, RedisValue)> Published = [];
        public int Scans { get; private set; }

        public RedisModelCostCache CreateCache(bool failBatchSubscription = false)
        {
            var endpoint = new DnsEndPoint("localhost", 6379);
            var connection = Connection;
            var server = Server;
            var subscriber = new Mock<ISubscriber>();
            var batch = new Mock<IBatch>();
            connection.Setup(c => c.GetDatabase(It.IsAny<int>(), It.IsAny<object>())).Returns(Database.Object);
            connection.Setup(c => c.GetEndPoints(It.IsAny<bool>())).Returns([endpoint]);
            connection.Setup(c => c.GetServers()).Returns([server.Object]);
            connection.Setup(c => c.GetServer(endpoint, It.IsAny<object>())).Returns(server.Object);
            connection.Setup(c => c.GetSubscriber(It.IsAny<object>())).Returns(subscriber.Object);
            Database.SetupGet(d => d.Multiplexer).Returns(connection.Object);
            Database.SetupGet(d => d.Database).Returns(7);
            server.SetupGet(s => s.IsConnected).Returns(true);
            server.Setup(s => s.KeysAsync(7, "modelcost:pattern:*", It.IsAny<int>(), It.IsAny<long>(),
                    It.IsAny<int>(), It.IsAny<CommandFlags>()))
                .Returns(() =>
                {
                    Scans++;
                    return Entries.Keys.Where(key => key.ToString().StartsWith(CacheKeys.ModelCost.PatternPrefix,
                        StringComparison.Ordinal)).ToArray().ToAsyncEnumerable();
                });
            server.Setup(s => s.Keys(7, It.IsAny<RedisValue>(), It.IsAny<int>(), It.IsAny<long>(),
                    It.IsAny<int>(), It.IsAny<CommandFlags>()))
                .Returns((int _, RedisValue pattern, int _, long _, int _, CommandFlags _) =>
                {
                    Scans++;
                    var prefix = pattern.ToString().TrimEnd('*');
                    return Entries.Keys.Where(key => key.ToString().StartsWith(prefix, StringComparison.Ordinal)).ToArray();
                });
            Database.Setup(d => d.CreateBatch(It.IsAny<object>())).Returns(batch.Object);
            Database.Setup(d => d.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
                .Returns((RedisKey key, CommandFlags _) => Task.FromResult(Entries.GetValueOrDefault(key)));
            Database.Setup(d => d.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
                .Returns((RedisKey key, CommandFlags _) => Task.FromResult(Entries.Remove(key)));
            batch.Setup(b => b.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
                .Returns((RedisKey key, CommandFlags _) => Task.FromResult(Entries.Remove(key)));
            subscriber.Setup(s => s.Subscribe(It.IsAny<RedisChannel>(),
                    It.IsAny<Action<RedisChannel, RedisValue>>(), It.IsAny<CommandFlags>()))
                .Callback<RedisChannel, Action<RedisChannel, RedisValue>, CommandFlags>((channel, handler, _) =>
                {
                    if (failBatchSubscription && channel == BatchChannel)
                        throw new InvalidOperationException("Subscription failed.");
                    Handlers.Add(channel, handler);
                });
            subscriber.Setup(s => s.Unsubscribe(It.IsAny<RedisChannel>(),
                    It.IsAny<Action<RedisChannel, RedisValue>>(), It.IsAny<CommandFlags>()))
                .Callback<RedisChannel, Action<RedisChannel, RedisValue>, CommandFlags>((channel, handler, _) =>
                {
                    if (Handlers.TryGetValue(channel, out var registered) && registered == handler)
                        Handlers.Remove(channel);
                });
            subscriber.Setup(s => s.PublishAsync(It.IsAny<RedisChannel>(), It.IsAny<RedisValue>(), It.IsAny<CommandFlags>()))
                .Callback<RedisChannel, RedisValue, CommandFlags>((channel, message, _) => Published.Add((channel, message)))
                .ReturnsAsync(1L);
            return new RedisModelCostCache(connection.Object, NullLogger<RedisModelCostCache>.Instance);
        }
    }
}
