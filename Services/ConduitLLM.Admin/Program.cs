using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.DTOs;
using ConduitLLM.Admin.Extensions;
using ConduitLLM.Admin.Middleware;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Configuration.Extensions;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Security.Extensions;
using ConduitLLM.Security.Middleware;

#if CONDUIT_WOLVERINE_CODEGEN
using JasperFx;
#endif
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using ConduitLLM.OpenApi;

using Scalar.AspNetCore;

namespace ConduitLLM.Admin;

/// <summary>
/// Entry point for the Admin API application
/// </summary>
public partial class Program
{
    /// <summary>
    /// Application entry point that configures and starts the web application
    /// </summary>
    /// <param name="args">Command line arguments</param>
    /// <returns>Process exit code</returns>
    public static async Task<int> Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        ConfigureBasicSettings(builder);

        // Create a startup logger for structured logging during service registration
        using var startupLoggerFactory = LoggerFactory.Create(b => b.AddConsole());
        var startupLogger = startupLoggerFactory.CreateLogger("ConduitLLM.Admin.Startup");

        ConfigureHttpServices(builder);

        // The build-time exporter needs endpoint metadata, not infrastructure. Avoid Postgres,
        // Redis, messaging, migrations, and hosted services on this codegen-only path.
        if (Environment.GetEnvironmentVariable("CONDUIT_OPENAPI_GENERATION") == "true")
        {
            builder.Services.AddScoped<ConduitLLM.Configuration.Interfaces.IModelAuthorRepository,
                ConduitLLM.Configuration.Repositories.ModelAuthorRepository>();
            builder.Services.AddScoped<ConduitLLM.Core.Interfaces.IWebhookRecovery,
                ConduitLLM.Messaging.Wolverine.WebhookDeliveryStore>();
            builder.Services.AddAuthorization(options =>
                options.AddPolicy("MasterKeyPolicy", policy => policy.RequireAssertion(_ => true)));
            var openApiApp = builder.Build();
            openApiApp.MapModelAuthorEndpoints();
            openApiApp.MapModelSeriesEndpoints();
            openApiApp.MapNotificationsEndpoints();
            openApiApp.MapAdminTasksEndpoints();
            openApiApp.MapAdminAuthEndpoints();
            openApiApp.MapSystemInfoEndpoints();
            openApiApp.MapAdminMetricsEndpoints();
            openApiApp.MapConfigurationEndpoints();
            openApiApp.MapBundledModelCatalogEndpoints();
            openApiApp.MapFunctionExecutionsEndpoints();
            openApiApp.MapFunctionCostsEndpoints();
            openApiApp.MapFunctionCredentialsEndpoints();
            openApiApp.MapBatchSpendingEndpoints();
            openApiApp.MapPromptCachingEndpoints();
            openApiApp.MapProviderSyncEndpoints();
            openApiApp.MapGlobalSettingsEndpoints();
            openApiApp.MapMediaEndpoints();
            openApiApp.MapWebhookRecoveryEndpoints();
            ProviderCredentialsEndpoints.MapProviderCredentialsEndpoints(openApiApp);
            ModelEndpoints.MapModelEndpoints(openApiApp);
            VirtualKeyGroupsEndpoints.MapVirtualKeyGroupsEndpoints(openApiApp);
            VirtualKeysEndpoints.MapVirtualKeysEndpoints(openApiApp);
            IpFilterEndpoints.MapIpFilterEndpoints(openApiApp);
            openApiApp.MapHealthMonitoringEndpoints();
            AnalyticsEndpoints.MapAnalyticsEndpoints(openApiApp);
            FunctionConfigurationsEndpoints.MapFunctionConfigurationsEndpoints(openApiApp);
            ProviderErrorsEndpoints.MapProviderErrorsEndpoints(openApiApp);
            MediaRetentionEndpoints.MapMediaRetentionEndpoints(openApiApp);
            ProviderToolsEndpoints.MapProviderToolsEndpoints(openApiApp);
            PricingEndpoints.MapPricingEndpoints(openApiApp);
            ModelProviderMappingEndpoints.MapModelProviderMappingEndpoints(openApiApp);
            ModelCostsEndpoints.MapModelCostsEndpoints(openApiApp);
            openApiApp.MapAdminBatchEndpoints();

            var outputPath = Environment.GetEnvironmentVariable("CONDUIT_OPENAPI_OUTPUT");
            if (!string.IsNullOrWhiteSpace(outputPath))
            {
                openApiApp.Urls.Add("http://127.0.0.1:0");
                await openApiApp.StartAsync();
                try
                {
                    await using var output = File.Create(outputPath);
                    var provider = openApiApp.Services.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1");
                    var document = await provider.GetOpenApiDocumentAsync(default);
                    await document.SerializeAsPublishedJsonAsync(output);
                }
                finally
                {
                    await openApiApp.StopAsync();
                }
                return 0;
            }

            await openApiApp.RunAsync();
            return 0;
        }

        ConfigureRuntimeServices(builder, startupLogger);

        var app = builder.Build();

        // Log deprecation warnings and validate Redis URL
        using (var scope = app.Services.CreateScope())
        {
            var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
            ConduitLLM.Configuration.Extensions.DeprecationWarnings.LogEnvironmentVariableDeprecations(logger);

            // Validate Redis URL if provided
            var envRedisUrl = Environment.GetEnvironmentVariable("REDIS_URL");
            if (!string.IsNullOrEmpty(envRedisUrl))
            {
                ConduitLLM.Configuration.Services.RedisUrlValidator.ValidateAndLog(envRedisUrl, logger, "Admin Service");
            }
        }

