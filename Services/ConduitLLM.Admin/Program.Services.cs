using ConduitLLM.Admin.Extensions;
using ConduitLLM.Configuration.Extensions;
using ConduitLLM.Configuration.Options;
using ConduitLLM.Configuration.Utilities;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Services;
using ConduitLLM.Providers.Extensions;

namespace ConduitLLM.Admin;

public partial class Program
{
    /// <summary>
    /// Configures core application services: DI registrations, Redis, SignalR, distributed cache.
    /// </summary>
    internal static void ConfigureCoreServices(WebApplicationBuilder builder, ILogger startupLogger)
    {
        // Add leader election service for distributed background service coordination
        builder.Services.AddLeaderElection();
        startupLogger.LogInformation("Leader election service configured for background service coordination");

        // Add Core services
        builder.Services.AddCoreServices(builder.Configuration, startupLogger);
        builder.Services.AddAsyncTaskServices();
        builder.Services.AddSingleton<IEventPublisher, EventPublisher>();

        // Add Configuration services
        builder.Services.AddConfigurationServices(builder.Configuration);
        builder.Services.AddSingleton<ConduitLLM.Persistence.Funding.IFundingStore, ConduitLLM.Persistence.Npgsql.NpgsqlFundingStore>();
        builder.Services.AddSingleton<ConduitLLM.Configuration.Services.RedisPendingSpendReader>();

        // Add Provider services (needed for ILLMClientFactory)
        builder.Services.AddProviderServices();

        // Register named provider HttpClients so resilience policies attach to provider
        // traffic (key verification, model discovery) in the Admin API as well
        builder.Services.AddLLMProviderHttpClients();

        // Only host Redis enables the shared application cache, Data Protection and
        // optional Admin features. Legacy Cache settings select the unkeyed IDistributedCache.
        var hostRedis = RedisUrlParser.ResolveConnectionString();
        builder.Services.AddAdminServices(builder.Configuration, redisConfigured: hostRedis is not null);
        builder.Services.AddConduitApplicationCache(builder.Configuration, builder.Environment.EnvironmentName, hostRedis ?? string.Empty);
        builder.Services.AddRedisDataProtection(hostRedis, "Conduit");
        ConfigureDistributedCache(builder, hostRedis, startupLogger);

        // Cross-service liveness heartbeat store (#1067): records the Gateway heartbeat the
        // Admin consumes over the event bus so the health dashboard reports the Gateway's real
        // status. Singleton so its in-process fallback (used when Redis is absent) is shared
        // between the event handler (writer) and the dashboard endpoint (reader).
        builder.Services.AddSingleton<ConduitLLM.Admin.Interfaces.IServiceHeartbeatStore, ConduitLLM.Admin.Services.ServiceHeartbeatStore>();
        builder.Services.AddHostedService<ConduitLLM.Admin.Services.AdminHeartbeatPublisher>();

        // Add media lifecycle services (scheduler, storage, distributed locking)
        builder.Services.AddMediaLifecycleServices(builder.Configuration, redisConfigured: hostRedis is not null);
        builder.Services.AddBatchObjectStorage(builder.Configuration);
        builder.Services.AddScoped<Services.IAdminBatchActions, Services.AdminBatchActions>();

        // Add OpenRouter metadata sync (drift detection + review + scheduled job)
        builder.Services.AddOpenRouterSyncServices(builder.Configuration);
    }

    private static void ConfigureDistributedCache(WebApplicationBuilder builder, string? hostRedis, ILogger logger)
    {
        var connection = hostRedis;
        var instanceName = "conduit:";
        if (connection is null)
        {
            // CacheOptions.CacheType infers Redis from a connection string. The legacy
            // distributed cache requires an explicit opt-in, even when a string is present.
            var legacy = builder.Configuration.GetSection(CacheOptions.SectionName);
            if (string.Equals(legacy[nameof(CacheOptions.CacheType)], "Redis", StringComparison.OrdinalIgnoreCase))
            {
                connection = legacy[nameof(CacheOptions.RedisConnectionString)];
                instanceName = legacy[nameof(CacheOptions.RedisInstanceName)] ?? "conduitllm-cache";
            }
        }

        if (string.IsNullOrEmpty(connection))
        {
            builder.Services.AddDistributedMemoryCache();
            logger.LogWarning("Using in-memory cache — ephemeral keys will not work across instances");
            return;
        }

        builder.Services.AddStackExchangeRedisCache(options =>
        {
            options.Configuration = connection;
            options.InstanceName = instanceName;
        });
        logger.LogInformation("Distributed cache configured with Redis");
    }
}
