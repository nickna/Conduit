using ConduitLLM.Configuration.Messaging.Wolverine;
using ConduitLLM.Core.Events;
using ConduitLLM.Gateway.Consumers;
using ConduitLLM.Gateway.EventHandlers;

using Wolverine;

namespace ConduitLLM.Gateway.Extensions;

/// <summary>Gateway-only cache invalidation and notifications on the default queue.</summary>
public static class CacheInvalidationMessagingExtensions
{
    public static void AddGatewayCacheInvalidationSubscriptions(this WolverineOptions options)
    {
        options.AddEventSubscription<VirtualKeyUpdated, VirtualKeyCacheInvalidationHandler>();
        options.AddEventSubscription<VirtualKeyCreated, VirtualKeyCacheInvalidationHandler>();
        options.AddEventSubscription<VirtualKeyDeleted, VirtualKeyCacheInvalidationHandler>();
        options.AddEventSubscription<SpendUpdated, VirtualKeyCacheInvalidationHandler, SpendUpdatedHandler>();
        options.AddEventSubscription<SpendThresholdExceeded, SpendThresholdAlertHandler>();

        options.AddEventSubscription<ProviderCreated, ProviderCacheInvalidationHandler>();
        options.AddEventSubscription<ProviderUpdated, ProviderEventHandler, ProviderCacheInvalidationHandler>();
        options.AddEventSubscription<ProviderDeleted, ProviderEventHandler, ProviderCacheInvalidationHandler>();

        options.AddEventSubscription<ModelUpdated, ModelCacheInvalidationHandler>();
        options.AddEventSubscription<DiscoveryCacheInvalidationRequested, DiscoveryCacheInvalidationHandler>();
        options.AddEventSubscription<AsyncTaskCreated, AsyncTaskCacheInvalidationHandler>();
        options.AddEventSubscription<AsyncTaskUpdated, AsyncTaskCacheInvalidationHandler>();
        options.AddEventSubscription<AsyncTaskDeleted, AsyncTaskCacheInvalidationHandler>();
        options.AddEventSubscription<MediaGenerationCompleted, MediaLifecycleHandler>();
        options.AddEventSubscription<VideoGenerationStarted, VideoGenerationStartedHandler>();
        options.AddEventSubscription<MediaCleanupAlertRaised, MediaCleanupAlertHandler>();

        options.AddEventSubscription<ModelMappingChanged, ModelMappingCacheInvalidationHandler>();
        options.AddEventSubscription<ModelCostChanged, ModelCostCacheInvalidationHandler>();
        options.AddEventSubscription<IpFilterChanged, IpFilterCacheInvalidationHandler>();
        options.AddEventSubscription<ProviderToolChanged, ProviderToolCacheInvalidationHandler>();

        // Admin publishes the credential events from Configuration.Events.
        options.AddEventSubscription<Configuration.Events.ProviderKeyCredentialCreated,
            ProviderKeyCredentialCacheInvalidationHandler>();
        options.AddEventSubscription<Configuration.Events.ProviderKeyCredentialUpdated,
            ProviderKeyCredentialCacheInvalidationHandler>();
        options.AddEventSubscription<Configuration.Events.ProviderKeyCredentialDeleted,
            ProviderKeyCredentialCacheInvalidationHandler>();
        options.AddEventSubscription<Configuration.Events.ProviderKeyCredentialPrimaryChanged,
            ProviderKeyCredentialCacheInvalidationHandler>();
        options.AddEventSubscription<Configuration.Events.ProviderKeyDisabledEvent,
            ProviderKeyCredentialCacheInvalidationHandler, ProviderKeyStatusNotificationHandler>();
        options.AddEventSubscription<Configuration.Events.ProviderKeyReenabledEvent,
            ProviderKeyCredentialCacheInvalidationHandler, ProviderKeyStatusNotificationHandler>();
    }
}
