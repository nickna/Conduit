using ConduitLLM.Admin.EventHandlers;
using ConduitLLM.Configuration.Messaging.Wolverine;
using ConduitLLM.Core.Data;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Messaging;
using ConduitLLM.Messaging.Wolverine;

namespace ConduitLLM.Admin;

public partial class Program
{
    private static void ConfigureMessagingServices(WebApplicationBuilder builder, ILogger startupLogger)
    {
        const string serviceName = "conduit-admin";
        var postgresTransport = WolverineStartupExtensions.UsesPostgresTransport(builder.Configuration);
        builder.Services.AddScoped<IWebhookRecovery, WebhookDeliveryStore>();
        builder.Services.AddOptions<ConduitLLM.Core.Configuration.WebhookDeliveryOptions>()
            .Bind(builder.Configuration.GetSection(ConduitLLM.Core.Configuration.WebhookDeliveryOptions.SectionName))
            .Validate(o => o.IsValid(), "Invalid webhook delivery options.").ValidateOnStart();
        builder.Services.AddSingleton<ConduitLLM.Core.Services.WebhookDeliveryPolicy>();

        var (_, connectionString) = new ConnectionStringManager()
            .GetProviderAndConnectionString("AdminAPI", msg => startupLogger.LogInformation("{Message}", msg));
        if (postgresTransport)
        {
            builder.Services.AddScoped<IModelCostChangeOutbox, ModelCatalogOutbox>();
            builder.Services.AddScoped<IModelCatalogOutbox, ModelCatalogOutbox>();
            builder.Services.AddSingleton(sp => new WebhookErrorStore(
                sp.GetRequiredService<Wolverine.Runtime.IWolverineRuntime>(), connectionString,
                builder.Configuration["Webhooks:GatewayDurabilitySchema"] ?? "wolverine_conduit_gateway"));
        }

        builder.Host.AddConduitWolverine(builder.Configuration, connectionString, serviceName, opts =>
        {
            opts.ConfigureConduitWebHost(typeof(Program).Assembly, postgresTransport);
            opts.AddEventSubscription<GatewayHeartbeat, GatewayHeartbeatHandler>();
            if (postgresTransport)
                opts.ListenAsConduitAdmin();
        });

#if !CONDUIT_WOLVERINE_CODEGEN
        builder.Host.DeferWolverineStartupUntilSchemaReady(builder.Configuration, serviceName);
#endif

        startupLogger.LogInformation(
            postgresTransport
                ? "Event bus configured with the Wolverine backend (PostgreSQL transport, durable persistence, " +
                  "shared event->queue topology). Admin publishes route to the Gateway's tuned queues"
                : "Event bus configured with the Wolverine backend (in-memory transport, local queues only - dev/CI mode)");
    }
}
