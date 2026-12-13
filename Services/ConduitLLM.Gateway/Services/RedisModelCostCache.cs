using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using ConduitLLM.Configuration.Constants;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Services;
using ConduitLLM.Gateway.Serialization;
using StackExchange.Redis;

namespace ConduitLLM.Gateway.Services;

/// <summary>
/// Invalidates legacy modelcost:* keys for older Gateways during a rolling upgrade.
/// Current pricing reads and their generation-based invalidation belong to FusionCache.
/// </summary>
public sealed class RedisModelCostCache : BufferedStatsRedisCacheBase, IModelCostCache, IBatchInvalidatable
{
    private static readonly RedisChannel SingleChannel = RedisChannel.Literal(CacheKeys.ModelCost.InvalidationChannel);
    private static readonly RedisChannel BatchChannel = RedisChannel.Literal(CacheKeys.ModelCost.BatchInvalidationChannel);
    protected override string ServiceName => CacheKeys.Stats.ModelCostService;

    public RedisModelCostCache(IConnectionMultiplexer redis, ILogger<RedisModelCostCache> logger)
        : base(redis, logger, TimeSpan.FromHours(6))
    {
        Subscribe(SingleChannel, OnCostInvalidated);
        Subscribe(BatchChannel, OnBatchInvalidated);
    }

    public async Task InvalidateModelCostAsync(int modelCostId)
    {
        try
        {
            await InvalidateModelCostsAsync(new HashSet<int> { modelCostId });
        }
        catch (Exception ex) when (IsCacheFailure(ex))
        {
            Logger.LogError(ex, "Error invalidating legacy model cost {ModelCostId}", modelCostId);
        }
    }

    // The batch processor requeues failed cleanup without repeating billing expiration.
    public async Task InvalidateModelCostsAsync(IReadOnlySet<int> modelCostIds)
    {
        var keys = await FindKeysByIdAsync(modelCostIds, CancellationToken.None);
        await DeleteKeysAsync(keys);
        await TrackInvalidationAsync(ServiceName, modelCostIds.Count);
    }

    public async Task InvalidateModelCostByPatternAsync(string modelIdPattern)
    {
        try
        {
            await Database.KeyDeleteAsync(CacheKeys.ModelCost.ByPattern(modelIdPattern));

            // Older Gateways also cached exact model aliases under the pattern prefix.
            var aliases = ScanKeys(CacheKeys.ModelCost.PatternPrefix + "*")
                .Where(key => key.ToString().AsSpan(CacheKeys.ModelCost.PatternPrefix.Length)
                    .Contains(modelIdPattern, StringComparison.OrdinalIgnoreCase));
            foreach (var key in aliases)
                await Database.KeyDeleteAsync(key);

            await TrackInvalidationAsync(ServiceName);
            Logger.LogDebug("Model cost cache invalidated for pattern: {Pattern}", modelIdPattern);
        }
        catch (Exception ex) when (IsCacheFailure(ex))
        {
            Logger.LogError(ex, "Error invalidating Model Cost cache by pattern: {Pattern}", modelIdPattern);
        }
    }

    public Task ClearAllModelCostsAsync() => ClearAllByPatternAsync(CacheKeys.ModelCost.Prefix + "*");

