#if CONDUIT_WOLVERINE_CODEGEN
using JasperFx;
#endif
using ConduitLLM.Gateway.Endpoints;
using ConduitLLM.Gateway.Extensions;
using ConduitLLM.OpenApi;

// prometheus-net's Meter adapter owns the /metrics representation. Configure its
// streaming histogram buckets before any application metrics can be initialized.
ConduitLLM.Gateway.Metrics.PrometheusMeterAdapterConfiguration.Configure();

// DatabaseAwareLLMClientFactory now in Providers namespace
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args.FirstOrDefault() == "batch-accounting" ? [] : args,
    EnvironmentName = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production"
});

// Configure basic settings and environment
Program.ConfigureBasicSettings(builder);

// The build-time exporter creates a host to inspect endpoint metadata. Keep that host
// infrastructure-free: no database, Redis, messaging, migrations, or hosted services.
if (Environment.GetEnvironmentVariable("CONDUIT_OPENAPI_GENERATION") == "true")
{
    Program.ConfigureOpenApiServices(builder);
    builder.Services.AddAuthorization();
    await using var openApiApp = builder.Build();
    openApiApp.MapModelsEndpoints();
    openApiApp.MapGatewayApiEndpoints();

    await openApiApp.RunPublishedOpenApiAsync();
    return 0;
}

// Configure all service registrations
Program.ConfigureRuntimeServices(builder);

var app = builder.Build();

if (args.FirstOrDefault() == "batch-accounting")
{
    await using (app)
    {
        return await ConduitLLM.Gateway.Services.Batches.BatchAccountingCommand.RunAsync(
            args, app.Services, app.Lifetime.ApplicationStopping);
    }
}

// Configure middleware pipeline
await Program.ConfigureMiddleware(app);

// Configure endpoints
Program.ConfigureEndpoints(app);

#if CONDUIT_WOLVERINE_CODEGEN
// Generation-only command path, enabled by scripts/generate-wolverine-code.ps1.
return await app.RunJasperFxCommands(args);
#else
await app.RunAsync();
return 0;
#endif

// Make Program class accessible for testing
public partial class Program { }
