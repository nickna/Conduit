using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration.Options;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Services;

using Microsoft.Extensions.Options;

namespace ConduitLLM.Admin.Extensions;

internal static class ModelCostServiceCollectionExtensions
{
    internal static void AddAdminModelCosts(this IServiceCollection services)
    {
        services.AddScoped<IAdminModelCostService, AdminModelCostService>();

        services.AddModelCostCache();
        services.AddScoped<ICostCalculationService, CostCalculationService>();

        services.AddOptions<BillingCostCanaryOptions>()
            .BindConfiguration(BillingCostCanaryOptions.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<BillingCostCanaryOptions>, BillingCostCanaryOptionsValidator>();
#if !CONDUIT_NATIVE_AOT
        services.AddLeaderElectedHostedService<ModelCostCanaryHostedService>(nameof(ModelCostCanaryHostedService));
#endif
    }
}
