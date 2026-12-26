using System.Net;
using System.Net.Http.Json;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

using Moq;

namespace ConduitLLM.Tests.Gateway.Endpoints;

public sealed class MediaTaskStatusLinkTests
{
    private sealed class AdmittedPolicy(SubscriptionTierPolicy policy) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, invoke) =>
            {
                context.Features.Set(policy);
                return invoke(context);
            });
            next(app);
        };
    }

    [Theory]
    [InlineData("images", "", false)]
    [InlineData("images", "/proxy/gateway", true)]
    [InlineData("videos", "", false)]
    [InlineData("videos", "/proxy/gateway", true)]
    public async Task AcceptedTask_PinsOnlyAdmittedPolicyAndReturnsFollowableStatusLink(
        string media, string pathBase, bool subscribed)
    {
        const string origin = "https://gateway.example:5443";
        const string taskId = "task 42";
        var key = new VirtualKey { Id = 1, KeyHash = "test-hash" };
        var keys = new Mock<IVirtualKeyRuntimeService>();
        keys.Setup(service => service.ValidateVirtualKeyAsync("test-key", null))
            .ReturnsAsync(VirtualKeyValidationOutcome.Success(key));
        keys.Setup(service => service.GetVirtualKeyInfoForValidationAsync(key.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(key);

        var mappings = new Mock<IModelProviderMappingReader>();
        mappings.Setup(service => service.GetMappingByModelAliasAsync("test-model"))
            .ReturnsAsync(new ModelProviderMapping
            {
                ModelProviderTypeAssociation = new ModelProviderTypeAssociation
                {
                    Model = new Model { SupportsImageGeneration = true }
                }
            });
        var submission = new Mock<IMediaTaskSubmission>();
        submission.Setup(service => service.SubmitAsync(
                It.IsAny<ImageGenerationRequested>(), It.IsAny<TaskMetadata>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(taskId);
        submission.Setup(service => service.SubmitAsync(
                It.IsAny<VideoGenerationRequested>(), It.IsAny<TaskMetadata>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(taskId);
        var tasks = new Mock<IAsyncTaskService>();
        tasks.Setup(service => service.GetTaskStatusAsync(taskId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AsyncTaskStatus
            {
                TaskId = taskId, Metadata = new TaskMetadata(key.Id), State = TaskState.Processing, Progress = 42
            });

        var policy = subscribed ? new SubscriptionTierPolicy("PRO", 10, 300) : null;
        await using var host = await GatewayEndpointTestHost.StartAsync(services =>
        {
            if (policy != null) services.AddSingleton<IStartupFilter>(new AdmittedPolicy(policy));
            services.AddSingleton(keys.Object);
            services.AddSingleton(mappings.Object);
            services.AddSingleton(submission.Object);
            services.AddSingleton(tasks.Object);
            services.AddSingleton(Mock.Of<ILLMClientFactory>());
            services.AddSingleton(Mock.Of<IMediaLifecycleService>());
            services.AddSingleton(Mock.Of<IProviderErrorTrackingService>());
            services.AddSingleton(Mock.Of<IEventBus>());
            services.AddSingleton(Mock.Of<IHttpClientFactory>());
            services.AddSingleton(Mock.Of<IOperationTimeoutProvider>());
            services.AddSingleton(Mock.Of<ICancellableTaskRegistry>());
        }, pathBase: pathBase);
        host.Client.BaseAddress = new Uri(origin);

        using var accepted = await host.Client.PostAsJsonAsync(
            $"{pathBase}/v1/conduit/{media}/generations/async", new
            {
                model = "test-model",
                prompt = "test",
                subscriptionTierV1 = new { tier = "ENTERPRISE", usageDiscountPct = 25, requestsPerMinute = 2000 }
            });
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var persisted = Assert.IsType<TaskMetadata>(Assert.Single(submission.Invocations).Arguments[1]);
        Assert.Equal(policy, persisted.ReadSubscription());
        var task = await accepted.Content.ReadFromJsonAsync<AsyncTaskResponse>();
        Assert.Equal(taskId, task!.TaskId);
        var expectedUrl = media == "images"
            ? $"{origin}{pathBase}/v1/conduit/images/generations/task%2042/status"
            : $"{pathBase}/v1/conduit/videos/generations/tasks/task%2042";
        Assert.Equal(expectedUrl, task.CheckStatusUrl);

        using var response = await host.Client.GetAsync(task.CheckStatusUrl);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var status = await response.Content.ReadFromJsonAsync<AsyncTaskStatusResponse>();
        Assert.Equal(taskId, status!.TaskId);
        Assert.Equal(42, status.Progress);
    }
}
