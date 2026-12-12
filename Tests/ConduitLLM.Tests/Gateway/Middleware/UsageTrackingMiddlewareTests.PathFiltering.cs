using ConduitLLM.Configuration.Entities;
using ConduitLLM.Gateway.Endpoints;
using ConduitLLM.Gateway.Middleware;
using ConduitLLM.Gateway.UsageTracking;
using ConduitLLM.Tests.Http.Middleware.Builders;
using ConduitLLM.Tests.Http.Middleware.Assertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Xunit;

namespace ConduitLLM.Tests.Http.Middleware
{
    public partial class UsageTrackingMiddlewareTests
    {
        [Fact]
        public async Task GatewayUsageTrackingInventory_PreservesMethodsOperationsAndLabels()
        {
            await using var app = CreateRouteInventory();
            var expected = new Dictionary<string, UsageTrackingMetadata>
            {
                ["/v1/chat/completions"] = new(RequestOperation.ChatCompletion, "chat"),
                ["/v1/conduit/chat/completions"] = new(RequestOperation.ChatCompletion, "chat"),
                ["/v1/completions"] = new(RequestOperation.LegacyCompletion, "completion"),
                ["/v1/responses"] = new(RequestOperation.Responses, "responses"),
                ["/v1/embeddings"] = new(RequestOperation.Embedding, "embedding"),
                ["/v1/conduit/rerank"] = new(RequestOperation.Rerank, "rerank"),
                ["/v1/conduit/functions/execute"] = new(RequestOperation.Function, "function"),
                ["/v1/audio/transcriptions"] = new(RequestOperation.Audio, "transcription"),
                ["/v1/audio/speech"] = new(RequestOperation.Audio, "tts"),
                ["/v1/images/generations"] = new(RequestOperation.Image, "image"),
                ["/v1/conduit/images/generations/async"] = new(RequestOperation.Image, "image"),
                ["/v1/conduit/videos/generations/async"] = new(RequestOperation.Video, "video")
            };

            var endpoints = ((IEndpointRouteBuilder)app).DataSources
                .SelectMany(source => source.Endpoints).OfType<RouteEndpoint>();
            foreach (var endpoint in endpoints)
            {
                var metadata = endpoint.Metadata.GetOrderedMetadata<UsageTrackingMetadata>();
                if (metadata.Count == 0) continue;
                var method = Assert.Single(endpoint.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods);
                Assert.Equal(HttpMethods.Post, method);
                Assert.True(expected.Remove(endpoint.RoutePattern.RawText!, out var operation), endpoint.DisplayName);
                Assert.Equal(operation, Assert.Single(metadata));
            }
            Assert.Empty(expected);
        }

        [Fact]
        public async Task RoutedControlsAndUnmatchedMethods_NeverEnterRequestAccounting()
        {
            await using var app = CreateRouteInventory();
            // Exercise the real router and middleware, stopping before controller execution.
            app.Run(async context =>
            {
                context.Items["VirtualKeyId"] = 1;
                await Invoker.WithNextDelegate(http =>
                {
                    http.Response.StatusCode = http.GetEndpoint() is RouteEndpoint ? 204 : 404;
                    return Task.CompletedTask;
                }).InvokeAsync(context);
            });
            await app.StartAsync();
            using var client = app.GetTestClient();
            foreach (var (method, path) in new[]
            {
                (HttpMethod.Delete, "/v1/conduit/images/generations/async"),
                (HttpMethod.Delete, "/v1/conduit/videos/generations/async"),
                (HttpMethod.Get, "/v1/conduit/images/generations/task-1/status"),
                (HttpMethod.Get, "/v1/conduit/videos/generations/tasks/task-1"),
                (HttpMethod.Post, "/v1/conduit/videos/generations/tasks/task-1/retry"),
                (HttpMethod.Get, "/v1/conduit/tasks/completions/poll"),
                (HttpMethod.Post, "/v1/batches/completions/cancel"),
                (HttpMethod.Get, "/v1/files/responses/content"),
                (HttpMethod.Get, "/v1/models/embeddings"),
                (HttpMethod.Get, "/v1/conduit/media/chat/completions")
            })
            {
                using var request = new HttpRequestMessage(method, path);
                using var response = await client.SendAsync(request);
                Assert.Equal(204, (int)response.StatusCode);
            }

            using var wrongMethod = await client.GetAsync("/v1/chat/completions");
            Assert.Equal(404, (int)wrongMethod.StatusCode);
            Assert.Empty(Fixture.CapturedBillingEvents);
            UsageTrackingAssertions.VerifyNoCostCalculation(Fixture.CostService);
            UsageTrackingAssertions.VerifyNoSpendUpdate(Fixture.BatchSpendService, Fixture.VirtualKeyService);
            UsageTrackingAssertions.VerifyNoRequestLogged(Fixture.RequestLogService);
        }

