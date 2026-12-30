using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Core.Events;
using ConduitLLM.Gateway.Interfaces;

namespace ConduitLLM.Gateway.Consumers
{
    /// <summary>
    /// One competing Gateway consumer advances the shared rule generation for all replicas.
    /// </summary>
    public class IpFilterCacheInvalidationHandler : IEventHandler<IpFilterChanged>
    {
        private readonly IIpFilterService _ipFilterService;
        private readonly ILogger<IpFilterCacheInvalidationHandler> _logger;

        /// <summary>
        /// Initializes a new instance of the IpFilterCacheInvalidationHandler
        /// </summary>
        public IpFilterCacheInvalidationHandler(
            IIpFilterService ipFilterService,
            ILogger<IpFilterCacheInvalidationHandler> logger)
        {
            _ipFilterService = ipFilterService;
            _logger = logger;
        }

        /// <summary>
        /// Invalidates the live filter-rules cache when an IP filter (or its settings) changes.
        /// </summary>
        public async Task HandleAsync(IpFilterChanged message, IEventContext context)
        {
            _logger.LogInformation(
                "IpFilterChanged received - FilterId: {FilterId}, ChangeType: {ChangeType}, FilterType: {FilterType}, IsEnabled: {IsEnabled}",
                message.FilterId, message.ChangeType, message.FilterType, message.IsEnabled);

            await _ipFilterService.InvalidateCacheAsync(context.CancellationToken);
            _logger.LogInformation("IP filter rules cache invalidated due to filter change event");
        }
    }
}
