using ConduitLLM.Configuration.Extensions;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Gateway.Services;
using StackExchange.Redis;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Services;

public partial class Program
{
    public static void ConfigureCachingServices(WebApplicationBuilder builder)
        => ConfigureCachingServices(builder, ConduitLLM.Configuration.Utilities.RedisUrlParser.ResolveConnectionString());

    private static void ConfigureCachingServices(WebApplicationBuilder builder, string? redisConnectionString)
    {
        builder.Services.AddConduitApplicationCache(builder.Configuration, builder.Environment.EnvironmentName, redisConnectionString);

        // Configure CacheOptions with the parsed Redis connection string for cache services.
        builder.Services.Configure<ConduitLLM.Configuration.Options.CacheOptions>(options =>
        {
            if (!string.IsNullOrEmpty(redisConnectionString))
            {
                options.RedisConnectionString = redisConnectionString;
            }
        });

        builder.Services.AddConduitDistributedLocks();

        // Configure Redis connection multiplexer FIRST (shared across all Redis services)
        if (!string.IsNullOrEmpty(redisConnectionString))
        {
            // Register Redis connection factory for proper connection pooling
#if CONDUIT_NATIVE_AOT
            builder.Services.AddSingleton<ConduitLLM.Configuration.Services.RedisConnectionFactory,
                NativeGatewayRedisConnectionFactory>();
#else
            builder.Services.AddSingleton<ConduitLLM.Configuration.Services.RedisConnectionFactory>();
#endif

            // Use Redis-cached Virtual Key service for high-performance validation
            builder.Services.AddSingleton<IConnectionMultiplexer>(sp =>
            {
                var factory = sp.GetRequiredService<ConduitLLM.Configuration.Services.RedisConnectionFactory>();
                var connectionTask = factory.GetConnectionAsync(redisConnectionString);
                var connection = connectionTask.GetAwaiter().GetResult();
                return connection;
            });

            // Add Redis distributed cache using the connection string directly
            // Note: This creates a separate connection pool from IConnectionMultiplexer
            // which is intentional for distributed cache operations
            builder.Services.AddStackExchangeRedisCache(options =>
            {
                options.Configuration = redisConnectionString;
#if CONDUIT_NATIVE_AOT
                var configuration = options.ConfigurationOptions?.Clone()
                    ?? ConduitLLM.Configuration.Utilities.RedisUrlParser.ParseConfiguration(redisConnectionString);
                NativeGatewayRedisConnectionFactory.ConfigureSocketScheduling(configuration);
                options.ConfigurationOptions = configuration;
#endif
                options.InstanceName = "conduit-tasks:";
            });
        }
        else
        {
            // Fall back to in-memory distributed cache
            builder.Services.AddDistributedMemoryCache();
        }

        // Data Protection reuses the DI-owned multiplexer registered above.
        builder.Services.AddRedisDataProtection(redisConnectionString, "Conduit");

        // Register Virtual Key service with optional Redis caching
        if (!string.IsNullOrEmpty(redisConnectionString))
        {
            // IConnectionMultiplexer and RedisConnectionFactory are already registered above

            builder.Services.AddSingleton<ConduitLLM.Core.Interfaces.IVirtualKeyCache, RedisVirtualKeyCache>();

            // Keep invalidating legacy entries while older Gateways share Redis.
            builder.Services.AddSingleton<ConduitLLM.Core.Interfaces.IProviderCache, RedisProviderCache>();
            builder.Services.AddSingleton<ConduitLLM.Core.Interfaces.IModelCostCache, RedisModelCostCache>();
            if (builder.Configuration.GetValue("CacheInvalidation:InvalidateLegacyModelCosts", true))
            {
                builder.Services.AddSingleton<ConduitLLM.Core.Interfaces.ILegacyModelCostInvalidationQueue>(sp =>
                    sp.GetRequiredService<BatchCacheInvalidationService>());
            }

            builder.Services.AddSingleton<ConduitLLM.Core.Interfaces.IProviderToolCache, RedisProviderToolCache>();

            // Register one scoped implementation behind separate request-time and
            // management contracts. Native builds can replace only the runtime
            // contract without rooting management CRUD in the data plane.
            builder.Services.AddScoped<CachedApiVirtualKeyService>();
            builder.Services.AddScoped<ConduitLLM.Core.Interfaces.IVirtualKeyService>(serviceProvider =>
                serviceProvider.GetRequiredService<CachedApiVirtualKeyService>());
        }
        else
        {
            // Fall back to direct database Virtual Key service
            builder.Services.AddScoped<DirectApiVirtualKeyService>(sp =>
            {
                var virtualKeyRepository = sp.GetRequiredService<IVirtualKeyRepository>();
                var groupRepository = sp.GetRequiredService<IVirtualKeyGroupRepository>();
                var spendHistoryRepository = sp.GetRequiredService<IVirtualKeySpendHistoryRepository>();
                var eventBus = sp.GetService<ConduitLLM.Configuration.Messaging.IEventBus>(); // Optional
                var logger = sp.GetRequiredService<ILogger<ConduitLLM.Gateway.Services.DirectApiVirtualKeyService>>();
                return new DirectApiVirtualKeyService(
                    virtualKeyRepository, groupRepository, spendHistoryRepository, eventBus, logger,
                    sp.GetService<IBatchSpendUpdateService>());
            });
            builder.Services.AddScoped<ConduitLLM.Core.Interfaces.IVirtualKeyService>(sp =>
                sp.GetRequiredService<DirectApiVirtualKeyService>());
        }

#if CONDUIT_NATIVE_AOT
        // Native requests use fixed-shape persistence; management keeps its EF contract.
        builder.Services.AddScoped<ConduitLLM.Core.Interfaces.IVirtualKeyRuntimeService,
            StoreBackedVirtualKeyRuntimeService>();
#else
        builder.Services.AddScoped<ConduitLLM.Core.Interfaces.IVirtualKeyRuntimeService>(sp =>
            sp.GetRequiredService<ConduitLLM.Core.Interfaces.IVirtualKeyService>());
#endif
    }
}
