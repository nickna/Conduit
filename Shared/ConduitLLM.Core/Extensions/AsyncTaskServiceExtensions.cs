using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Options;
using ConduitLLM.Core.Services;
using ConduitLLM.Persistence.Interfaces;

using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ConduitLLM.Core.Extensions;

public static class AsyncTaskServiceExtensions
{
    /// <summary>Registers the durable async-task service for any Conduit host.</summary>
    public static IServiceCollection AddAsyncTaskServices(this IServiceCollection services)
    {
        services.AddOptions<AsyncTaskRetentionOptions>()
            .BindConfiguration(AsyncTaskRetentionOptions.SectionName);

        services.AddScoped<IAsyncTaskService>(serviceProvider =>
        {
            var store = serviceProvider.GetRequiredService<IAsyncTaskRuntimeStore>();
            var cache = serviceProvider.GetRequiredService<IDistributedCache>();
            var eventBus = serviceProvider.GetService<IEventBus>();
            var logger = serviceProvider.GetRequiredService<ILogger<HybridAsyncTaskService>>();
            var terminalWriter = serviceProvider.GetService<IMediaTaskTerminalWriter>();

            return eventBus is null
                ? new HybridAsyncTaskService(store, cache, logger, terminalWriter)
                : new HybridAsyncTaskService(store, cache, eventBus, logger, terminalWriter);
        });

        return services;
    }
}
