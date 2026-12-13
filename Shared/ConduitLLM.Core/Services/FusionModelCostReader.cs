using System.Text.Json;
using ConduitLLM.Configuration.Constants;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Caching;
using ConduitLLM.Persistence.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using ZiggyCreatures.Caching.Fusion;

namespace ConduitLLM.Core.Services;

/// <summary>Selects the cached billing shape and supported lookup policy.</summary>
public enum ModelCostCacheProfile
{
    /// <summary>Caches complete graphs and, with a schedule-aware reader, explicit missing results.</summary>
    Complete,
    /// <summary>Caches positive native scalar lookups by ID; other reads stay direct.</summary>
    NativeRuntime
}

/// <summary>Coalesced billing reads, explicit missing results, and per-read time validity.</summary>
public class FusionModelCostReader : IModelCostReader, IModelCostCacheInvalidator
{
    private const ApplicationCacheDomain Domain = ApplicationCacheDomain.Costs;
    // Entries from older hosts may outlive a future activation during a rolling upgrade.
    private const string ManagedKeyPrefix = "schedule-v1:";
    private readonly IModelCostReader _inner;
    private readonly IModelCostScheduleReader? _schedule;
    private readonly string _idKeyPrefix;
    private readonly IFusionCache _cache;
    private readonly ApplicationCacheGeneration _generation;
    private readonly ApplicationCacheOptions _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<FusionModelCostReader> _logger;
    private readonly bool _enabled;
    private readonly bool _runtimeReadOnly;
    private readonly TimeSpan _positive, _negative;
    private readonly FusionCacheEntryOptions _positiveEntry, _localEntry;

    /// <summary>Creates the cache decorator with the selected loader and lookup profile.</summary>
    public FusionModelCostReader(IModelCostReader inner,
        [FromKeyedServices(ApplicationCacheOptions.ServiceKey)] IFusionCache cache,
        ApplicationCacheOptions options, ApplicationCacheGeneration generation, TimeProvider clock,
        ILogger<FusionModelCostReader> logger, ModelCostCacheProfile profile = ModelCostCacheProfile.Complete)
    {
        if (profile is not ModelCostCacheProfile.Complete and not ModelCostCacheProfile.NativeRuntime)
            throw new ArgumentOutOfRangeException(nameof(profile));
        _inner = inner; _cache = cache; _options = options; _generation = generation; _clock = clock; _logger = logger;
        _enabled = options.Costs.Enabled;
        _runtimeReadOnly = profile == ModelCostCacheProfile.NativeRuntime;
        _schedule = _runtimeReadOnly ? null : inner as IModelCostScheduleReader;
        // Positive-only readers must not consume a scheduled reader's cached miss.
        _idKeyPrefix = _runtimeReadOnly ? "runtime-scalar-id-v1:"
            : _schedule is null ? "active-graph-id-v1:" : ManagedKeyPrefix;
        _positive = options.Limit(Domain, options.Costs.Duration ?? TimeSpan.FromHours(12));
        _negative = options.Limit(Domain, TimeSpan.FromMinutes(1));
        _positiveEntry = Entry(_positive); _ = Entry(_negative);
        _localEntry = _positiveEntry.Duplicate(); _localEntry.SkipDistributedCacheRead = true;
    }
    private DateTime Now => _clock.GetUtcNow().UtcDateTime;
    private FusionCacheEntryOptions Entry(TimeSpan duration)
    {
        var entry = _options.Entry(duration);
        entry.Duration = TimeSpan.FromMilliseconds(100) < entry.Duration ? TimeSpan.FromMilliseconds(100) : entry.Duration;
        entry.EnableAutoClone = false; // detached snapshot reconstructed into an owned result on every return
        return entry;
    }
    private static bool StorageFailure(Exception ex) => ex is RedisException or TimeoutException or JsonException
        or FusionCacheDistributedCacheException or FusionCacheSerializationException or FusionCacheBackplaneException;
    private CostLookupResult Snapshot(ModelCostSelection selection)
    {
        var until = Now + (selection.Price is null ? _negative : _positive);
        if (selection.RefreshAt is { } next && next < until) until = next;
        return new(selection.Price is { } price ? CostCacheSnapshot.From(price) : null, until);
    }

