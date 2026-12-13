using ConduitLLM.Admin.Services;
using ConduitLLM.Functions.Interfaces;
using ConduitLLM.Functions.Security;
using ConduitLLM.Functions.Services;

namespace ConduitLLM.Admin.Endpoints;

internal static class AdminFunctionsFeature
{
    // Offline OpenAPI export needs only the HTTP handler registration.
    internal static IServiceCollection AddAdminFunctionEndpoints(this IServiceCollection services) =>
        services.AddScoped<FunctionConfigurationsEndpoints>();

    internal static IServiceCollection AddAdminFunctionServices(this IServiceCollection services)
    {
        services.AddScoped<FunctionConfigurationWriter>();
        services.AddScoped<IFunctionCostService, FunctionCostService>();
        services.AddScoped<IFunctionCostReader>(sp => sp.GetRequiredService<IFunctionCostService>());
        services.AddScoped<IFunctionCostCalculationService, FunctionCostCalculationService>();
        services.AddSingleton<IFunctionCredentialProtector, FunctionCredentialProtector>();
        services.AddScoped<IFunctionClientFactory, FunctionClientFactory>();
        services.AddScoped<IFunctionExecutionService, FunctionExecutionService>();
        return services;
    }

    internal static void MapAdminFunctionOperations(this IEndpointRouteBuilder app)
    {
        app.MapFunctionExecutionsEndpoints();
        app.MapFunctionCostsEndpoints();
        app.MapFunctionCredentialsEndpoints();
    }
}
