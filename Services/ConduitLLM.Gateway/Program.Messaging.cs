using ConduitLLM.Configuration.Messaging.Wolverine;
using ConduitLLM.Core.Data;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Messaging;
using ConduitLLM.Gateway.Consumers;
using ConduitLLM.Gateway.EventHandlers;
using ConduitLLM.Gateway.Extensions;
using ConduitLLM.Messaging.Wolverine;

public partial class Program
{
    public static void ConfigureMessagingServices(WebApplicationBuilder builder)
    {
        const string serviceName = "conduit-gateway";
        var postgresTransport = WolverineStartupExtensions.UsesPostgresTransport(builder.Configuration);
        builder.Services.AddScoped<IWebhookDeliveryStore, WebhookDeliveryStore>();
        builder.Services.AddScoped<IMediaTaskSubmission, MediaTaskSubmission>();
        builder.Services.AddScoped<IMediaTaskRecovery, MediaTaskRecovery>();

        var (_, connectionString) = new ConnectionStringManager().GetProviderAndConnectionString("CoreAPI");
        builder.Host.AddConduitWolverine(builder.Configuration, connectionString, serviceName, opts =>
        {
            opts.ConfigureConduitWebHost(typeof(Program).Assembly, postgresTransport);
            opts.AddGatewayCacheInvalidationSubscriptions();
            opts.AddMediaGenerationSubscriptions();
            opts.AddEventSubscription<SpendUpdateRequested, SpendUpdateProcessor>();
            opts.AddEventSubscription<WebhookDeliveryRequested, WebhookDeliveryConsumer>();
            opts.AddEventSubscription<ConduitLLM.Configuration.Events.BatchSpendFlushRequestedEvent, BatchSpendFlushRequestedHandler>();

            if (postgresTransport)
            {
                // Capacity deferrals are ordinary durable scheduled messages. Keep
                // the scan cadence close to their 250ms default instead of adding
                // seconds of scheduler delay to otherwise healthy callback bursts.
                opts.Durability.ScheduledJobPollingTime = TimeSpan.FromMilliseconds(250);
                opts.ListenAsConduitGateway();
            }
        });

#if !CONDUIT_WOLVERINE_CODEGEN
        builder.Host.DeferWolverineStartupUntilSchemaReady(builder.Configuration, serviceName);
#endif

        // Gateway liveness heartbeat (#1067): every instance publishes a GatewayHeartbeat via
        // IEventBus so the Admin health dashboard reports the Gateway's real status from
        // staleness (keeps Admin↔Gateway event-only — no synchronous HTTP probe). Registered
        // with a plain AddHostedService — NOT leader-elected — because a per-instance liveness
        // signal must be emitted by every instance.
        builder.Services.AddHostedService<ConduitLLM.Gateway.Services.GatewayHeartbeatPublisher>();
    }
}
