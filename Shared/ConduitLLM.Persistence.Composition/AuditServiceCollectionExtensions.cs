using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Services;
using ConduitLLM.Core.Services;
using ConduitLLM.Functions.Interfaces;
using ConduitLLM.Persistence.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ConduitLLM.Core.Extensions;

/// <summary>Composes per-host billing and pricing queues with the selected persistence profile.</summary>
public static class AuditServiceCollectionExtensions
{
    public static IServiceCollection AddBillingAudit(this IServiceCollection services)
    {
#if CONDUIT_NATIVE_AOT
        // The executable selects the native writer. Native queues flush locally without EF retention.
        services.AddSingleton<IBillingAuditService>(provider => BillingAuditService.CreateWithRuntimePersistence(
            provider,
            provider.GetRequiredService<IBillingAuditRuntimeWriter>(),
            provider.GetRequiredService<ILogger<BillingAuditService>>()));
        services.AddSingleton<IHostedService>(provider => (BillingAuditService)provider.GetRequiredService<IBillingAuditService>());
#else
        services.AddSingleton<IBillingAuditService, BillingAuditService>();
        services.AddAuditWorkers(nameof(BillingAuditService),
            provider => (BillingAuditService)provider.GetRequiredService<IBillingAuditService>());
#endif
        return services;
    }

    public static IServiceCollection AddPricingRulesAndAudit(this IServiceCollection services)
    {
        services.AddScoped<IPricingRulesEvaluator, PricingRulesEvaluator>();
        services.AddScoped<IPricingRulesValidator, PricingRulesValidator>();
        services.AddPricingRulesCache();

#if !CONDUIT_NATIVE_AOT
        // Even without hosted startup the evaluator can trigger a threshold flush.
        // Omit the EF pricing queue entirely in native builds.
        services.AddSingleton<IPricingAuditService, PricingAuditService>();
        services.AddAuditWorkers(nameof(PricingAuditService),
            provider => (PricingAuditService)provider.GetRequiredService<IPricingAuditService>());
#endif
        return services;
    }

#if !CONDUIT_NATIVE_AOT
    private static void AddAuditWorkers<TEvent>(this IServiceCollection services, string name,
        Func<IServiceProvider, BatchAuditServiceBase<TEvent>> queue) where TEvent : class, IAuditEvent
    {
        // Every replica drains its own queue. Only the elected replica deletes old rows.
        services.AddSingleton<IHostedService>(provider => new BatchAuditQueueHostedService(queue(provider)));
        services.AddLeaderElectedHostedService<BatchAuditRetentionHostedService>(
            provider => new BatchAuditRetentionHostedService(
                queue(provider).RunDataRetentionAsync,
                provider.GetRequiredService<ILogger<BatchAuditRetentionHostedService>>()),
            name, ownsInnerService: true);
    }
#endif
}