        // Normal startup never mutates the database. MigrationWaitService gates
        // readiness until the explicit "migrate" release step has completed.
        // Resolve the real client IP via trusted proxies. Must run before any IP-reading middleware:
        // HTTPS redirection honors X-Forwarded-Proto, and the /metrics gate reads the client IP.
        // No-op unless CONDUIT_TRUSTED_PROXY_ENABLED=true.
        app.UseTrustedProxyForwardedHeaders();

        // Configure the HTTP request pipeline
        if (app.Environment.IsDevelopment())
        {
            app.MapPublishedOpenApi("/openapi/v1.json");
            app.MapScalarApiReference();
            app.Logger.LogInformation("Scalar UI available at /scalar/v1");
        }

        // Only use HTTPS redirection if explicitly enabled
        var enableHttpsRedirection = Environment.GetEnvironmentVariable("CONDUIT_ENABLE_HTTPS_REDIRECTION") != "false";
        if (enableHttpsRedirection)
        {
            app.UseHttpsRedirection();
        }

        // Add health endpoint authorization (early in pipeline, before authentication)
        app.UseHealthEndpointAuthorization();

        // Add middleware for authentication and request tracking
        app.UseAdminMiddleware();

        app.UseAuthentication();
        // Run before authorization so private-network scrapes are not captured by the
        // authenticated JSON API route at /metrics/.
        app.UseConduitPrometheusMetricsEndpoint();
        app.UseAuthorization();
        ConfigureRuntimeProfileBoundary(app);


        MapRuntimeEndpoints(app);

        // app.Urls throws when no server is present (e.g. under build-time OpenAPI
        // document generation, which builds the host without Kestrel) — read the
        // address feature null-safely instead.
        var serverAddresses = ((Microsoft.AspNetCore.Builder.IApplicationBuilder)app).ServerFeatures
            .Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()?.Addresses;
        app.Logger.LogInformation(
            "Admin API started — Environment: {Environment}, URLs: {Urls}",
            app.Environment.EnvironmentName,
            string.Join(", ", serverAddresses ?? Array.Empty<string>()));

#if CONDUIT_WOLVERINE_CODEGEN
        // Generation-only command path, enabled by scripts/generate-wolverine-code.ps1.
        return await app.RunJasperFxCommands(args);
#else
        await app.RunAsync();
        return 0;
#endif
    }

    /// <summary>Installs the native boundary after authentication and authorization.</summary>
    internal static void ConfigureRuntimeProfileBoundary(WebApplication app)
    {
#if CONDUIT_NATIVE_AOT
        app.UseMiddleware<NativeAdminRuntimeProfileMiddleware>(
            NativeAdminRuntimeProfileMiddleware.ReadWebhookRecoveryEnabled(app.Configuration));
#endif
    }

    /// <summary>Maps the unchanged runtime endpoint graph for the host and inventory tests.</summary>
    internal static void MapRuntimeEndpoints(WebApplication app)
    {
        // ModelAuthor is served by Minimal API endpoints.
        app.MapModelAuthorEndpoints();
        app.MapModelSeriesEndpoints();
        app.MapNotificationsEndpoints();
        app.MapAdminTasksEndpoints();
        app.MapWebhookRecoveryEndpoints();
        app.MapAdminAuthEndpoints();
        app.MapSystemInfoEndpoints();
        app.MapAdminMetricsEndpoints();
        app.MapConfigurationEndpoints();
        app.MapBundledModelCatalogEndpoints();
        app.MapFunctionExecutionsEndpoints();
        app.MapFunctionCostsEndpoints();
        app.MapFunctionCredentialsEndpoints();
        app.MapBatchSpendingEndpoints();
        app.MapPromptCachingEndpoints();
        app.MapProviderSyncEndpoints();
        app.MapGlobalSettingsEndpoints();
        app.MapMediaEndpoints();
        ProviderCredentialsEndpoints.MapProviderCredentialsEndpoints(app);
        ModelEndpoints.MapModelEndpoints(app);
        VirtualKeyGroupsEndpoints.MapVirtualKeyGroupsEndpoints(app);
        VirtualKeysEndpoints.MapVirtualKeysEndpoints(app);
        IpFilterEndpoints.MapIpFilterEndpoints(app);
        app.MapHealthMonitoringEndpoints();
        AnalyticsEndpoints.MapAnalyticsEndpoints(app);
        FunctionConfigurationsEndpoints.MapFunctionConfigurationsEndpoints(app);
        ProviderErrorsEndpoints.MapProviderErrorsEndpoints(app);
        MediaRetentionEndpoints.MapMediaRetentionEndpoints(app);
        ProviderToolsEndpoints.MapProviderToolsEndpoints(app);
#if !CONDUIT_NATIVE_AOT
        PricingEndpoints.MapPricingEndpoints(app);
#endif
        ModelProviderMappingEndpoints.MapModelProviderMappingEndpoints(app);
        ModelCostsEndpoints.MapModelCostsEndpoints(app);
        app.MapAdminBatchEndpoints();

        // Map monitoring endpoints (health, metrics, Prometheus)
        MapMonitoringEndpoints(app);
    }

}

// Make Program accessible for testing
public partial class Program { }
