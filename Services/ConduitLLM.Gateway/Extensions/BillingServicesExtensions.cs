using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Services;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Services;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Gateway.Billing;
using ConduitLLM.Gateway.UsageTracking;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Persistence.Npgsql;
using Microsoft.EntityFrameworkCore;

namespace ConduitLLM.Gateway.Extensions;

/// <summary>
/// Extension methods for registering billing and pricing services
/// </summary>
public static class BillingServicesExtensions
{
    /// <summary>
    /// Adds billing and pricing services including cost calculation, billing audit, and pricing rules engine
    /// </summary>
    public static IServiceCollection AddBillingAndPricingServices(this IServiceCollection services)
    {
        // Native request billing caches positive fixed-shape costs by ID. The
        // separate payload namespace preserves JIT/Admin's complete EF graphs.
#if CONDUIT_NATIVE_AOT
        services.AddScoped<StoreBackedModelCostService>();
        services.AddScoped(provider =>
            ActivatorUtilities.CreateInstance<FusionModelCostReader>(provider,
                provider.GetRequiredService<StoreBackedModelCostService>(), ModelCostCacheProfile.NativeRuntime));
#else
        services.AddScoped<ModelCostReader>();
        services.AddScoped(provider =>
            ActivatorUtilities.CreateInstance<FusionModelCostReader>(provider, provider.GetRequiredService<ModelCostReader>()));
#endif
        services.AddScoped<IModelCostReader>(provider => provider.GetRequiredService<FusionModelCostReader>());
        services.AddScoped<IModelCostCacheInvalidator>(provider => provider.GetRequiredService<FusionModelCostReader>());

        // Cost calculation service
        services.AddScoped<ICostCalculationService, CostCalculationService>();
        services.AddScoped<IChatSpendEstimator, ChatSpendEstimator>();
        services.AddScoped<ISpendReservationService, SpendReservationService>();
        services.AddScoped<IRequestAccountingContext, RequestAccountingContext>();

        // Tool cost calculation service for provider tool billing
        // Singleton: uses IDbContextFactory for database access and optional IProviderToolCache
        services.AddSingleton<IToolCostCalculationService>(sp =>
        {
            var contextFactory = sp.GetRequiredService<IDbContextFactory<ConduitDbContext>>();
            var logger = sp.GetRequiredService<ILogger<ToolCostCalculationService>>();
            var cache = sp.GetService<IProviderToolCache>(); // Optional
            return new ToolCostCalculationService(contextFactory, logger, cache);
        });

        // Ephemeral key service for direct browser-to-API authentication (used for all direct access including SignalR)
        services.AddScoped<IEphemeralKeyService, EphemeralKeyService>();

#if CONDUIT_NATIVE_AOT
        services.AddSingleton<IBillingAuditRuntimeWriter, NpgsqlBillingAuditRuntimeWriter>();
#endif
        services.AddBillingAudit();

        services.AddOptions<ConduitLLM.Configuration.Options.BillingReconciliationOptions>()
            .BindConfiguration(ConduitLLM.Configuration.Options.BillingReconciliationOptions.SectionName)
            // RangeAttribute's double bounds can round decimal values across the
            // limit. Preserve the existing exact billing thresholds as well.
            .Validate(options => options.RelativeThreshold is >= 0m and <= 1m &&
                    options.AbsoluteThresholdUsd is >= 0m and <= 1_000_000m,
                "BillingReconciliation settings are outside their supported ranges.")
            .ValidateOnStart();
        services.AddSingleton<Microsoft.Extensions.Options.IValidateOptions<ConduitLLM.Configuration.Options.BillingReconciliationOptions>,
            ConduitLLM.Configuration.Options.BillingReconciliationOptionsValidator>();
#if !CONDUIT_NATIVE_AOT
        services.AddSingleton<BillingReconciliationService>();
        services.AddLeaderElectedHostedService<BillingReconciliationService>(
            provider => provider.GetRequiredService<BillingReconciliationService>(),
            "BillingReconciliationService", ownsInnerService: false);
#endif

        services.AddPricingRulesAndAudit();

        return services;
    }
}
