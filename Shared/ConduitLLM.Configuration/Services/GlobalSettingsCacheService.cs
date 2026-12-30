using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace ConduitLLM.Configuration.Services;

/// <summary>
/// In-memory cache service for GlobalSettings that loads settings at startup
/// and provides fast, strongly-typed access to configuration values.
/// Automatically invalidates cache when settings are modified via Admin API.
/// </summary>
public partial class GlobalSettingsCacheService : IHostedService, IGlobalSettingsCacheService
{
    private static readonly RedisChannel ReloadChannel = RedisChannel.Literal("conduit:global-settings:reload");
    private const int CompletedReloadLimit = 10_000;
    private static readonly TimeSpan CompletedReloadRetention = TimeSpan.FromHours(24);
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<GlobalSettingsCacheService> _logger;
    private readonly IConnectionMultiplexer? _redis;
    private readonly TimeProvider _timeProvider;
    private readonly CancellationTokenSource _stopping = new();
    private readonly object _lifecycleGate = new();
    private readonly object _reloadGate = new();
    private readonly HashSet<string> _processedReloads = new(StringComparer.Ordinal);
    private readonly Queue<CompletedReload> _processedReloadOrder = new();
    private readonly Dictionary<string, PendingReload> _reloadsInFlight = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _lock = new(1, 1);
    private CacheSnapshot _snapshot = CacheSnapshot.Empty;
    private Task _recoveryTask = Task.CompletedTask;
    private Task _subscriptionTask = Task.CompletedTask;
    private ISubscriber? _subscriber;
    private bool _stopRequested;
    private long _subscriptionVersion;
    private long _loadedVersion = -1;

    private readonly record struct CompletedReload(string RequestId, long CompletedTimestamp);

    private sealed class PendingReload
    {
        public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task? BroadcastRetry { get; set; }
    }

    private sealed record CacheSnapshot(IReadOnlyDictionary<string, string> Values, DateTime LastLoadTime, RoutingDefaultsDto Routing)
    {
        public static CacheSnapshot Empty { get; } = new(new Dictionary<string, string>(), DateTime.MinValue, new());
    }

    // Setting keys
    private const string KEY_MAX_AGENTIC_ITERATIONS = "Agentic.MaxIterations";
    private const string KEY_MIN_AGENTIC_ITERATIONS = "Agentic.MinIterations";
    private const string KEY_DEFAULT_AGENTIC_ENABLED = "Agentic.DefaultEnabled";

    // Default values
    private const int DEFAULT_MAX_AGENTIC_ITERATIONS = 5;
    private const int DEFAULT_MIN_AGENTIC_ITERATIONS = 1;
    private const bool DEFAULT_AGENTIC_ENABLED = true;

    // Validation constants
    private const int MIN_VALID_ITERATIONS = 1;
    private const int MAX_VALID_ITERATIONS = 100;

    // Statistics
    private long _cacheHits = 0;
    private long _cacheMisses = 0;
    private long _invalidations = 0;
    public GlobalSettingsCacheService(
        IServiceScopeFactory scopeFactory,
        ILogger<GlobalSettingsCacheService> logger,
        IConnectionMultiplexer? redis = null)
        : this(scopeFactory, logger, redis, TimeProvider.System)
    {
    }

    internal GlobalSettingsCacheService(
        IServiceScopeFactory scopeFactory,
        ILogger<GlobalSettingsCacheService> logger,
        IConnectionMultiplexer? redis,
        TimeProvider timeProvider)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _redis = redis;
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    /// <summary>
    /// Starts the service and loads all settings into cache.
    /// Called automatically by the hosting infrastructure.
    /// </summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stopping.Token);
        _logger.LogInformation("GlobalSettingsCacheService starting - loading settings from database");

