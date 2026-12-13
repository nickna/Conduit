using System.Text.Json;
using ConduitLLM.Configuration.Constants;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Caching;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using ZiggyCreatures.Caching.Fusion;

namespace ConduitLLM.Core.Services;

/// <summary>Selects the cached billing shape and supported lookup policy.</summary>
public enum ModelCostCacheProfile
{
    /// <summary>Caches complete management graphs and explicit missing results.</summary>
    Complete,
    /// <summary>Caches positive native scalar lookups by ID; other reads stay direct.</summary>
    NativeRuntime
}

/// <summary>Coalesced billing reads, explicit missing results, and per-read time validity.</summary>
public class FusionModelCostReader : IModelCostReader, IModelCostCacheInvalidator
{
    private const ApplicationCacheDomain Domain = ApplicationCacheDomain.Costs;
    private const string RuntimeIdKeyPrefix = "runtime-scalar-id-v1:";
    private readonly IModelCostReader _inner;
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
        _positive = options.Limit(Domain, options.Costs.Duration ?? TimeSpan.FromHours(12));
        _negative = options.Limit(Domain, TimeSpan.FromMinutes(1));
        _positiveEntry = Entry(_positive); _ = Entry(_negative);
        _localEntry = _positiveEntry.Duplicate(); _localEntry.SkipDistributedCacheRead = true;
    }
    private DateTime Now => _clock.GetUtcNow().UtcDateTime;
    private bool Active(ModelCost value) => value.IsActive && value.EffectiveDate <= Now && (value.ExpiryDate is null || value.ExpiryDate > Now);
    private FusionCacheEntryOptions Entry(TimeSpan duration)
    {
        var entry = _options.Entry(duration);
        entry.Duration = TimeSpan.FromMilliseconds(100) < entry.Duration ? TimeSpan.FromMilliseconds(100) : entry.Duration;
        entry.EnableAutoClone = false; // detached snapshot reconstructed into an owned result on every return
        return entry;
    }
    private static bool StorageFailure(Exception ex) => ex is RedisException or TimeoutException or JsonException
        or FusionCacheDistributedCacheException or FusionCacheSerializationException or FusionCacheBackplaneException;
    private CostLookupResult Snapshot(ModelCost? value)
    {
        var now = Now;
        if (value is not null && Active(value))
            return new(CostCacheSnapshot.From(value), value.ExpiryDate is { } expiry && expiry < now + _positive ? expiry : now + _positive);
        var until = now + _negative;
        if (value?.IsActive == true && value.EffectiveDate > now && value.EffectiveDate < until) until = value.EffectiveDate;
        return new(null, until);
    }
    private async Task<ModelCost?> ReadAsync(string logicalKey, Func<CancellationToken, Task<ModelCost?>> load, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!_enabled) return await ReadCurrentAsync(load, token);
        ModelCost? loaded = null; var didLoad = false; var businessFailed = false;
        try
        {
            var key = $"costs:{await _generation.GetAsync(Domain, token)}:{logicalKey}";
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var loadedThisAttempt = false;
                var local = await _cache.TryGetAsync<CostLookupResult>(key, _localEntry, token);
                var result = local.HasValue ? local.Value : await _cache.GetOrSetAsync<CostLookupResult>(key, async (context, cancellation) =>
                {
                    try { loaded = await load(cancellation); didLoad = loadedThisAttempt = true; }
                    catch { businessFailed = true; throw; }
                    var snapshot = Snapshot(loaded);
                    var duration = snapshot.ValidUntil - Now;
                    // Native's active-only loader hides future effective dates. A missing
                    // result must be read again rather than cached past its activation.
                    if (duration <= TimeSpan.Zero || (_runtimeReadOnly && snapshot.Value is null))
                        context.Options.SkipMemoryCacheWrite = context.Options.SkipDistributedCacheWrite = true;
                    else { var policy = Entry(duration); context.Options.Duration = policy.Duration; context.Options.DistributedCacheDuration = policy.DistributedCacheDuration; }
                    return snapshot;
                }, options: _positiveEntry, tags: [ApplicationCacheOptions.Tag(Domain)], token: token);
                if (result is null) throw new JsonException("Missing cost lookup contract.");
                if (_runtimeReadOnly && result.Value is null && !loadedThisAttempt)
                    throw new JsonException("Unexpected cached missing runtime cost.");
                var value = result.Value?.ToDomain();
                if (result.ValidUntil > Now && (value is null || Active(value))) return value;
                await _cache.RemoveAsync(key, _positiveEntry, token);
            }
            return loaded is not null && Active(loaded) ? loaded : null;
        }
        catch (Exception ex) when (!businessFailed && StorageFailure(ex))
        {
            _generation.RecordStorageFailure(Domain); ApplicationCacheMetrics.Bypassed(Domain);
            _logger.LogWarning(ex, "Billing cost cache unavailable; using current repository result");
            var value = didLoad ? loaded : await load(token);
            return value is not null && Active(value) ? value : null;
        }
    }
    /// <summary>Reads current source data without caching identifier selection or missing prices.</summary>
    private async Task<ModelCost?> ReadCurrentAsync(Func<CancellationToken, Task<ModelCost?>> load, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var value = await load(token);
        return value is not null && Active(value) ? value : null;
    }
    public Task<ModelCost?> GetCostForModelAsync(string modelId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        // Identifier selection can change when another cost becomes effective.
        // The fixed-shape store does not expose that next boundary, so keep it direct.
        if (_runtimeReadOnly)
            return ReadCurrentAsync(token => _inner.GetCostForModelAsync(modelId, token), cancellationToken);
        return ReadAsync(CacheKeys.ModelCost.ByModelId(modelId), token => _inner.GetCostForModelAsync(modelId, token), cancellationToken);
    }
    public Task<ModelCost?> GetCostByIdAsync(int id, CancellationToken cancellationToken = default) =>
        ReadAsync((_runtimeReadOnly ? RuntimeIdKeyPrefix : "") + CacheKeys.ModelCost.ById(id),
            token => _inner.GetCostByIdAsync(id, token), cancellationToken);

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
