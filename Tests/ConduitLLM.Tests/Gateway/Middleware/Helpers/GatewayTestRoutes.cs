using ConduitLLM.Gateway.Endpoints;
using ConduitLLM.Gateway.UsageTracking;
using Microsoft.AspNetCore.Builder;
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
    private static readonly Dictionary<(string Method, string Path), Endpoint> Routes = LoadRoutes();

    public static void SetRequest(HttpContext context, string path, string method = "POST")
    {
        context.Request.Path = path;
        context.Request.Method = method;
        context.SetEndpoint(Routes.GetValueOrDefault((method, path)));
    }

    private static Dictionary<(string Method, string Path), Endpoint> LoadRoutes()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(GatewayApiEndpoints).Assembly.GetName().Name,
            EnvironmentName = "Testing"
        });
        builder.Services.AddAuthorization();
        using var app = builder.Build();
        app.MapGatewayApiEndpoints();
        var routes = new Dictionary<(string Method, string Path), Endpoint>();
        foreach (var endpoint in ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints).OfType<RouteEndpoint>())
        {
            if (endpoint.RoutePattern.Parameters.Count != 0 ||
                endpoint.Metadata.GetMetadata<UsageTrackingMetadata>() is not { } metadata)
                continue;

            foreach (var method in endpoint.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods)
                routes.Add((method, endpoint.RoutePattern.RawText!),
                    new Endpoint(null, new EndpointMetadataCollection(metadata), endpoint.DisplayName));
        }
        return routes;
    }
}
