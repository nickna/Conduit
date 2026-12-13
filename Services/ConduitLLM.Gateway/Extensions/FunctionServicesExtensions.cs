using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Services;
using ConduitLLM.Functions.Interfaces;
using ConduitLLM.Functions.Security;
using ConduitLLM.Functions.Services;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Persistence.Npgsql;

using Npgsql;

namespace ConduitLLM.Gateway.Extensions;

/// <summary>
/// Extension methods for registering function services
/// </summary>
public static class FunctionServicesExtensions
{
    /// <summary>
    /// Adds Gateway function services after the shared repositories have been registered.
    /// </summary>
    public static IServiceCollection AddFunctionServices(this IServiceCollection services)
    {
        // The same fixed-shape durable claim and ledger adapter serves both runtimes.
        services.AddSingleton<IFunctionExecutionIdempotencyStore>(provider =>
            new NpgsqlFunctionExecutionIdempotencyStore(
                provider.GetRequiredService<NpgsqlDataSource>(),
                new NpgsqlVirtualKeyRuntimeStore(provider.GetRequiredService<NpgsqlDataSource>())));

#if !CONDUIT_NATIVE_AOT
        services.AddSingleton<IFunctionExecutionConfigurationStore, EfFunctionExecutionConfigurationStore>();
        services.AddSingleton<IFunctionPricingRuntimeStore, EfFunctionPricingRuntimeStore>();
#endif
        services.AddScoped<IFunctionCostReader, StoreBackedFunctionCostService>();
        services.AddScoped<IFunctionCostCalculationService, FunctionCostCalculationService>();
        services.AddSingleton<IFunctionCredentialProtector, FunctionCredentialProtector>();
        // Both constructor signatures are resolvable. Keep client creation on its existing persistence path.
        services.AddScoped<IFunctionClientFactory>(provider => new FunctionClientFactory(
#if CONDUIT_NATIVE_AOT
            provider.GetRequiredService<IFunctionExecutionConfigurationStore>(),
#else
            provider.GetRequiredService<IFunctionConfigurationRepository>(),
            provider.GetRequiredService<IFunctionCredentialRepository>(),
#endif
            provider.GetRequiredService<IFunctionCredentialProtector>(),
            provider.GetRequiredService<ILoggerFactory>(),
            provider.GetService<IHttpClientFactory>()));
#if CONDUIT_NATIVE_AOT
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
#else
        services.AddScoped<IFunctionExecutionService>(provider =>
            FunctionExecutionService.CreateAuthorizedWithIdempotency(
                provider.GetRequiredService<IFunctionConfigurationRepository>(),
                provider.GetRequiredService<IFunctionCredentialRepository>(),
                provider.GetRequiredService<IFunctionExecutionRepository>(),
                provider.GetRequiredService<IFunctionCostCalculationService>(),
                provider.GetRequiredService<IFunctionClientFactory>(),
                provider.GetRequiredService<IFunctionCredentialProtector>(),
                provider.GetRequiredService<ILogger<FunctionExecutionService>>(),
                provider.GetRequiredService<IFunctionExecutionIdempotencyStore>(),
                provider.GetRequiredService<IVirtualKeyRuntimeStore>()));
#endif
        services.AddScoped<FunctionParameterValidationService>();

        // Register Agentic Function Calling services
#if CONDUIT_NATIVE_AOT
        services.AddScoped<IFunctionDiscoveryService>(provider =>
            FunctionDiscoveryService.CreateAuthorizedWithRuntimePersistence(
                provider.GetRequiredService<IFunctionExecutionConfigurationStore>(),
                provider.GetRequiredService<IFunctionClientFactory>(),
                provider.GetService<IFunctionDiscoveryCacheService>(),
                provider.GetRequiredService<ILogger<FunctionDiscoveryService>>(),
                provider.GetRequiredService<IVirtualKeyRuntimeStore>()));
#else
        services.AddScoped<IFunctionDiscoveryService>(provider =>
            FunctionDiscoveryService.CreateAuthorized(
                provider.GetRequiredService<IFunctionConfigurationRepository>(),
                provider.GetRequiredService<IFunctionClientFactory>(),
                provider.GetService<IFunctionDiscoveryCacheService>(),
                provider.GetRequiredService<ILogger<FunctionDiscoveryService>>(),
                provider.GetRequiredService<IVirtualKeyRuntimeStore>()));
#endif
        services.AddScoped<IAgenticOrchestrationService, AgenticOrchestrationService>();

        return services;
    }
}