    public async Task<BatchInvalidationResult> InvalidateBatchAsync(
        IEnumerable<InvalidationRequest> requests,
        CancellationToken cancellationToken = default)
    {
        var costIds = requests
            .Where(request => request.EntityType == nameof(CacheType.ModelCost))
            .Select(request => request.EntityId)
            .ToArray();

        if (costIds.Length == 0)
            return new BatchInvalidationResult { Success = true };

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var deleted = await DeleteBatchAsync(costIds, cancellationToken);
            // Only the originating instance publishes. Subscribers also receive their own messages.
            var message = new ModelCostBatchInvalidation { CostIds = costIds, Timestamp = DateTime.UtcNow };
            await Subscriber.PublishAsync(BatchChannel,
                JsonSerializer.Serialize(message, GatewayRedisJsonContext.Default.ModelCostBatchInvalidation));

            return new BatchInvalidationResult
            {
                Success = true,
                ProcessedCount = deleted,
                Duration = stopwatch.Elapsed
            };
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to batch invalidate model costs");
            return new BatchInvalidationResult { Success = false, Duration = stopwatch.Elapsed, Error = ex.Message };
        }
    }

    private async Task<int> DeleteBatchAsync(string[] costIds, CancellationToken cancellationToken)
    {
        var ids = new HashSet<int>();
        var patterns = new List<string>();
        foreach (var costId in costIds)
        {
            if (int.TryParse(costId, out var id))
                ids.Add(id);
            else
                patterns.Add(costId);
        }

        var keys = await FindKeysByIdAsync(ids, cancellationToken);
        foreach (var pattern in patterns)
            keys.Add(CacheKeys.ModelCost.ByPattern(pattern));

        cancellationToken.ThrowIfCancellationRequested();
        await DeleteKeysAsync(keys);
        await TrackInvalidationAsync(ServiceName, keys.Count);
        return keys.Count;
    }

    private async Task DeleteKeysAsync(HashSet<RedisKey> keys)
    {
        if (keys.Count == 0) return;
        var batch = Database.CreateBatch();
        var deletes = keys.Select(key => batch.KeyDeleteAsync(key)).ToArray();
        batch.Execute();
        await Task.WhenAll(deletes);
    }

    private async Task<HashSet<RedisKey>> FindKeysByIdAsync(IReadOnlySet<int> ids, CancellationToken cancellationToken)
    {
        var keys = new HashSet<RedisKey>();
        if (ids.Count == 0) return keys;

        // Both legacy payload formats carry a top-level Id.
        await foreach (var key in EnumerateCandidatesAsync(ids, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var value = await Database.StringGetAsync(key);
                if ((string?)value is not { } json) continue;
                var cost = JsonSerializer.Deserialize(json, GatewayRedisJsonContext.Default.LegacyModelCost);
                if (cost is not null && ids.Contains(cost.Id))
                    keys.Add(key);
            }
            catch (RedisServerException ex) when (ex.Kind == RedisErrorKind.WrongType)
            {
                // Other Redis data structures sharing this prefix cannot contain a JSON cost.
            }
            catch (JsonException)
            {
                // Unrelated or malformed legacy payloads must not block later entries.
            }
        }
        return keys;
    }

    private async IAsyncEnumerable<RedisKey> EnumerateCandidatesAsync(
        IReadOnlySet<int> ids, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // A cost can have many aliases, including names no longer present in Admin.
        // SCAN is server-local, so scan each primary once per batch, never its replicas.
        var primaries = Database.Multiplexer.GetServers()
            .Where(server => !server.IsReplica && server.ServerType != ServerType.Sentinel)
            .ToArray();
        if (primaries.Length == 0)
            throw new RedisException("No Redis primary available for legacy model cost invalidation.");

        foreach (var server in primaries)
        {
            await foreach (var key in server.KeysAsync(Database.Database, CacheKeys.ModelCost.PatternPrefix + "*")
                .WithCancellation(cancellationToken))
                yield return key;
        }

        foreach (var id in ids)
            yield return CacheKeys.ModelCost.ById(id);
    }

    private void OnCostInvalidated(RedisChannel channel, RedisValue message)
    {
        if (!IsDisposed && int.TryParse(message.ToString(), out var id))
            _ = InvalidateModelCostAsync(id);
    }

    private void OnBatchInvalidated(RedisChannel channel, RedisValue message)
    {
        if (!IsDisposed) _ = OnBatchInvalidatedAsync(message);
    }

    private async Task OnBatchInvalidatedAsync(RedisValue message)
    {
        try
        {
            var batch = JsonSerializer.Deserialize(message.ToString(), GatewayRedisJsonContext.Default.ModelCostBatchInvalidation);
            if (batch?.CostIds is { Length: > 0 } costIds)
                await DeleteBatchAsync(costIds, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error handling batch cost invalidation");
        }
    }

    public async Task<CacheStats> GetStatsAsync()
    {
        try
        {
            var (hits, misses, invalidations, resetTime) = await GetBaseStatsAsync(ServiceName);
            var patternMatches = await Database.StringGetAsync(CacheKeys.Stats.PatternMatches());
            return new CacheStats
            {
                HitCount = hits,
                MissCount = misses,
                InvalidationCount = invalidations + PendingInvalidations,
                PatternMatchCount = patternMatches.HasValue ? (long)patternMatches : 0,
                LastResetTime = resetTime,
                EntryCount = CountEntries(CacheKeys.ModelCost.Prefix + "*")
            };
        }
        catch (Exception ex) when (IsCacheFailure(ex) || ex is InvalidCastException or FormatException or OverflowException)
        {
            Logger.LogError(ex, "Error getting model cost cache statistics");
            return new CacheStats { LastResetTime = DateTime.UtcNow };
        }
    }

    internal sealed class LegacyModelCost
    {
        public required int Id { get; init; }
    }

    internal sealed class ModelCostBatchInvalidation
    {
        public string[] CostIds { get; set; } = [];
        public DateTime Timestamp { get; set; }
    }
}
