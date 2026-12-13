using System.Text.Json;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Services;
using ConduitLLM.Functions.Interfaces;
using ConduitLLM.Gateway.Billing;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Persistence.Interfaces;
using Microsoft.Extensions.Options;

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
        services.AddScoped(provider => FunctionsEndpoints.CreateWithRuntimePersistence(
            provider.GetRequiredService<IFunctionExecutionService>(),
            provider.GetRequiredService<IFunctionExecutionConfigurationStore>(),
            provider.GetRequiredService<ConduitLLM.Functions.Services.FunctionParameterValidationService>(),
            provider.GetRequiredService<IEventPublisher>(),
            provider.GetRequiredService<IHttpContextAccessor>(),
            provider.GetRequiredService<ILogger<FunctionsEndpoints>>(),
            provider.GetRequiredService<IProviderErrorTranslator>(),
            provider.GetRequiredService<ISpendReservationService>()));
        services.AddScoped<RerankEndpoints>();
        services.AddScoped<EmbeddingsEndpoints>();
        services.AddScoped<AudioEndpoints>();
        services.AddScoped<MediaEndpoints>();
        services.AddScoped<DownloadsEndpoints>();
        services.AddImageEndpoints();
        services.AddScoped<VideosEndpoints>();
        services.AddScoped(provider => ChatEndpoints.CreateWithRuntimePersistence(
            provider.GetRequiredService<Conduit>(),
            provider.GetRequiredService<ILogger<ChatEndpoints>>(),
            provider.GetRequiredService<IModelProviderMappingReader>(),
            provider.GetRequiredService<JsonSerializerOptions>(),
            provider.GetRequiredService<IEventPublisher>(),
            provider.GetRequiredService<IGlobalSettingsCacheService>(),
            provider.GetRequiredService<IUsageEstimationService>(),
            provider.GetRequiredService<IFunctionExecutionConfigurationStore>(),
            provider.GetService<IOptions<UsageTrackingOptions>>(),
            provider.GetService<IChatSpendEstimator>(),
            provider.GetService<ISpendReservationService>(),
            provider.GetService<IOptions<BillingAdmissionOptions>>(),
            provider.GetService<IHttpContextAccessor>(),
            provider.GetService<IProviderErrorTranslator>(),
            provider.GetService<ICostCalculationService>(),
            provider.GetService<IToolCostCalculationService>()));
        services.AddScoped<IResponsesChatExecutor, ResponsesChatExecutor>();
        services.AddScoped<ResponsesEndpoints>();
        return services;
    }
}
