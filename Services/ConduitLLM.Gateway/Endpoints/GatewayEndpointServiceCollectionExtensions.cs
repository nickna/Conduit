using ConduitLLM.Gateway.Extensions;

namespace ConduitLLM.Gateway.Endpoints;

public static class GatewayEndpointServiceCollectionExtensions
{
    public static IServiceCollection AddGatewayEndpointHandlers(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<AuthEndpoints>();
        services.AddScoped<CompletionsEndpoints>();
        services.AddScoped<DiscoveryEndpoints>();
        services.AddScoped<AsyncTaskCancellation>();
        services.AddScoped<TasksEndpoints>();
        services.AddFunctionEndpoints();
        services.AddScoped<RerankEndpoints>();
        services.AddScoped<EmbeddingsEndpoints>();
        services.AddScoped<AudioEndpoints>();
        services.AddScoped<MediaEndpoints>();
        services.AddScoped<DownloadsEndpoints>();
        services.AddImageEndpoints();
        services.AddScoped<VideosEndpoints>();
        services.AddChatEndpoints();
        services.AddScoped<IResponsesChatExecutor, ResponsesChatExecutor>();
        services.AddScoped<ResponsesEndpoints>();
        return services;
    }
}
