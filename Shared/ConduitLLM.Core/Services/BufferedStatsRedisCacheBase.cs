using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using ConduitLLM.Configuration.Constants;

namespace ConduitLLM.Core.Services;

/// <summary>
/// Redis cache base that buffers hit/miss/invalidation counters locally and flushes
/// them to Redis in batches every 5 seconds, reducing per-operation Redis round-trips.
/// Extends <see cref="RedisCacheServiceBase"/> and overrides its tracking methods.
/// </summary>
public abstract class BufferedStatsRedisCacheBase : RedisCacheServiceBase, IDisposable
{
    private long _bufferedHits;
    private long _bufferedMisses;
    private long _bufferedInvalidations;

    private readonly List<(RedisChannel Channel, Action<RedisChannel, RedisValue> Handler)> _subscriptions = [];
    protected ISubscriber Subscriber { get; }

    private readonly Timer _flushTimer;
    private readonly object _flushLock = new();
    private Task _pendingFlush = Task.CompletedTask;
    private volatile bool _disposed;

    /// <summary>
    /// The service name used for stats keys in Redis.
    /// </summary>
    protected abstract string ServiceName { get; }

    /// <summary>
    /// Pending hits not yet flushed to Redis. Use in GetStatsAsync() implementations.
    /// </summary>
    protected long PendingHits => Interlocked.Read(ref _bufferedHits);

    /// <summary>
    /// Pending misses not yet flushed to Redis. Use in GetStatsAsync() implementations.
    /// </summary>
    protected long PendingMisses => Interlocked.Read(ref _bufferedMisses);

    /// <summary>
    /// Pending invalidations not yet flushed to Redis. Use in GetStatsAsync() implementations.
    /// </summary>
    protected long PendingInvalidations => Interlocked.Read(ref _bufferedInvalidations);

    /// <summary>
    /// Whether this instance has been disposed.
    /// </summary>
    protected bool IsDisposed => _disposed;

    protected BufferedStatsRedisCacheBase(
        IConnectionMultiplexer redis,
        ILogger logger,
        TimeSpan defaultExpiry)
        : base(redis, logger, defaultExpiry)
    {
        Subscriber = redis.GetSubscriber();
        InitializeStatsResetTime(ServiceName);
        _flushTimer = new Timer(
            _ => ScheduleFlush(),
            null,
            TimeSpan.FromSeconds(5),
            TimeSpan.FromSeconds(5));
    }

    /// <summary>Register constructor-time subscriptions on the shared multiplexer.</summary>
    protected void Subscribe(RedisChannel channel, Action<RedisChannel, RedisValue> handler)
    {
        try
        {
            _subscriptions.Add((channel, handler));
            Subscriber.Subscribe(channel, handler);
        }
        catch
        {
            // A failed constructor has no owner to release its timer or earlier subscriptions.
            Dispose();
            throw;
        }
    }

    #region Buffered Stats Overrides

    protected sealed override Task TrackHitAsync(string serviceName)
    {
        Interlocked.Increment(ref _bufferedHits);
        return Task.CompletedTask;
    }

    protected sealed override Task TrackMissAsync(string serviceName)
    {
        Interlocked.Increment(ref _bufferedMisses);
        return Task.CompletedTask;
    }

    protected sealed override Task TrackInvalidationAsync(string serviceName, long count = 1)
    {
        Interlocked.Add(ref _bufferedInvalidations, count);
        return Task.CompletedTask;
    }

    #endregion

    #region Flush

    private void ScheduleFlush()
    {
        lock (_flushLock)
        {
            if (!_disposed && _pendingFlush.IsCompleted)
                _pendingFlush = FlushStatisticsAsync();
        }
    }

    private async Task FlushStatisticsAsync()
    {
        try
        {
            var hits = Interlocked.Exchange(ref _bufferedHits, 0);
            var misses = Interlocked.Exchange(ref _bufferedMisses, 0);
            var invalidations = Interlocked.Exchange(ref _bufferedInvalidations, 0);

            if (hits == 0 && misses == 0 && invalidations == 0) return;

            var batch = Database.CreateBatch();
            var tasks = new List<Task>();

            if (hits > 0) tasks.Add(batch.StringIncrementAsync(CacheKeys.Stats.Hits(ServiceName), hits));
            if (misses > 0) tasks.Add(batch.StringIncrementAsync(CacheKeys.Stats.Misses(ServiceName), misses));
            if (invalidations > 0) tasks.Add(batch.StringIncrementAsync(CacheKeys.Stats.Invalidations(ServiceName), invalidations));

            batch.Execute();
            await Task.WhenAll(tasks).ConfigureAwait(false);

            Logger.LogDebug("Flushed {ServiceName} cache stats: Hits={Hits}, Misses={Misses}, Invalidations={Invalidations}",
                ServiceName, hits, misses, invalidations);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error flushing {ServiceName} cache statistics", ServiceName);
        }
    }

    #endregion

    public void Dispose()
    {
        Task pending;
        lock (_flushLock)
        {
            if (_disposed) return;
            _disposed = true;
            pending = _pendingFlush;
        }

        _flushTimer.Dispose();
        foreach (var (channel, handler) in _subscriptions)
        {
            try
            {
                Subscriber.Unsubscribe(channel, handler, CommandFlags.FireAndForget);
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Unable to unsubscribe from {Channel}", channel);
            }
        }

        // Exchange drains only new increments if a timer flush is still in flight.
        if (!Task.WhenAll(pending, FlushStatisticsAsync()).Wait(TimeSpan.FromSeconds(5)))
            Logger.LogWarning("Timed out flushing {ServiceName} cache statistics on dispose", ServiceName);
    }
}