        try
        {
            if (_redis != null)
            {
                lock (_lifecycleGate)
                {
                    startup.Token.ThrowIfCancellationRequested();
                    if (_stopRequested)
                        throw new OperationCanceledException(_stopping.Token);
                    _redis.ConnectionFailed += OnConnectionFailed;
                    _redis.ConnectionRestored += OnConnectionRestored;
                    _subscriptionTask = SubscribeAsync(startup.Token);
                }
                await _subscriptionTask.WaitAsync(startup.Token);
            }
        }
        catch (OperationCanceledException) when (startup.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            startup.Token.ThrowIfCancellationRequested();
            _logger.LogWarning(ex, "Failed to subscribe to global settings reloads - continuing with local database loading");
            _reconnects.Writer.TryWrite(true);
        }

        try
        {
            await LoadAllSettingsAsync(startup.Token);
            _logger.LogInformation("GlobalSettingsCacheService started successfully - {Count} settings loaded",
                Volatile.Read(ref _snapshot).Values.Count);
        }
        catch (OperationCanceledException) when (startup.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            startup.Token.ThrowIfCancellationRequested();
            _logger.LogError(ex, "Failed to load global settings on startup - service will use defaults while recovery retries");
            lock (_lifecycleGate)
            {
                if (!_stopRequested)
                {
                    startup.Token.ThrowIfCancellationRequested();
                    _recoveryTask = RecoverInitialLoadAsync();
                }
            }
        }

