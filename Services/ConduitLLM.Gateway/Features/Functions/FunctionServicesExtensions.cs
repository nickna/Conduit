using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Services;
using ConduitLLM.Functions.Interfaces;
using ConduitLLM.Functions.Security;
using ConduitLLM.Functions.Services;
using ConduitLLM.Gateway.Billing;
using ConduitLLM.Gateway.Endpoints;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Persistence.Npgsql;

using Npgsql;

namespace ConduitLLM.Gateway.Extensions;

/// <summary>
/// Extension methods for registering function services
/// </summary>
public static class FunctionServicesExtensions
{
    internal static IServiceCollection AddFunctionEndpoints(this IServiceCollection services) =>
        services.AddScoped(provider => FunctionsEndpoints.CreateWithRuntimePersistence(
            provider.GetRequiredService<IFunctionExecutionService>(),
            provider.GetRequiredService<IFunctionExecutionConfigurationStore>(),
            provider.GetRequiredService<FunctionParameterValidationService>(),
            provider.GetRequiredService<IEventPublisher>(),
            provider.GetRequiredService<IHttpContextAccessor>(),
            provider.GetRequiredService<ILogger<FunctionsEndpoints>>(),
            provider.GetRequiredService<IProviderErrorTranslator>(),
            provider.GetRequiredService<ISpendReservationService>()));

    /// <summary>Register function execution, pricing, discovery and orchestration for Gateway.</summary>
    public static IServiceCollection AddFunctionServices(this IServiceCollection services)
    {
        // The same fixed-shape durable claim and ledger adapter serves both runtimes.
        services.AddSingleton<IFunctionExecutionIdempotencyStore>(provider =>
            new NpgsqlFunctionExecutionIdempotencyStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                new NpgsqlVirtualKeyRuntimeStore(provider.GetRequiredService<NpgsqlDataSource>())));

#if !CONDUIT_NATIVE_AOT
        // NativeRuntimePersistenceExtensions supplies the same ports for native Gateway.
        services.AddSingleton<IFunctionExecutionConfigurationStore, EfFunctionExecutionConfigurationStore>();
        services.AddSingleton<IFunctionExecutionRuntimeReader, EfFunctionExecutionRuntimeReader>();
        services.AddSingleton<IFunctionExecutionRuntimeWriter, EfFunctionExecutionRuntimeWriter>();
        services.AddSingleton<IFunctionPricingRuntimeStore, EfFunctionPricingRuntimeStore>();
#endif
        services.AddScoped<IFunctionCostReader, StoreBackedFunctionCostService>();
        services.AddScoped<IFunctionCostCalculationService, FunctionCostCalculationService>();
        services.AddSingleton<IFunctionCredentialProtector, FunctionCredentialProtector>();
        services.AddScoped<IFunctionClientFactory>(provider => new FunctionClientFactory(
            provider.GetRequiredService<IFunctionExecutionConfigurationStore>(),
            provider.GetRequiredService<IFunctionCredentialProtector>(),
            provider.GetRequiredService<ILoggerFactory>(),
            provider.GetService<IHttpClientFactory>()));
        services.AddScoped<IFunctionExecutionService>(provider =>
            FunctionExecutionService.CreateAuthorizedWithRuntimePersistence(
                provider.GetRequiredService<IFunctionExecutionConfigurationStore>(),
                provider.GetRequiredService<IFunctionExecutionRuntimeWriter>(),
                provider.GetRequiredService<IFunctionExecutionRuntimeReader>(),
                provider.GetRequiredService<IFunctionCostCalculationService>(),
                provider.GetRequiredService<IFunctionClientFactory>(),
                provider.GetRequiredService<IFunctionCredentialProtector>(),
                provider.GetRequiredService<ILogger<FunctionExecutionService>>(),
                provider.GetRequiredService<IFunctionExecutionIdempotencyStore>(),
                provider.GetRequiredService<IVirtualKeyRuntimeStore>()));
        services.AddScoped<FunctionParameterValidationService>();

        // Register Agentic Function Calling services
        services.AddScoped<IFunctionDiscoveryService>(provider =>
            FunctionDiscoveryService.CreateAuthorizedWithRuntimePersistence(
                provider.GetRequiredService<IFunctionExecutionConfigurationStore>(),
                provider.GetRequiredService<IFunctionClientFactory>(),
                provider.GetService<IFunctionDiscoveryCacheService>(),
                provider.GetRequiredService<ILogger<FunctionDiscoveryService>>(),
                provider.GetRequiredService<IVirtualKeyRuntimeStore>()));
        services.AddScoped<IAgenticOrchestrationService, AgenticOrchestrationService>();

        return services;
    }
}
