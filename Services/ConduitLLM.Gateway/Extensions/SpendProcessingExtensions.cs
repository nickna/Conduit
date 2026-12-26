using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Options;
using ConduitLLM.Configuration.Services;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Gateway.Billing;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Persistence.Npgsql;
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

        // Both managed and native hosts authorize new work against the same durable binding.
        services.AddSingleton<IFundingAdmissionReader, NpgsqlFundingAdmissionReader>();
        services.AddSingleton<RedisPendingSpendReader>();
        SubscriptionPolicyClient.Register(services, configuration);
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
            services.GetRequiredService<IVirtualKeyRuntimeStore>(),
            services.GetRequiredService<RedisConnectionFactory>(),
            services.GetRequiredService<IOptions<BatchSpendingOptions>>(),
            logger,
            services.GetRequiredService<IBillingAlertingService>(),
            services.GetRequiredService<IRedisCircuitBreaker>());

        var cache = services.GetRequiredService<IVirtualKeyCache>();
        // The queue awaits each subscriber, logs failures and propagates shutdown cancellation.
        queue.SpendUpdatesCompleted += cache.InvalidateVirtualKeysAsync;
        return queue;
    }
}
