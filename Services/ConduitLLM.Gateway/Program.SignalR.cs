using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Options;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Gateway.Interfaces;
using ConduitLLM.Gateway.Serialization;
using Microsoft.AspNetCore.SignalR;

public partial class Program
{
    public static void ConfigureSignalRServices(WebApplicationBuilder builder)
    {
        var redisConnectionString = RequireRedisConfiguration();

        // Register VirtualKeyHubFilter for SignalR authentication
        builder.Services.AddScoped<ConduitLLM.Gateway.Authentication.VirtualKeyHubFilter>();

        // The runtime validates Redis before constructing its dependency graph.
        builder.Services.AddSingleton<ConduitLLM.Core.Services.IVirtualKeyRateLimitService, ConduitLLM.Core.Services.RedisVirtualKeyRateLimitService>();
        builder.Services.AddSingleton<ConduitLLM.Core.Services.ISignalRRateLimitService, ConduitLLM.Core.Services.RedisSignalRRateLimitService>();

        // Register SignalR rate limit filter
        builder.Services.AddSingleton<ConduitLLM.Gateway.Authentication.VirtualKeySignalRRateLimitFilter>();

        // Register SignalR metrics
        builder.Services.AddSingleton<ConduitLLM.Gateway.Metrics.SignalRMetrics>();
        builder.Services.AddSingleton<ConduitLLM.Gateway.Interfaces.ISignalRMetrics>(sp => sp.GetRequiredService<ConduitLLM.Gateway.Metrics.SignalRMetrics>());

        // Register SignalR metrics filter
        builder.Services.AddSingleton<ConduitLLM.Gateway.Filters.SignalRMetricsFilter>();

        // Register SignalR error handling filter
        builder.Services.AddSingleton<ConduitLLM.Gateway.Filters.SignalRErrorHandlingFilter>();

        // Register SignalR authentication service
        builder.Services.AddScoped<ConduitLLM.Gateway.Authentication.ISignalRAuthenticationService, ConduitLLM.Gateway.Authentication.SignalRAuthenticationService>();

        // Add SignalR with shared configuration (MessagePack, Redis backplane)
        var signalRRedisConnectionString = builder.Configuration.GetConnectionString("RedisSignalR") ?? redisConnectionString;
        builder.Services.AddConduitSignalR(
            builder.Environment,
            signalRRedisConnectionString,
            redisChannelPrefix: "conduit_signalr:",
            redisDatabase: 2,
            serviceName: "Conduit",
            configureHubOptions: options =>
            {
                options.AddFilter<ConduitLLM.Gateway.Filters.SignalRMetricsFilter>();
                options.AddFilter<ConduitLLM.Gateway.Filters.SignalRErrorHandlingFilter>();
                options.AddFilter<ConduitLLM.Gateway.Authentication.VirtualKeyHubFilter>();
                options.AddFilter<ConduitLLM.Gateway.Authentication.VirtualKeySignalRRateLimitFilter>();
            },
            additionalPayloadResolver: GatewaySignalRJsonContext.Default);

        // Register settings refresh service for runtime configuration updates
        builder.Services.AddSingleton<ISettingsRefreshService, SettingsRefreshService>();

        // Register video generation notification service
        builder.Services.AddSingleton<IVideoGenerationNotificationService, VideoGenerationNotificationService>();

        // Register image generation notification service
        builder.Services.AddSingleton<IImageGenerationNotificationService, ImageGenerationNotificationService>();

        // Register virtual key management notification service
        builder.Services.AddSingleton<IVirtualKeyManagementNotificationService, VirtualKeyManagementNotificationService>();
        // Every Gateway node revalidates its own connected management audiences,
        // including clients receiving publications from the Redis backplane.
        builder.Services.AddSingleton<VirtualKeyManagementAudienceService>();
        builder.Services.AddSingleton<IVirtualKeyManagementAudienceService>(sp =>
            sp.GetRequiredService<VirtualKeyManagementAudienceService>());
        builder.Services.AddHostedService(sp => sp.GetRequiredService<VirtualKeyManagementAudienceService>());

        // Register billing alerting service for critical failure notifications
        builder.Services.AddSingleton<ConduitLLM.Configuration.Interfaces.IBillingAlertingService, ConduitLLM.Configuration.Services.BillingAlertingService>();

        // Register Redis circuit breaker configuration
        builder.Services.Configure<ConduitLLM.Configuration.Options.RedisCircuitBreakerOptions>(
            builder.Configuration.GetSection("RedisCircuitBreaker"));
        builder.Services.AddSingleton<Microsoft.Extensions.Options.IValidateOptions<RedisCircuitBreakerOptions>,
            RedisCircuitBreakerOptionsValidator>();

        // Register SignalR connection limit configuration
        builder.Services.AddOptions<SignalRConnectionOptions>()
            .Bind(builder.Configuration.GetSection(SignalRConnectionOptions.SectionName))
            .ValidateOnStart();
        builder.Services.AddSingleton<Microsoft.Extensions.Options.IValidateOptions<SignalRConnectionOptions>,
            SignalRConnectionOptionsValidator>();

        // Register Redis circuit breaker service
        builder.Services.AddSingleton<ConduitLLM.Configuration.Interfaces.IRedisCircuitBreaker, ConduitLLM.Configuration.Services.RedisCircuitBreaker>();

        // Keep cache subscriptions alive through Batch's final Stopped-phase publish,
        // then unsubscribe and join their Redis deletes before DI disposes tracing.
        builder.Services.AddHostedService(sp => new RedisVirtualKeyCacheLifecycleHostedService(
            sp.GetService<ConduitLLM.Core.Interfaces.IVirtualKeyCache>() as RedisVirtualKeyCache));

        // Register batch spend update service for optimized Virtual Key operations
        // Use factory to prevent auto-discovery by ASP.NET Core - register ONLY via interface
        builder.Services.AddSingleton<IBatchSpendUpdateService>(serviceProvider =>
        {
            var logger = serviceProvider.GetRequiredService<ILogger<ConduitLLM.Configuration.Services.BatchSpendUpdateService>>();
            var serviceScopeFactory = serviceProvider.GetRequiredService<IServiceScopeFactory>();
            var redisConnectionFactory = serviceProvider.GetRequiredService<ConduitLLM.Configuration.Services.RedisConnectionFactory>();
            var options = serviceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<ConduitLLM.Configuration.Options.BatchSpendingOptions>>();
            var alertingService = serviceProvider.GetRequiredService<ConduitLLM.Configuration.Interfaces.IBillingAlertingService>();
            var circuitBreaker = serviceProvider.GetService<ConduitLLM.Configuration.Interfaces.IRedisCircuitBreaker>();
            var runtimeStore = serviceProvider.GetRequiredService<ConduitLLM.Persistence.Interfaces.IVirtualKeyRuntimeStore>();
            var batchService = new ConduitLLM.Configuration.Services.BatchSpendUpdateService(
                serviceScopeFactory,
                redisConnectionFactory,
                options,
                logger,
                alertingService,
                circuitBreaker,
                runtimeStore);

            // Wire up cache invalidation event if Redis cache is available
            var cache = serviceProvider.GetService<ConduitLLM.Core.Interfaces.IVirtualKeyCache>();
            if (cache != null)
            {
                batchService.SpendUpdatesCompleted += async (keyHashes, cancellationToken) =>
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
            }

            return batchService;
        });
        builder.Services.AddSingleton<IBatchJobSpendService>(sp =>
            ((ConduitLLM.Configuration.Services.BatchSpendUpdateService)sp.GetRequiredService<IBatchSpendUpdateService>()).JobSpend);
        builder.Services.AddSingleton<ConduitLLM.Configuration.Services.BatchSpendLeaderWorker>(sp =>
            new((ConduitLLM.Configuration.Services.BatchSpendUpdateService)sp.GetRequiredService<IBatchSpendUpdateService>()));
        builder.Services.AddLeaderElectedHostedService<ConduitLLM.Configuration.Services.BatchSpendLeaderWorker>(
            sp => sp.GetRequiredService<ConduitLLM.Configuration.Services.BatchSpendLeaderWorker>(),
            "BatchSpendUpdateService", ownsInnerService: false);
        builder.Services.AddHostedService(sp => new ConduitLLM.Configuration.Services.BatchSpendLifecycleHostedService(
            (ConduitLLM.Configuration.Services.BatchSpendUpdateService)sp.GetRequiredService<IBatchSpendUpdateService>()));
    }
}
