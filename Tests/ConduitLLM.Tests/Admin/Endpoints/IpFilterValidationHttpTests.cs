using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Configuration.DTOs.IpFilter;
using ConduitLLM.Configuration.Utilities;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Moq;

namespace ConduitLLM.Tests.Admin.Endpoints;

/// <summary>
/// Production-mode HTTP checks for unsupported IP filter types. The service returns a validation
/// result (not an exception), so the endpoint must answer with a 400 that names the accepted
/// values, and the submitted description must not reach the response or the logs.
/// </summary>
public sealed class IpFilterValidationHttpTests
{
    private const string UnsupportedMessage = "Filter type must be exactly 'whitelist' or 'blacklist'";
    private const string Marker = "SYNTH-DESCRIPTION-MARKER-7c1e";

    [Fact]
    public async Task Create_UnsupportedFilterType_Returns400NamingAcceptedValues_AndKeepsDescriptionOutOfLogs()
    {
        var service = new Mock<IAdminIpFilterService>(MockBehavior.Strict);
        service.Setup(x => x.CreateFilterAsync(It.IsAny<CreateIpFilterDto>()))
            .ReturnsAsync((false, UnsupportedMessage, (IpFilterDto?)null));
        var logs = new ConcurrentQueue<string>();

        using var host = CreateHost(service.Object, logs);
        var response = await host.Client.PostAsync("/v1/admin/ip-filters", Json(
            """{"filterType":"Blacklist","ipAddressOrCidr":"10.0.0.1","name":"test","description":"__MARKER__"}"""));

        await AssertValidationProblemAsync(response, logs);
        service.Verify(x => x.CreateFilterAsync(It.Is<CreateIpFilterDto>(d => d.FilterType == "Blacklist")), Times.Once);
    }

    [Fact]
    public async Task ConditionalPatch_UnsupportedFilterType_Returns400NamingAcceptedValues_AndKeepsDescriptionOutOfLogs()
    {
        var service = new Mock<IAdminIpFilterService>(MockBehavior.Strict);
        service.Setup(x => x.PatchFilterConditionalAsync(
                7, It.IsAny<MergePatch<UpdateIpFilterDto>>(), It.IsAny<ResourcePrecondition>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((false, UnsupportedMessage, (IpFilterDto?)null));
        var logs = new ConcurrentQueue<string>();

        using var host = CreateHost(service.Object, logs, mapConditionalPatch: true);
        using var request = new HttpRequestMessage(HttpMethod.Patch, "/v1/admin/ip-filters/7")
        {
            Content = Json("""{"filterType":"allow","description":"__MARKER__"}""", "application/merge-patch+json")
        };
        request.Headers.TryAddWithoutValidation("If-Match", "*");
        var response = await host.Client.SendAsync(request);

        await AssertValidationProblemAsync(response, logs);
        service.Verify(x => x.PatchFilterConditionalAsync(
            7, It.IsAny<MergePatch<UpdateIpFilterDto>>(), It.IsAny<ResourcePrecondition>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    private static async Task AssertValidationProblemAsync(HttpResponseMessage response, ConcurrentQueue<string> logs)
    {
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(body);
        var detail = json.RootElement.GetProperty("detail").GetString();
        Assert.Equal(UnsupportedMessage, detail);
        Assert.Contains("'whitelist'", detail);
        Assert.Contains("'blacklist'", detail);
        Assert.Equal("validation_error", json.RootElement.GetProperty("code").GetString());
        Assert.DoesNotContain(Marker, body);

        var captured = string.Join("\n", logs);
        Assert.DoesNotContain(Marker, captured);
        Assert.DoesNotContain("RequestBody", captured);
    }

    private static StringContent Json(string body, string mediaType = "application/json") =>
        new(body.Replace("__MARKER__", Marker), Encoding.UTF8, mediaType);

    private static AdminEndpointTestHost CreateHost(
        IAdminIpFilterService service, ConcurrentQueue<string> logs, bool mapConditionalPatch = false)
    {
        return AdminEndpointTestHost.Create(services =>
        {
            services.AddHttpContextAccessor();
            services.AddSingleton(service);
            services.AddScoped<IpFilterEndpoints>();
            services.AddSingleton<ILoggerProvider>(new CapturingLoggerProvider(logs));
        }, endpoints =>
        {
            if (mapConditionalPatch)
            {
                // Mirrors the production PATCH route: the handler receives the If-Match precondition explicitly.
                endpoints.MapPatch("/v1/admin/ip-filters/{id:int}", (
                    [FromServices] IpFilterEndpoints handler, int id, JsonMergePatch<UpdateIpFilterDto> patch, HttpContext context) =>
                    handler.UpdateFilter(id, patch.Changes,
                        new ResourcePrecondition(context.Request.Headers.IfMatch), context.RequestAborted));
                return;
            }

            IpFilterEndpoints.MapIpFilterEndpoints(endpoints);
        }, useExceptionHandling: true);
    }

    private sealed class CapturingLoggerProvider(ConcurrentQueue<string> sink) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new CapturingLogger(sink);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(ConcurrentQueue<string> sink) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                sink.Enqueue(formatter(state, exception));
                if (exception is not null) sink.Enqueue(exception.ToString());
            }
        }
    }
}
