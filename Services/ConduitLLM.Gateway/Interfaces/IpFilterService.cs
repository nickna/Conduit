using Microsoft.Extensions.Caching.Memory;
using ConduitLLM.Configuration.Constants;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Caching;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Utilities;
using StackExchange.Redis;

namespace ConduitLLM.Gateway.Interfaces
{
    /// <summary>
    /// Service for checking IP filter rules
    /// </summary>
    public interface IIpFilterService
    {
        /// <summary>
        /// Checks if an IP address is allowed based on filter rules
        /// </summary>
        Task<bool> IsIpAllowedAsync(string ipAddress);

        /// <summary>
        /// Checks whether an IP address is allowed for a specific virtual key by that key's own per-key
        /// IP filters (applied in addition to the global rules). A key with no per-key rules is unrestricted.
        /// </summary>
        Task<bool> IsIpAllowedForVirtualKeyAsync(string ipAddress, int virtualKeyId);

        /// <summary>
        /// Advances the shared generation for both global and per-key rules on all Gateways.
        /// </summary>
        Task InvalidateCacheAsync(CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Implementation of IP filter service. Uses the shared <see cref="IpFilterEvaluator"/> so the
    /// Gateway data plane and Admin control plane apply identical precedence, and honors the
    /// DB-persisted <c>IpFilter:DefaultAllow</c> policy (read live from <see cref="IGlobalSettingsCacheService"/>).
    /// </summary>
    public class IpFilterService : IIpFilterService
    {
        private readonly IIpFilterRepository _repository;
        private readonly IGlobalSettingsCacheService _globalSettings;
        private readonly IMemoryCache _cache;
        private readonly ApplicationCacheGeneration _generation;
        private readonly ILogger<IpFilterService> _logger;
        private const string CACHE_KEY = "ip_filters_enabled";
        private const string PER_KEY_CACHE_KEY = "ip_filters_per_key";
        private const string DEFAULT_ALLOW_SETTING_KEY = "IpFilter:DefaultAllow";
        private const ApplicationCacheDomain Domain = ApplicationCacheDomain.IpFilters;
        private static readonly TimeSpan RuleLifetime = TimeSpan.FromMinutes(5);

        /// <summary>
        /// Initializes a new instance of the IpFilterService
        /// </summary>
        public IpFilterService(
            IIpFilterRepository repository,
            IGlobalSettingsCacheService globalSettings,
            IMemoryCache cache,
            ApplicationCacheGeneration generation,
            ILogger<IpFilterService> logger)
        {
            _repository = repository;
            _globalSettings = globalSettings;
            _cache = cache;
            _generation = generation;
            _logger = logger;
        }

        /// <inheritdoc/>
        public async Task<bool> IsIpAllowedAsync(string ipAddress)
        {
            // Resolve the default-allow policy up front from the in-memory settings cache so it is
            // still available if the filter-rule load below fails (see the nuanced fail posture).
            var defaultAllow = await GetDefaultAllowAsync();

            try
            {
                // Get enabled filters from cache or database, partitioned once at population time
                // so the per-request path is a single pass.
                var filters = await GetRulesAsync(CACHE_KEY, async () =>
                {
                    var enabled = await _repository.GetEnabledAsync();
                    return new PartitionedFilters(
                        enabled.Where(f => f.FilterType == IpFilterConstants.WHITELIST).ToList(),
                        enabled.Where(f => f.FilterType == IpFilterConstants.BLACKLIST).ToList());
                });

                if (filters.Whitelist.Count == 0 && filters.Blacklist.Count == 0)
                {
                    // No rules defined — fall through to the default-allow policy.
                    return defaultAllow;
                }

                var decision = IpFilterEvaluator.Evaluate(
                    ipAddress, filters.Whitelist, filters.Blacklist, defaultAllow);

                if (!decision.IsAllowed)
                {
                    _logger.LogWarning("IP {IpAddress} denied by database IP filter: {ReasonCode} (rule {MatchedRule})",
                        LoggingSanitizer.S(ipAddress), decision.ReasonCode, LoggingSanitizer.S(decision.MatchedRule ?? "none"));
                }

                return decision.IsAllowed;
            }
            catch (Exception ex)
            {
                // Nuanced fail posture: apply the default-allow policy. This fails OPEN when the
                // deployment is permissive (DefaultAllow=true) and fails CLOSED when it is restrictive
                // (DefaultAllow=false) — so a DB blip cannot silently disable an allowlist.
                _logger.LogError(ex,
                    "Error checking IP filter for {IpAddress}; applying default-allow policy ({DefaultAllow}) as fail posture",
                    ipAddress, defaultAllow);
                return defaultAllow;
            }
        }

        /// <inheritdoc/>
        public async Task<bool> IsIpAllowedForVirtualKeyAsync(string ipAddress, int virtualKeyId)
        {
            try
            {
                // All keys share one list, grouped by virtual key and invalidated with the global rules.
                var perKey = await GetRulesAsync(PER_KEY_CACHE_KEY, async () =>
                {
                    var enabled = await _repository.GetEnabledPerKeyAsync();
                    return enabled
                        .GroupBy(f => f.VirtualKeyId!.Value)
                        .ToDictionary(
                            g => g.Key,
                            g => new PartitionedFilters(
                                g.Where(f => f.FilterType == IpFilterConstants.WHITELIST).ToList(),
                                g.Where(f => f.FilterType == IpFilterConstants.BLACKLIST).ToList()));
                });

                if (!perKey.TryGetValue(virtualKeyId, out var filters))
                {
                    // No per-key rules for this key — not restricted at the per-key level.
                    return true;
                }

                // defaultAllow = true: a key with only a per-key blacklist denies just those IPs, while a
                // per-key whitelist makes the key restrictive (only listed IPs may use it).
                var decision = IpFilterEvaluator.Evaluate(
                    ipAddress, filters.Whitelist, filters.Blacklist, defaultAllow: true);

                if (!decision.IsAllowed)
                {
                    _logger.LogWarning(
                        "IP {IpAddress} denied for virtual key {VirtualKeyId} by per-key IP filter: {ReasonCode} (rule {MatchedRule})",
                        LoggingSanitizer.S(ipAddress), virtualKeyId, decision.ReasonCode, LoggingSanitizer.S(decision.MatchedRule ?? "none"));
                }

                return decision.IsAllowed;
            }
            catch (Exception ex)
            {
                // Fail-open for per-key filtering: an error loading a key's rules should not break the
                // key's access (global filtering still applies separately).
                _logger.LogError(ex,
                    "Error checking per-key IP filter for {IpAddress} / key {VirtualKeyId}; allowing (fail-open)",
                    ipAddress, virtualKeyId);
                return true;
            }
        }

        /// <inheritdoc/>
        public async Task InvalidateCacheAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                await _generation.InvalidateAsync(Domain, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ApplicationCacheMetrics.InvalidationFailed(Domain);
                throw new ApplicationCacheInvalidationException(Domain, ex);
            }
        }

        private async ValueTask<string?> GetGenerationAsync()
        {
            try
            {
                return await _generation.GetAsync(Domain);
            }
            catch (Exception ex) when (ex is RedisException or RedisCommandException or TimeoutException
                or ObjectDisposedException or OperationCanceledException)
            {
                // The generation store reads a Redis string directly. No caller token is
                // passed, so cache cancellation also requires consulting the database.
                ApplicationCacheMetrics.Bypassed(Domain);
                return null;
            }
        }

        private async Task<T> GetRulesAsync<T>(string key, Func<Task<T>> load)
        {
            var generation = await GetGenerationAsync();
            if (generation is null)
            {
                return await load();
            }

            // Keep just two lists per process. The token travels with the result, so even a late
            // write racing invalidation can never be used under the next generation.
            for (var attempt = 0; ; attempt++)
            {
                if (_cache.TryGetValue<CachedRules<T>>(key, out var cached) && cached?.Generation == generation)
                {
                    return cached.Rules;
                }

                var rules = await load();
                var current = await GetGenerationAsync();
                if (current == generation)
                {
                    _cache.Set(key, new CachedRules<T>(generation, rules), RuleLifetime);
                    return rules;
                }

                // Give an in-flight check one chance to observe a concurrent edit. Never cache
                // an uncertain result or loop indefinitely under continuous writes.
                if (current is null || attempt > 0)
                {
                    return rules;
                }
                generation = current;
            }
        }

        private async Task<bool> GetDefaultAllowAsync()
        {
            try
            {
                var value = await _globalSettings.GetSettingValueAsync(DEFAULT_ALLOW_SETTING_KEY);
                return value == null || !bool.TryParse(value, out var parsed) ? true : parsed;
            }
            catch
            {
                // Settings cache unavailable — default to allow (availability) as a last resort.
                return true;
            }
        }

        private sealed record CachedRules<T>(string Generation, T Rules);

        private sealed record PartitionedFilters(
            List<IpFilterEntity> Whitelist,
            List<IpFilterEntity> Blacklist);
    }
}