        lock (_lifecycleGate)
        {
            if (_redis != null && !_stopRequested)
                _subscriptionRecovery = RecoverSubscriptionAsync();
        }
    }

    /// <summary>
    /// Stops the service and clears the cache.
    /// Called automatically by the hosting infrastructure.
    /// </summary>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("GlobalSettingsCacheService stopping");
        Task recovery;
        Task subscription;
        lock (_lifecycleGate)
        {
            _stopRequested = true;
            if (_redis != null)
            {
                _redis.ConnectionFailed -= OnConnectionFailed;
                _redis.ConnectionRestored -= OnConnectionRestored;
            }
            recovery = Task.WhenAll(_recoveryTask, _subscriptionRecovery);
            subscription = _subscriptionTask;
        }
        _stopping.Cancel();
        await recovery.WaitAsync(cancellationToken);
        // Every repository operation owns this lock. Drain the active operation
        // before clearing; canceled waiters cannot enter and publish after stop.
        await _lock.WaitAsync(cancellationToken);
        try
        {
            Volatile.Write(ref _snapshot, CacheSnapshot.Empty);
        }
        finally
        {
            _lock.Release();
        }

        if (_subscriber != null)
        {
            try
            {
                // A subscription canceled during startup can complete later.
                // Await it before unsubscribing so shutdown cannot leave it behind.
                try { await subscription.WaitAsync(cancellationToken); }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    _logger.LogDebug(ex, "Ignoring subscription completion failure during shutdown; proceeding with unsubscribe");
                }
                await _subscriber.UnsubscribeAsync(ReloadChannel, OnReload).WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            // Cleanup is best effort even when a subscriber fails with a non-Redis
            // exception. The caller's shutdown cancellation is preserved above.
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to unsubscribe from global settings reloads during shutdown");
            }
        }
    }

    public async Task<int> GetMaxAgenticIterationsAsync()
        => await GetClampedIntSettingAsync(KEY_MAX_AGENTIC_ITERATIONS, DEFAULT_MAX_AGENTIC_ITERATIONS,
            MIN_VALID_ITERATIONS, MAX_VALID_ITERATIONS, "Max agentic iterations");

    public async Task<int> GetMinAgenticIterationsAsync()
        => await GetClampedIntSettingAsync(KEY_MIN_AGENTIC_ITERATIONS, DEFAULT_MIN_AGENTIC_ITERATIONS,
            MIN_VALID_ITERATIONS, MAX_VALID_ITERATIONS, "Min agentic iterations");

    public async Task<bool> GetDefaultAgenticModeEnabledAsync()
        => await GetBoolSettingAsync(KEY_DEFAULT_AGENTIC_ENABLED, DEFAULT_AGENTIC_ENABLED, "Default agentic enabled");

    /// <inheritdoc />
    public Task<string?> GetSettingValueAsync(string key)
    {
        return GetSettingAsync(key);
    }

    /// <summary>
    /// Parses a string value as boolean, accepting "true"/"false", "1"/"0", "yes"/"no", "on"/"off".
    /// </summary>
    private static bool TryParseFuzzyBool(string value, out bool result)
    {
        if (bool.TryParse(value, out result))
            return true;

        var normalized = value.Trim().ToLowerInvariant();
        if (normalized is "1" or "yes" or "on") { result = true; return true; }
        if (normalized is "0" or "no" or "off") { result = false; return true; }

        result = default;
        return false;
    }

    /// <summary>
    /// Gets a boolean setting with fuzzy parsing and fallback to default.
    /// </summary>
    private async Task<bool> GetBoolSettingAsync(string key, bool defaultValue, string settingName)
    {
        var value = await GetSettingAsync(key);

        if (string.IsNullOrWhiteSpace(value))
        {
            _logger.LogDebug("{SettingName} setting not found, using default: {Default}", settingName, defaultValue);
            return defaultValue;
        }

        if (TryParseFuzzyBool(value, out var result))
            return result;

        _logger.LogWarning("Failed to parse {SettingName} value '{Value}', using default: {Default}",
            settingName, value, defaultValue);
        return defaultValue;
    }

    /// <summary>
    /// Gets an integer setting, clamped to the specified range, with fallback to default.
    /// </summary>
    private async Task<int> GetClampedIntSettingAsync(string key, int defaultValue, int min, int max, string settingName)
    {
        var value = await GetSettingAsync(key);

        if (string.IsNullOrWhiteSpace(value))
        {
            _logger.LogDebug("{SettingName} setting not found, using default: {Default}", settingName, defaultValue);
            return defaultValue;
        }

        if (!int.TryParse(value, out var parsed))
        {
            _logger.LogWarning("Failed to parse {SettingName} value '{Value}', using default: {Default}",
                settingName, value, defaultValue);
            return defaultValue;
        }

        var clamped = Math.Clamp(parsed, min, max);
        if (clamped != parsed)
        {
            _logger.LogWarning("{SettingName} {Value} out of valid range ({Min}-{Max}), clamping to {Clamped}",
                settingName, parsed, min, max, clamped);
        }

        return clamped;
    }

    public RoutingDefaultsDto GetRoutingDefaults() => Volatile.Read(ref _snapshot).Routing;

    public async Task InvalidateSettingAsync(string settingKey)
    {
        if (string.IsNullOrWhiteSpace(settingKey) || Volatile.Read(ref _stopRequested))
        {
            return;
        }

        var entered = false;
        try
        {
            if (settingKey is RoutingDefaultsDto.DefaultsKey or RoutingDefaultsDto.SwitchKey)
            {
                // A targeted refresh must not combine routing settings from different commits.
                Interlocked.Increment(ref _invalidations);
                await ReloadAllSettingsAsync();
                return;
            }

            await _lock.WaitAsync(_stopping.Token);
            entered = true;
            var snapshot = Volatile.Read(ref _snapshot);
            Interlocked.Increment(ref _invalidations);

            // Always reload: a newly created setting was never present in this process's cache.
            using (var scope = _scopeFactory.CreateScope())
            {
                var repository = scope.ServiceProvider.GetRequiredService<IGlobalSettingRepository>();
                var newSetting = await repository.GetByKeyAsync(settingKey, _stopping.Token);
                _stopping.Token.ThrowIfCancellationRequested();
                var updated = new Dictionary<string, string>(snapshot.Values);
                var wasCached = updated.Remove(settingKey);
                if (newSetting != null)
                {
                    updated[settingKey] = newSetting.Value;
                }
                Volatile.Write(ref _snapshot, snapshot with { Values = updated });
                var outcome = (wasCached, newSetting is not null) switch
                {
                    (true, true) => "reloaded",
                    (true, false) => "removed",
                    (false, true) => "added",
                    (false, false) => "not found"
                };
                _logger.LogInformation("Invalidated cached setting '{Key}' ({Outcome})",
                    Utilities.LoggingSanitizer.S(settingKey), outcome);
            }
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            // Shutdown owns cancellation; no stale repository result is published.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error invalidating setting '{Key}'", Utilities.LoggingSanitizer.S(settingKey));
        }
        finally
        {
            if (entered)
                _lock.Release();
        }
    }

    public async Task ReloadAllSettingsAsync()
    {
        if (Volatile.Read(ref _stopRequested))
            return;
        _logger.LogInformation("Reloading all global settings from database");
        await LoadAllSettingsAsync(_stopping.Token);
        _logger.LogInformation("Reloaded {Count} settings from database", Volatile.Read(ref _snapshot).Values.Count);
    }

    public async Task PublishReloadAsync(string requestId)
    {
        if (Volatile.Read(ref _stopRequested))
            return;
        var id = string.IsNullOrWhiteSpace(requestId)
            ? Guid.NewGuid().ToString("N")
            : requestId;
        if (_redis == null)
        {
            await ProcessReloadRequestAsync(id);
            return;
        }

        await _redis.GetSubscriber().PublishAsync(ReloadChannel, id);
    }

    private Task HandleReloadBroadcastAsync(string requestId)
    {
        if (Volatile.Read(ref _stopRequested) || string.IsNullOrWhiteSpace(requestId))
        {
            return Task.CompletedTask;
        }
        return GetOrStartReload(requestId, fromBroadcast: true);
    }

    private async Task ObserveBroadcastAsync(string requestId, Task reload)
    {
        try
        {
            await reload;
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            _logger.LogDebug(
                "Cluster-wide global settings reload {RequestId} was canceled because the service is stopping",
                requestId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Failed to process cluster-wide global settings reload {RequestId}",
                requestId);
        }
    }

    private Task ProcessReloadRequestAsync(string requestId) => GetOrStartReload(requestId, fromBroadcast: false);

    private Task GetOrStartReload(string requestId, bool fromBroadcast)
    {
        PendingReload pending;
        lock (_reloadGate)
        {
            EvictCompletedReloads(_timeProvider.GetTimestamp());
            if (_processedReloads.Contains(requestId))
                return Task.CompletedTask;
            if (_reloadsInFlight.TryGetValue(requestId, out var existing))
            {
                if (!fromBroadcast)
                    return existing.Completion.Task;

                // Redis won't redeliver failed callbacks. Let overlapping notifications
                // share one retry in case their common read fails during an outage.
                return existing.BroadcastRetry ??= RetryFailedBroadcastAsync(requestId, existing.Completion.Task);
            }

            pending = new PendingReload();
            _reloadsInFlight.Add(requestId, pending);
        }

        _ = CompleteReloadRequestAsync(requestId, pending.Completion);
        return fromBroadcast ? ObserveBroadcastAsync(requestId, pending.Completion.Task) : pending.Completion.Task;
    }

    private async Task RetryFailedBroadcastAsync(string requestId, Task firstRead)
    {
        // The first delivery reports its own failure. A duplicate only needs
        // the outcome to decide whether to retry a faulted or canceled read.
        await firstRead.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (!firstRead.IsCompletedSuccessfully && !_stopping.IsCancellationRequested)
            await ObserveBroadcastAsync(requestId, ProcessReloadRequestAsync(requestId));
    }

    private async Task CompleteReloadRequestAsync(string requestId, TaskCompletionSource completion)
    {
        try
        {
            ThrowIfReloadStopping();
            await ReloadAllSettingsAsync();
            lock (_reloadGate)
            {
                // ReloadAllSettingsAsync deliberately becomes a no-op after stop;
                // that skipped operation must never acknowledge a new request ID.
                ThrowIfReloadStopping();
                var completedTimestamp = _timeProvider.GetTimestamp();
                if (_processedReloads.Add(requestId))
                    _processedReloadOrder.Enqueue(new CompletedReload(requestId, completedTimestamp));
                EvictCompletedReloads(completedTimestamp);
                _reloadsInFlight.Remove(requestId);
                completion.TrySetResult();
            }
        }
        catch (OperationCanceledException ex)
        {
            lock (_reloadGate)
            {
                _reloadsInFlight.Remove(requestId);
                completion.TrySetCanceled(ex.CancellationToken);
            }
        }
        catch (Exception ex)
        {
            lock (_reloadGate)
            {
                _reloadsInFlight.Remove(requestId);
                completion.TrySetException(ex);
            }
        }
    }

    private void ThrowIfReloadStopping()
    {
        _stopping.Token.ThrowIfCancellationRequested();
        if (Volatile.Read(ref _stopRequested))
            throw new OperationCanceledException(_stopping.Token);
    }

    // Caller holds _reloadGate. Each completion is enqueued and removed once;
    // duplicate hits neither extend its lifetime nor require scanning the set.
    private void EvictCompletedReloads(long now)
    {
        while (_processedReloadOrder.TryPeek(out var oldest) &&
            (_processedReloadOrder.Count > CompletedReloadLimit ||
                _timeProvider.GetElapsedTime(oldest.CompletedTimestamp, now) >= CompletedReloadRetention))
        {
            _processedReloadOrder.Dequeue();
            _processedReloads.Remove(oldest.RequestId);
        }
    }

    public Task<CacheStats> GetCacheStatsAsync()
    {
        var snapshot = Volatile.Read(ref _snapshot);
        var stats = new CacheStats
        {
            EntryCount = snapshot.Values.Count,
            HitCount = Interlocked.Read(ref _cacheHits),
            MissCount = Interlocked.Read(ref _cacheMisses),
            InvalidationCount = Interlocked.Read(ref _invalidations),
            LastResetTime = snapshot.LastLoadTime,
            CachedKeys = snapshot.Values.Keys.OrderBy(key => key).ToArray()
        };

        return Task.FromResult(stats);
    }

    /// <summary>
    /// Gets a setting value from cache, or returns null if not found.
    /// </summary>
    private Task<string?> GetSettingAsync(string key)
    {
        if (Volatile.Read(ref _snapshot).Values.TryGetValue(key, out var value))
        {
            Interlocked.Increment(ref _cacheHits);
            return Task.FromResult<string?>(value);
        }

        Interlocked.Increment(ref _cacheMisses);
        return Task.FromResult<string?>(null);
    }

    /// <summary>
    /// Loads all settings from database into the cache.
    /// </summary>
    private async Task LoadAllSettingsAsync(CancellationToken cancellationToken, bool recoveryOnly = false)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            // Only a full read begun after subscribing covers a gap in delivery.
            // A concurrent manual or broadcast reload can satisfy recovery too.
            var version = Volatile.Read(ref _subscriptionVersion);
            if (recoveryOnly && _loadedVersion == version)
                return;
            using var scope = _scopeFactory.CreateScope();
            var repository = scope.ServiceProvider.GetRequiredService<IGlobalSettingRepository>();
            var settings = await repository.ListAsync(cancellationToken);
            var updated = new Dictionary<string, string>();
            foreach (var setting in settings)
            {
                cancellationToken.ThrowIfCancellationRequested();
                updated.TryAdd(setting.Key, setting.Value);
            }
            cancellationToken.ThrowIfCancellationRequested();
            var routing = RoutingDefaultsDto.Read(updated.GetValueOrDefault(RoutingDefaultsDto.DefaultsKey),
                updated.GetValueOrDefault(RoutingDefaultsDto.SwitchKey), out var error);
            if (error is not null)
                _logger.LogWarning("Invalid Routing.Defaults configuration, using built-in defaults. {Error}", error);
            Volatile.Write(ref _snapshot, new CacheSnapshot(updated, _timeProvider.GetUtcNow().UtcDateTime, routing));
            _loadedVersion = version;
            _logger.LogDebug("Loaded {Count} settings into cache", updated.Count);
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task RecoverInitialLoadAsync()
    {
        var delay = TimeSpan.FromSeconds(1);
        while (!_stopping.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(delay, _timeProvider, _stopping.Token);
                await LoadAllSettingsAsync(_stopping.Token, recoveryOnly: true);
                _logger.LogInformation("Global settings startup recovery completed - {Count} settings loaded",
                    Volatile.Read(ref _snapshot).Values.Count);
                return;
            }
            catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
            {
                return;
            }
            // This hosted boundary is backend-neutral: repository and snapshot
            // failures must keep recovery alive regardless of the provider type.
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Global settings startup recovery failed - retrying with bounded backoff");
                delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 30));
            }
        }
    }
}
