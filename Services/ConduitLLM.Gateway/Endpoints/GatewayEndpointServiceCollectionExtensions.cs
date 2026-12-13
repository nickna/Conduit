using ConduitLLM.Core.Services.Strategies;

namespace ConduitLLM.Gateway.Endpoints;

public static class GatewayEndpointServiceCollectionExtensions
{
    public static IServiceCollection AddGatewayEndpointHandlers(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<AuthEndpoints>();
        services.AddScoped<CompletionsEndpoints>();
        services.AddScoped<DiscoveryEndpoints>();
        services.AddScoped<TasksEndpoints>();
        services.AddScoped<FunctionsEndpoints>();
        services.AddScoped<RerankEndpoints>();
        services.AddScoped<EmbeddingsEndpoints>();
        services.AddScoped<AudioEndpoints>();
        services.AddScoped<MediaEndpoints>();
        services.AddScoped<DownloadsEndpoints>();
        services.AddScoped<ImagesEndpoints>();
        services.AddScoped<Base64MediaProcessor>();
        services.AddScoped<UrlMediaProcessor>();
        services.AddScoped<VideosEndpoints>();
        services.AddScoped<ChatEndpoints>();
        services.AddScoped<IResponsesChatExecutor, ResponsesChatExecutor>();
        services.AddScoped<ResponsesEndpoints>();
        return services;
    }
}