    private async Task<ModelCost?> ReadAsync(string logicalKey, Func<CancellationToken, Task<ModelCostSelection>> load, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!_enabled) return await ReadCurrentAsync(load, token);
        ModelCostSelection? loaded = null;
        var businessFailed = false;
        try
        {
            var key = $"costs:{await _generation.GetAsync(Domain, token)}:{logicalKey}";
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var loadedThisAttempt = false;
                var local = await _cache.TryGetAsync<CostLookupResult>(key, _localEntry, token);
                var result = local.HasValue ? local.Value : await _cache.GetOrSetAsync<CostLookupResult>(key, async (context, cancellation) =>
                {
                    try { loaded = await load(cancellation); loadedThisAttempt = true; }
                    catch { businessFailed = true; throw; }
                    var snapshot = Snapshot(loaded.Value);
                    var duration = snapshot.ValidUntil - Now;
                    // Active-only readers hide scheduled prices behind a missing result.
                    if (duration <= TimeSpan.Zero || (_schedule is null && snapshot.Value is null))
                        context.Options.SkipMemoryCacheWrite = context.Options.SkipDistributedCacheWrite = true;
                    else { var policy = Entry(duration); context.Options.Duration = policy.Duration; context.Options.DistributedCacheDuration = policy.DistributedCacheDuration; }
                    return snapshot;
                }, options: _positiveEntry, tags: [ApplicationCacheOptions.Tag(Domain)], token: token);
                if (result is null) throw new JsonException("Missing cost lookup contract.");
                if (_schedule is null && result.Value is null && !loadedThisAttempt)
                    throw new JsonException("Unexpected missing cost in the positive-only cache.");
                var value = result.Value?.ToDomain();
                var now = Now;
                if (result.ValidUntil > now && (value is null || value.IsEffectiveAt(now))) return value;
                await _cache.RemoveAsync(key, _positiveEntry, token);
            }
        }
        catch (Exception ex) when (!businessFailed && StorageFailure(ex))
        {
            _generation.RecordStorageFailure(Domain); ApplicationCacheMetrics.Bypassed(Domain);
            _logger.LogWarning(ex, "Billing cost cache unavailable; using current repository result");
        }
        // A price can change while a cache write or removal is in flight.
        if (loaded is { } selection && (selection.RefreshAt is null || selection.RefreshAt > Now))
            return selection.Price;
        return await ReadCurrentAsync(load, token);
    }
    /// <summary>Reads current source data without caching identifier selection or missing prices.</summary>
    private static async Task<ModelCost?> ReadCurrentAsync(Func<CancellationToken, Task<ModelCostSelection>> load, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return (await load(token)).Price;
    }
    public Task<ModelCost?> GetCostForModelAsync(string modelId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        // Without the schedule even an active winner can be displaced before expiry.
        if (_schedule is null)
            return ReadCurrentAsync(token => SelectSingleAsync(_inner.GetCostForModelAsync(modelId, token)), cancellationToken);
        // Identifier comparisons in the catalog are exact. Legacy pattern keys fold case.
        return ReadAsync(ManagedKeyPrefix + "identifier:" + modelId,
            token => _schedule.SelectForModelAsync(modelId, _clock, token), cancellationToken);
    }
    public Task<ModelCost?> GetCostByIdAsync(int id, CancellationToken cancellationToken = default) =>
        ReadAsync(_idKeyPrefix + CacheKeys.ModelCost.ById(id),
            token => _schedule?.SelectByIdAsync(id, _clock, token)
                ?? SelectSingleAsync(_inner.GetCostByIdAsync(id, token)), cancellationToken);

    private async Task<ModelCostSelection> SelectSingleAsync(Task<ModelCost?> lookup) =>
        ModelCostSelection.At(await lookup, Now);

    private protected async Task<List<ModelCost>> ReadListAsync(
        Func<CancellationToken, Task<List<ModelCost>>> load, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_enabled || _runtimeReadOnly) return await load(cancellationToken);
        List<ModelCost>? loaded = null; var businessFailed = false;
        try
        {
            var key = $"costs:{await _generation.GetAsync(Domain, cancellationToken)}:{CacheKeys.ModelCost.All}";
            var local = await _cache.TryGetAsync<List<CostCacheSnapshot>>(key, _localEntry, cancellationToken);
            var result = local.HasValue ? local.Value : await _cache.GetOrSetAsync<List<CostCacheSnapshot>>(key, async (_, token) =>
            {
                try { loaded = await load(token); return loaded.Select(CostCacheSnapshot.From).ToList(); }
                catch { businessFailed = true; throw; }
            }, options: _positiveEntry, tags: [ApplicationCacheOptions.Tag(Domain)], token: cancellationToken);
            if (result is null) throw new JsonException("Missing cost list.");
            return result.Select(snapshot => snapshot.ToDomain()).ToList();
        }
        catch (Exception ex) when (!businessFailed && StorageFailure(ex))
        { _generation.RecordStorageFailure(Domain); ApplicationCacheMetrics.Bypassed(Domain); return loaded ?? await load(cancellationToken); }
    }

    public async Task ClearCacheAsync(CancellationToken cancellationToken = default)
    {
        try { await _generation.InvalidateAsync(Domain, cancellationToken); await _cache.RemoveByTagAsync(ApplicationCacheOptions.Tag(Domain), token: cancellationToken); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { ApplicationCacheMetrics.InvalidationFailed(Domain); throw new ApplicationCacheInvalidationException(Domain, ex); }
    }
}