        private static WebApplication CreateRouteInventory()
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ApplicationName = typeof(GatewayApiEndpoints).Assembly.GetName().Name,
                EnvironmentName = "Testing"
            });
            builder.WebHost.UseTestServer();
            var app = builder.Build();
            app.UseRouting();
            app.MapModelsEndpoints();
            app.MapGatewayApiEndpoints();
            return app;
        }

        [Theory]
        [InlineData("/v1/conduit/rerank", 400)]
        [InlineData("/v1/conduit/functions/execute", 409)]
        [InlineData("/v1/completions", 501)]
        public async Task TrackedErrorWithoutUsage_EmitsSkippedBillingAudit(string path, int statusCode)
        {
            var context = new HttpContextBuilder().WithPath(path).WithVirtualKey(1).Build();
            await Invoker.WithNextDelegate(http =>
            {
                http.Response.StatusCode = statusCode;
                return Task.CompletedTask;
            }).InvokeAsync(context);

            var audit = Assert.Single(Fixture.CapturedBillingEvents);
            Assert.Equal(BillingAuditEventType.ErrorResponseSkipped, audit.EventType);
            Assert.Equal(path, audit.RequestPath);
            Assert.Equal(statusCode, audit.HttpStatusCode);
            UsageTrackingAssertions.VerifyNoSpendUpdate(Fixture.BatchSpendService, Fixture.VirtualKeyService);
        }

        [Theory]
        [InlineData("/v1/conduit/videos/generations/async")]
        [InlineData("/v1/conduit/images/generations/async")]
        [InlineData("/v1/images/generations")]
        [InlineData("/v1/chat/completions")]
        [InlineData("/v1/conduit/chat/completions")]
        [InlineData("/v1/responses")]
        [InlineData("/v1/conduit/rerank")]
        [InlineData("/v1/embeddings")]
        [InlineData("/v1/audio/transcriptions")]
        [InlineData("/v1/audio/speech")]
        public async Task ShouldTrackUsage_ForGenerationEndpoints_ReturnsTrue(string path)
        {
            // Arrange
            var context = new HttpContextBuilder()
                .WithPath(path)
                .WithVirtualKey(1)
                .WithStatusCode(200)
                .Build();

            Fixture.SetupDefaultCost(0.001m);

            // Act
            await Invoker
                .WithResponse(ResponseBuilders.OpenAI()
                    .WithModel("test-model")
                    .WithUsage(10, 20)
                    .Build())
                .InvokeAsync(context);

            UsageTrackingAssertions.VerifyCostCalculatedOnce(Fixture.CostService);
        }

        [Theory]
        [InlineData("/v1/conduit/videos/generations/tasks/task_abc123")]
        [InlineData("/v1/conduit/videos/generations/tasks/task_xyz789")]
        [InlineData("/v1/images/generations/tasks/task_def456")]
        [InlineData("/v1/images/status/task_ghi789")]
        [InlineData("/v1/batches")]
        [InlineData("/v1/batches/completions/cancel")]
        [InlineData("/v1/files/responses/content")]
        [InlineData("/v1/conduit/tasks/some-task-id")]
        [InlineData("/v1/conduit/videos/status")]
        public async Task ShouldTrackUsage_ForPollingEndpoints_ReturnsFalse(string path)
        {
            // Arrange
            var context = new HttpContextBuilder()
                .WithPath(path)
                .WithVirtualKey(1)
                .WithStatusCode(200)
                .Build();

            Fixture.SetupDefaultCost(0.001m);

            var response = new
            {
                taskId = "task_abc123",
                status = "completed",
                videoUrl = "https://example.com/video.mp4"
            };

            // Act
            await Invoker
                .WithResponse(response)
                .InvokeAsync(context);

            // Assert - Should NOT track usage for polling endpoints
            UsageTrackingAssertions.VerifyNoCostCalculation(Fixture.CostService);
            UsageTrackingAssertions.VerifyNoRequestLogged(Fixture.RequestLogService);
        }

        [Fact]
        public async Task ShouldTrackUsage_WithoutVirtualKeyId_ReturnsFalse()
        {
            // Arrange - No virtual key set
            var context = new HttpContextBuilder()
                .ForChatCompletions()
                .WithStatusCode(200)
                // Note: NOT setting WithVirtualKey()
                .Build();

            // Act
            await Invoker
                .WithResponse(ResponseBuilders.OpenAI()
                    .WithModel("gpt-4")
                    .WithUsage(10, 20)
                    .Build())
                .InvokeAsync(context);

            // Assert - Should NOT track usage without VirtualKeyId
            UsageTrackingAssertions.VerifyNoCostCalculation(Fixture.CostService);
        }

        [Theory]
        [InlineData(400)]
        [InlineData(401)]
        [InlineData(403)]
        [InlineData(404)]
        [InlineData(429)]
        [InlineData(500)]
        [InlineData(503)]
        public async Task ShouldTrackUsage_WithErrorStatusCode_ReturnsFalse(int statusCode)
        {
            // Arrange - the status is set downstream, as it is in the production pipeline.
            var context = new HttpContextBuilder()
                .ForChatCompletions()
                .WithVirtualKey(1)
                .Build();

            var response = new
            {
                error = new { message = "An error occurred", type = "invalid_request_error" }
            };

            // Act
            await Invoker
                .WithNextDelegate(async responseContext =>
                {
                    responseContext.Response.StatusCode = statusCode;
                    await responseContext.Response.WriteAsJsonAsync(response);
                })
                .InvokeAsync(context);

            // Assert - Should NOT track usage for error responses
            UsageTrackingAssertions.VerifyNoCostCalculation(Fixture.CostService);
            Assert.Contains(Fixture.CapturedBillingEvents, billingEvent =>
                billingEvent.EventType == ConduitLLM.Configuration.Entities.BillingAuditEventType.ErrorResponseSkipped &&
                billingEvent.HttpStatusCode == statusCode);
        }

        [Theory]
        [InlineData("/v1/images/generations")]
        [InlineData("/v1/conduit/videos/generations/async")]
        public async Task ShouldTrackUsage_WithDownstreamMediaError_DoesNotSynthesizeUsage(string path)
        {
            var context = new HttpContextBuilder()
                .WithPath(path)
                .WithVirtualKey(1)
                .WithImageRequest("test-model", "standard", "1024x1024", 2)
                .WithVideoRequest("test-model", duration: 10, size: "1280x720")
                .Build();

            await Invoker
                .WithNextDelegate(async responseContext =>
                {
                    responseContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
                    await responseContext.Response.WriteAsJsonAsync(new { error = "provider failure" });
                })
                .InvokeAsync(context);

            UsageTrackingAssertions.VerifyNoCostCalculation(Fixture.CostService);
            UsageTrackingAssertions.VerifyNoSpendUpdate(Fixture.BatchSpendService, Fixture.VirtualKeyService);
            UsageTrackingAssertions.VerifyNoRequestLogged(Fixture.RequestLogService);
            Assert.Contains(Fixture.CapturedBillingEvents, billingEvent =>
                billingEvent.EventType == ConduitLLM.Configuration.Entities.BillingAuditEventType.ErrorResponseSkipped &&
                billingEvent.HttpStatusCode == StatusCodes.Status500InternalServerError);
        }

        [Fact]
        public async Task ShouldTrackUsage_ForNonApiPath_ReturnsFalse()
        {
            // Arrange - Path doesn't start with /v1
            var context = new HttpContextBuilder()
                .ForNonApiPath()
                .WithVirtualKey(1)
                .WithStatusCode(200)
                .Build();

            var response = new { status = "healthy" };

            // Act
            await Invoker
                .WithResponse(response)
                .InvokeAsync(context);

            // Assert - Should NOT track usage for non-API paths
            UsageTrackingAssertions.VerifyNoCostCalculation(Fixture.CostService);
        }
    }
}
