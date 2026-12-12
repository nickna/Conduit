using ConduitLLM.Configuration.Constants;
using ConduitLLM.Core.Interfaces;
using StackExchange.Redis;

namespace ConduitLLM.Gateway.Services;

/// <summary>
/// Removes a single legacy credential entry for older Gateways sharing this Redis database.
/// The provider prefix also covers unrelated data, so never clear it by pattern.
/// </summary>
public sealed class RedisProviderCache(
    IConnectionMultiplexer redis,
    ILogger<RedisProviderCache> logger) : IProviderCache
{
    private readonly IDatabase _database = redis.GetDatabase();

    public async Task InvalidateProviderAsync(int providerId)
    {
        try
        {
            await _database.KeyDeleteAsync(CacheKeys.Provider.ById(providerId));
        }
        catch (Exception ex)
        {
            // The event bridge invokes handlers sequentially. Legacy cleanup must not
            // block current provider refreshes or key status notifications.
            logger.LogWarning(ex, "Failed to invalidate legacy provider cache entry {ProviderId}", providerId);
            return;
        }

        try
        {
            await _database.StringIncrementAsync(CacheKeys.Stats.Invalidations(CacheKeys.Stats.ProviderService));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to update the provider cache invalidation counter");
        }
    }
}
