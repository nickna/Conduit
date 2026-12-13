using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using ConduitLLM.Configuration.Constants;

namespace ConduitLLM.Core.Services;

/// <summary>
/// Base class for Redis-backed cache services providing common infrastructure:
/// stats tracking, key scanning, and source-generated cache serialization.
/// </summary>
/// <remarks>
/// Subclasses that use buffered statistics should override <see cref="TrackHitAsync"/>,
/// <see cref="TrackMissAsync"/>, and <see cref="TrackInvalidationAsync"/> to use
/// local counters with periodic flush instead of direct Redis increments.
/// </remarks>
public abstract class RedisCacheServiceBase
{
    protected readonly IDatabase Database;
    protected readonly ILogger Logger;
    protected readonly TimeSpan DefaultExpiry;

    protected RedisCacheServiceBase(
        IConnectionMultiplexer redis,
        ILogger logger,
        TimeSpan defaultExpiry)
    {
        Database = redis.GetDatabase();
        Logger = logger;
        DefaultExpiry = defaultExpiry;
    }

    /// <summary>Failures where a cache consumer can use its fallback or skip optional cleanup.</summary>
    protected internal static bool IsCacheFailure(Exception error) =>
        error is RedisException or RedisCommandException or TimeoutException or ObjectDisposedException or JsonException;

    /// <summary>
    /// Read a cache entry with source-generated metadata.
    /// </summary>
    protected async Task<T?> TryGetCacheEntryAsync<T>(
        string cacheKey,
        JsonTypeInfo<T> jsonTypeInfo) where T : class
    {
        var cachedValue = await Database.StringGetAsync(cacheKey);
        if (!cachedValue.HasValue)
        {
            return null;
        }

        var jsonString = (string?)cachedValue;
        return jsonString is null
            ? null
            : JsonSerializer.Deserialize(jsonString, jsonTypeInfo);
    }

    /// <summary>
    /// Serialize and store a value with source-generated metadata.
    /// </summary>
    protected async Task SetCacheEntryAsync<T>(
        string cacheKey,
        T value,
        JsonTypeInfo<T> jsonTypeInfo,
        TimeSpan? expiry = null)
    {
        var json = JsonSerializer.Serialize(value, jsonTypeInfo);
        await Database.StringSetAsync(cacheKey, json, expiry ?? DefaultExpiry);
    }

    /// <summary>
    /// Use the same logical database for scanning as for reading and deleting the keys.
    /// </summary>
    protected IEnumerable<RedisKey> ScanKeys(string pattern)
    {
        var connection = Database.Multiplexer;
        var server = connection.GetServer(connection.GetEndPoints()[0]);
        return server.Keys(database: Database.Database, pattern: pattern);
    }

    /// <summary>
    /// Scan for keys matching a pattern and delete them all.
    /// </summary>
    protected async Task ClearAllByPatternAsync(string pattern)
    {
        try
        {
            foreach (var key in ScanKeys(pattern))
            {
                await Database.KeyDeleteAsync(key);
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error clearing cache entries by pattern: {Pattern}", pattern);
        }
    }

    /// <summary>
    /// Count matching keys by scanning the Redis keyspace.
    /// </summary>
    protected long CountEntries(string pattern) => ScanKeys(pattern).LongCount();

    /// <summary>
    /// Read base stats (hits, misses, invalidations, reset time) from Redis for a given service.
    /// </summary>
    protected async Task<(long hits, long misses, long invalidations, DateTime resetTime)> GetBaseStatsAsync(string serviceName)
    {
        var hits = await Database.StringGetAsync(CacheKeys.Stats.Hits(serviceName));
        var misses = await Database.StringGetAsync(CacheKeys.Stats.Misses(serviceName));
        var invalidations = await Database.StringGetAsync(CacheKeys.Stats.Invalidations(serviceName));
        var resetTime = await Database.StringGetAsync(CacheKeys.Stats.ResetTime(serviceName));

        return (
            hits.HasValue ? (long)hits : 0,
            misses.HasValue ? (long)misses : 0,
            invalidations.HasValue ? (long)invalidations : 0,
            resetTime.HasValue && DateTime.TryParse(resetTime, out var time) ? time : DateTime.UtcNow
        );
    }

    /// <summary>
    /// Initialize the stats reset time key if it doesn't already exist (fire-and-forget).
    /// Call this from the subclass constructor.
    /// </summary>
    protected void InitializeStatsResetTime(string serviceName)
    {
        _ = Database.StringSetAsync(
                CacheKeys.Stats.ResetTime(serviceName),
                DateTime.UtcNow.ToString("O"),
                when: When.NotExists)
            .ContinueWith(t =>
            {
                if (t.IsFaulted)
                {
                    Logger.LogWarning(t.Exception, "Failed to initialize stats reset time");
                }
            }, TaskContinuationOptions.OnlyOnFaulted);
    }

    /// <summary>
    /// Track a cache hit. Override for buffered stats.
    /// Default: direct Redis increment.
    /// </summary>
    protected virtual Task TrackHitAsync(string serviceName)
        => Database.StringIncrementAsync(CacheKeys.Stats.Hits(serviceName));

    /// <summary>
    /// Track a cache miss. Override for buffered stats.
    /// Default: direct Redis increment.
    /// </summary>
    protected virtual Task TrackMissAsync(string serviceName)
        => Database.StringIncrementAsync(CacheKeys.Stats.Misses(serviceName));

    /// <summary>
    /// Track cache invalidation(s). Override for buffered stats.
    /// Default: direct Redis increment.
    /// </summary>
    protected virtual Task TrackInvalidationAsync(string serviceName, long count = 1)
        => Database.StringIncrementAsync(CacheKeys.Stats.Invalidations(serviceName), count);
}
