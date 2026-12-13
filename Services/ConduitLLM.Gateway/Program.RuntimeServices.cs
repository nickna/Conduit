using ConduitLLM.Core.Extensions;
using ConduitLLM.Gateway.Endpoints;
using ConduitLLM.Gateway.Extensions;

public partial class Program
{
    /// <summary>Registers the complete normal Gateway host graph.</summary>
    public static void ConfigureRuntimeServices(WebApplicationBuilder builder)
    {
        var redis = RequireRedisConfiguration();
        builder.Host.UseDefaultServiceProvider(options =>
        {
            options.ValidateOnBuild = true;
            options.ValidateScopes = true;
        });
        ConfigureCoreServices(builder);
        ConfigureSecurityServices(builder);
        ConfigureCachingServices(builder, redis);
        ConfigureMessagingServices(builder);
        ConfigureSignalRServices(builder, redis);
        builder.Services.AddGatewaySpendProcessing(builder.Configuration);
        builder.Services.AddMediaServices(builder.Configuration);
        builder.Services.AddGatewayBatches(builder.Configuration);
        builder.Services.AddGatewayEndpointHandlers();
        ConfigureOpenApiServices(builder);
        ConfigureMonitoringServices(builder, redis);
        builder.Services.AddConduitRateLimiting(builder.Configuration, redis);
    }
}
