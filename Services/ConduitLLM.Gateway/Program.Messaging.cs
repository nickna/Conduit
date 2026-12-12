using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Configuration.Messaging.Wolverine;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Serialization;
using ConduitLLM.Gateway.Consumers;
using ConduitLLM.Gateway.EventHandlers;
using ConduitLLM.Gateway.Extensions;

public partial class Program
{
    public static void ConfigureMessagingServices(WebApplicationBuilder builder)
    {
        // Wolverine on the PostgreSQL transport is the only messaging backend as of I3.1
        // (#932, epic #909); the previous backend was removed after the cutover (#930)
        // soaked. Resolve still runs so a stale rollback backend value fails the boot with a
        // clear pointer to Wolverine (see MessagingBackendResolver) instead of being silently
        // ignored.
        _ = MessagingBackendResolver.Resolve(builder.Configuration);
        ConfigureWolverineMessaging(builder);
    }

    /// <summary>
    /// Wolverine backend wiring (#925/#926): IEventBus adapter + one bridge handler per
    /// bridged event type, on the PostgreSQL transport with durable persistence. Events
    /// route through the shared queue topology (<c>ConduitMessagingTopology</c>): the four
    /// tuned queues carry the <c>ConduitEndpointPolicies</c> descriptors translated by
    /// <c>WolverineEndpointPolicy</c> (strict ordering for spend/image, concurrency cap +
    /// destination admission for webhooks, per-type retry rules), everything else rides
    /// <c>gateway-events</c>. Cross-service delivery (Admin→Gateway) flows over the same
    /// queues.
    /// </summary>
    private static void ConfigureWolverineMessaging(WebApplicationBuilder builder)
    {
        builder.Services.AddWolverineEventBus();
        builder.Services.AddScoped<ConduitLLM.Core.Interfaces.IWebhookDeliveryStore,
            ConduitLLM.Messaging.Wolverine.WebhookDeliveryStore>();
        builder.Services.AddScoped<ConduitLLM.Core.Interfaces.IMediaTaskTerminalWriter,
            ConduitLLM.Messaging.Wolverine.MediaTaskTerminalWriter>();
        builder.Services.AddScoped<ConduitLLM.Core.Interfaces.IMediaTaskReconciliationStore,
            ConduitLLM.Messaging.Wolverine.MediaTaskReconciliationStore>();
        builder.Services.AddScoped<ConduitLLM.Core.Interfaces.IMediaTaskSubmission,
            ConduitLLM.Messaging.Wolverine.MediaTaskSubmission>();
        builder.Services.AddScoped<ConduitLLM.Core.Interfaces.IMediaTaskRecovery,
            ConduitLLM.Messaging.Wolverine.MediaTaskRecovery>();

        var (_, connectionString) = new ConduitLLM.Core.Data.ConnectionStringManager()
            .GetProviderAndConnectionString("CoreAPI");

        var postgresTransport = !WolverineMessagingExtensions.UsesInMemoryTransport(builder.Configuration);

        builder.Host.AddConduitWolverine(builder.Configuration, connectionString, "conduit-gateway", opts =>
        {
            // AddConduitWolverine is declared in the shared configuration assembly, so
            // Wolverine's calling-assembly inference can otherwise point static loading at
            // ConduitLLM.Configuration. The committed adapters are compiled into this host.
            opts.ApplicationAssembly = typeof(Program).Assembly;

            opts.UseSystemTextJsonForSerialization(CoreMessagingJsonContext.Configure);

            opts.AddGatewayCacheInvalidationSubscriptions();
            opts.AddSharedCacheInvalidationSubscriptions();
            opts.AddMediaGenerationSubscriptions();
            opts.AddEventSubscription<SpendUpdateRequested, SpendUpdateProcessor>();
            opts.AddEventSubscription<WebhookDeliveryRequested, WebhookDeliveryConsumer>();
            opts.AddEventSubscription<ConduitLLM.Configuration.Events.BatchSpendFlushRequestedEvent, BatchSpendFlushRequestedHandler>();

            // Event→queue topology (#926): publish routing identical on all hosts;
            // the Gateway listens on the four tuned queues + gateway-events. Postgres
            // queues only exist on the Postgresql transport — in-memory mode (dev/CI,
            // #928) routes everything to local queues instead.
            if (postgresTransport)
            {
                // Capacity deferrals are ordinary durable scheduled messages. Keep
                // the scan cadence close to their 250ms default instead of adding
                // seconds of scheduler delay to otherwise healthy callback bursts.
                opts.Durability.ScheduledJobPollingTime = TimeSpan.FromMilliseconds(250);
                ConduitLLM.Core.Messaging.ConduitMessagingTopology.ApplyConduitPublishRouting(opts);
                ConduitLLM.Core.Messaging.ConduitMessagingTopology.ListenAsConduitGateway(opts);
            }
        });

#if !CONDUIT_WOLVERINE_CODEGEN
        builder.Host.DeferWolverineStartupUntilSchemaReady(builder.Configuration, "conduit-gateway");
#endif

        // Gateway liveness heartbeat (#1067): every instance publishes a GatewayHeartbeat via
        // IEventBus so the Admin health dashboard reports the Gateway's real status from
        // staleness (keeps Admin↔Gateway event-only — no synchronous HTTP probe). Registered
        // with a plain AddHostedService — NOT leader-elected — because a per-instance liveness
        // signal must be emitted by every instance.
        builder.Services.AddHostedService<ConduitLLM.Gateway.Services.GatewayHeartbeatPublisher>();
    }
}
