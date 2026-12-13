using ConduitLLM.Configuration.Messaging.Wolverine;
using ConduitLLM.Core.Consumers;
using ConduitLLM.Core.Events;

using Wolverine;

namespace ConduitLLM.Core.Extensions;

/// <summary>Cache invalidation events consumed by both Gateway and Admin.</summary>
public static class SharedCacheInvalidationMessagingExtensions
{
    public static void AddSharedCacheInvalidationSubscriptions(this WolverineOptions options)
    {
        options.AddEventSubscription<GlobalSettingChanged, GlobalSettingCacheInvalidationHandler>();
        options.AddEventSubscription<GlobalSettingsReloadRequested, GlobalSettingsReloadHandler>();
        options.AddEventSubscription<FunctionConfigurationChanged, FunctionConfigurationCacheInvalidationHandler>();
        options.AddEventSubscription<FunctionDiscoveryCacheInvalidationRequested,
            FunctionDiscoveryCacheInvalidationRequestHandler>();
    }
}
