using ConduitLLM.Configuration.Options;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Gateway.Interfaces;
using ConduitLLM.Gateway.Serialization;
using Microsoft.AspNetCore.SignalR;

public partial class Program
{
    public static void ConfigureSignalRServices(WebApplicationBuilder builder)
        => ConfigureSignalRServices(builder, RequireRedisConfiguration());

    private static void ConfigureSignalRServices(WebApplicationBuilder builder, string redisConnectionString)
    {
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

        // Register SignalR connection limit configuration
        builder.Services.AddOptions<SignalRConnectionOptions>()
            .Bind(builder.Configuration.GetSection(SignalRConnectionOptions.SectionName))
            .ValidateOnStart();
        builder.Services.AddSingleton<Microsoft.Extensions.Options.IValidateOptions<SignalRConnectionOptions>,
            SignalRConnectionOptionsValidator>();
    }
}
