using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Interfaces;

namespace ConduitLLM.Gateway.EventHandlers;

/// <summary>
/// Evicts legacy provider entries when credentials change. ProviderCacheInvalidationHandler
/// independently refreshes active settings, mappings and discovery.
/// </summary>
public sealed class ProviderEventHandler(
    ILogger<ProviderEventHandler> logger,
    IProviderCache? cache = null) :
    IEventHandler<ProviderUpdated>,
    IEventHandler<ProviderDeleted>
{
    public Task HandleAsync(ProviderUpdated message, IEventContext context)
    {
        logger.LogInformation(
            "Provider credential updated: Provider ID {ProviderId}, enabled: {IsEnabled}, changed properties: {ChangedProperties}",
            message.ProviderId, message.IsEnabled, string.Join(", ", message.ChangedProperties));

        return cache?.InvalidateProviderAsync(message.ProviderId) ?? Task.CompletedTask;
    }

    public Task HandleAsync(ProviderDeleted message, IEventContext context)
    {
        logger.LogInformation("Provider credential deleted: Provider ID {ProviderId}", message.ProviderId);
        return cache?.InvalidateProviderAsync(message.ProviderId) ?? Task.CompletedTask;
    }
}
