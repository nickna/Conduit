using ConduitLLM.Gateway.Endpoints;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Gateway.UsageTracking;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ConduitLLM.Tests;

/// <summary>
/// Supplies the actual Gateway route metadata to tests invoking middleware without a router.
/// Only literal templates can be selected here. Parameterized paths use the routing tests.
/// </summary>
internal static class GatewayTestRoutes
{
    private static readonly Lazy<Dictionary<(string Method, string Path), Endpoint>> Routes = new(LoadRoutes);

    // The billing suites link this file without the main suite's TestServer dependency.
    public static WebApplication CreateRouteInventory(Action<IWebHostBuilder>? configureHost = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(GatewayApiEndpoints).Assembly.GetName().Name,
            EnvironmentName = "Testing"
        });
        configureHost?.Invoke(builder.WebHost);
        builder.Services.ConfigureHttpJsonOptions(options => GatewayJsonOptions.Configure(options.SerializerOptions));
        var app = builder.Build();
        app.UseRouting();
        app.MapGatewayApiEndpoints();
        return app;
    }

    public static void SetRequest(HttpContext context, string path, string method = "POST")
    {
        context.Request.Path = path;
        context.Request.Method = method;
        context.SetEndpoint(Routes.Value.GetValueOrDefault((method, path)));
    }

    private static Dictionary<(string Method, string Path), Endpoint> LoadRoutes()
    {
        using var app = CreateRouteInventory();
        var routes = new Dictionary<(string Method, string Path), Endpoint>();
        var trackedRoutes = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.Parameters.Count == 0)
            .Select(endpoint => (Endpoint: endpoint, Metadata: endpoint.Metadata.GetMetadata<UsageTrackingMetadata>()))
            .Where(route => route.Metadata is not null);
        foreach (var (endpoint, metadata) in trackedRoutes)
        {
            foreach (var method in endpoint.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods)
                routes.Add((method, endpoint.RoutePattern.RawText!),
                    new Endpoint(null, new EndpointMetadataCollection(metadata!), endpoint.DisplayName));
        }
        return routes;
    }
}
