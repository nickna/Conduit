using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Options;
using ConduitLLM.Configuration.Services;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Persistence.Interfaces;
using Microsoft.Extensions.Options;

namespace ConduitLLM.Gateway.Extensions;

internal static class SpendProcessingExtensions
{
    /// <summary>Registers one local spend queue, its leader worker and the shutdown drain.</summary>
    internal static IServiceCollection AddGatewaySpendProcessing(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<BatchSpendingOptions>(configuration.GetSection(BatchSpendingOptions.SectionName));
        services.AddSingleton<IValidateOptions<BatchSpendingOptions>, BatchSpendingOptionsValidator>();
        services.Configure<RedisCircuitBreakerOptions>(configuration.GetSection("RedisCircuitBreaker"));
        services.AddSingleton<IValidateOptions<RedisCircuitBreakerOptions>, RedisCircuitBreakerOptionsValidator>();
        services.AddSingleton<IBillingAlertingService, BillingAlertingService>();
        services.AddSingleton<IRedisCircuitBreaker, RedisCircuitBreaker>();

        // Hosted services stop in reverse order. Keep cache subscriptions until the final
        // Stopped-phase spend publish, then join Redis deletes before tracing is disposed.
        services.AddHostedService(sp => new RedisVirtualKeyCacheLifecycleHostedService(
            sp.GetService<IVirtualKeyCache>() as RedisVirtualKeyCache));

        services.AddSingleton<IBatchSpendUpdateService>(CreateSpendQueue);
        services.AddSingleton<IBatchJobSpendService>(sp => GetQueue(sp).JobSpend);
        services.AddSingleton<BatchSpendLeaderWorker>(sp => new(GetQueue(sp)));
        services.AddLeaderElectedHostedService<BatchSpendLeaderWorker>(
            sp => sp.GetRequiredService<BatchSpendLeaderWorker>(),
            nameof(BatchSpendUpdateService), ownsInnerService: false);
        services.AddHostedService(sp => new BatchSpendLifecycleHostedService(GetQueue(sp)));
        return services;
    }

    private static BatchSpendUpdateService GetQueue(IServiceProvider services) =>
        (BatchSpendUpdateService)services.GetRequiredService<IBatchSpendUpdateService>();

    private static BatchSpendUpdateService CreateSpendQueue(IServiceProvider services)
    {
        var logger = services.GetRequiredService<ILogger<BatchSpendUpdateService>>();
        var queue = new BatchSpendUpdateService(
            services.GetRequiredService<IServiceScopeFactory>(),
            services.GetRequiredService<RedisConnectionFactory>(),
            services.GetRequiredService<IOptions<BatchSpendingOptions>>(),
            logger,
            services.GetRequiredService<IBillingAlertingService>(),
            services.GetRequiredService<IRedisCircuitBreaker>(),
            services.GetRequiredService<IVirtualKeyRuntimeStore>());

        var cache = services.GetRequiredService<IVirtualKeyCache>();
        queue.SpendUpdatesCompleted += async (keyHashes, cancellationToken) =>
        {
            try
            {
                await cache.InvalidateVirtualKeysAsync(keyHashes, cancellationToken);
                logger.LogDebug("Cache invalidated for {Count} Virtual Keys after batch spend update", keyHashes.Length);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to invalidate cache after batch spend update");
            }
        };
        return queue;
    }
}
