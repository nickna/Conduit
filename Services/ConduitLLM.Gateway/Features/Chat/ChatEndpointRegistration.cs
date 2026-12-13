using System.Text.Json;

using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Services;
using ConduitLLM.Gateway.Billing;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Persistence.Interfaces;

using Microsoft.Extensions.Options;

namespace ConduitLLM.Gateway.Endpoints;

internal static class ChatEndpointRegistration
{
    internal static IServiceCollection AddChatEndpoints(this IServiceCollection services) =>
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
}
