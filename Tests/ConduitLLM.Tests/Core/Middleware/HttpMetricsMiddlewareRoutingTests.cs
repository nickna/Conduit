using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Middleware;
using ConduitLLM.Gateway.Endpoints;
using ConduitLLM.Gateway.Middleware;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging.Abstractions;

namespace ConduitLLM.Tests.Core.Middleware;

public sealed class HttpMetricsMiddlewareRoutingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImplicitRoutingSuppliesTheMatchedTemplateBeforeMetricsRun(bool gateway)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = (gateway ? typeof(GatewayApiEndpoints) : typeof(IpFilterEndpoints)).Assembly.GetName().Name,
            EnvironmentName = "Testing"
        });
        builder.WebHost.UseTestServer();
        await using var app = builder.Build();
        // Both hosts use WebApplication's implicit routing. Stop after metrics so the
        // real route tables can be exercised without starting databases or providers.
        if (gateway)
            app.Use(next => new GatewayProbe(next).InvokeAsync);
        else
            app.Use(next => new AdminProbe(next).InvokeAsync);
        app.Run(_ => Task.CompletedTask);
        if (gateway)
        {
            app.MapModelsEndpoints();
            app.MapGatewayApiEndpoints();
        }
        else
        {
            IpFilterEndpoints.MapIpFilterEndpoints(app);
        }
        await app.StartAsync();
        using var client = app.GetTestClient();

        async Task CheckAsync(HttpMethod method, string path, string label)
        {
            using var request = new HttpRequestMessage(method, path);
            using var response = await client.SendAsync(request);
            Assert.Equal(label, Assert.Single(response.Headers.GetValues("X-Test-Metric-Label")));
        }

        if (!gateway)
        {
            await CheckAsync(HttpMethod.Get, "/v1/admin/ip-filters/123", "/v1/admin/ip-filters/{id}");
            await CheckAsync(HttpMethod.Get, "/v1/admin/unmapped/anything", "__unmatched__");
            return;
        }

        for (var id = 0; id < 100; id++)
        {
            await CheckAsync(HttpMethod.Get, $"/v1/conduit/tasks/task-{id}", "/v1/conduit/tasks/{taskid}");
            await CheckAsync(HttpMethod.Get, $"/not-a-route/value-{id}", "__unmatched__");
        }
        await CheckAsync(HttpMethod.Get, "/V1/Conduit/Tasks/abc/poll", "/v1/conduit/tasks/{taskid}/poll");
        await CheckAsync(HttpMethod.Get, "/v1/conduit/media/a/b/file.png", "/v1/conduit/media/{**storagekey}");
        await CheckAsync(HttpMethod.Get, "/v1/files/file-a/content", "/v1/files/{file_id}/content");
        await CheckAsync(HttpMethod.Get, "/v1/models/alias", "/v1/models");
        await CheckAsync(HttpMethod.Get, "/v1/conduit/videos/generations/tasks/job", "/v1/conduit/videos/generations");
        await CheckAsync(HttpMethod.Post, "/v1/audio/speech", "/v1/audio/{operation}");
        await CheckAsync(HttpMethod.Post, "/v1/audio/transcriptions", "/v1/audio/{operation}");
        await CheckAsync(HttpMethod.Post, "/v1/chat/completions", "/v1/chat/completions");
        await CheckAsync(HttpMethod.Post, "/v1/conduit/chat/completions", "/v1/conduit/chat/completions");
        await CheckAsync(HttpMethod.Post, "/v1/images/generations", "/v1/images/generations");
        await CheckAsync(HttpMethod.Post, "/v1/embeddings", "/v1/embeddings");
        await CheckAsync(HttpMethod.Get, "/v1/chat/completions", "__unmatched__");
        await CheckAsync(HttpMethod.Get, "/v1/models/unknown/path", "__unmatched__");
    }

    private sealed class GatewayProbe(RequestDelegate next)
        : HttpMetricsMiddleware(next, NullLogger<HttpMetricsMiddleware>.Instance)
    {
        protected override string GetNormalizedPath(HttpContext context)
        {
            var label = base.GetNormalizedPath(context);
            context.Response.Headers["X-Test-Metric-Label"] = label;
            return label;
        }
    }

    private sealed class AdminProbe(RequestDelegate next)
        : AdminHttpMetricsMiddleware(next, NullLogger<AdminHttpMetricsMiddleware>.Instance)
    {
        protected override string GetNormalizedPath(HttpContext context)
        {
            var label = base.GetNormalizedPath(context);
            context.Response.Headers["X-Test-Metric-Label"] = label;
            return label;
        }
    }
}
