using System.Net;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;

using Microsoft.Extensions.DependencyInjection;

using Moq;

namespace ConduitLLM.Tests.Gateway.Endpoints;

public sealed class TasksEndpointsOwnershipTests
{
    [Theory]
    [InlineData("POST", "/v1/conduit/tasks/job/cancel", "image_generation")]
    [InlineData("POST", "/v1/conduit/tasks/job/cancel", "video_generation")]
    [InlineData("DELETE", "/v1/conduit/videos/generations/job", "video_generation")]
    public async Task MediaCancellationOnlySignalsTheWorkerAfterWinningTheTransitionAsync(
        string method, string path, string type)
    {
        var tasks = new Mock<IAsyncTaskService>();
        var registry = new Mock<ICancellableTaskRegistry>();
        // A throwing local callback must not prevent delivery to the replica that owns the work.
        if (method == "DELETE")
            registry.Setup(r => r.TryCancel("job")).Throws(new AggregateException("callback failed"));
        var status = new AsyncTaskStatus
        {
            TaskId = "job", TaskType = type, State = TaskState.Indeterminate, Metadata = new TaskMetadata(1)
        };
        tasks.Setup(t => t.GetTaskStatusAsync("job", It.IsAny<CancellationToken>())).ReturnsAsync(status);
        // The first cached terminal state predates a retry. The second active one predates completion.
        tasks.SetupSequence(t => t.CancelTaskAsync("job", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true).ReturnsAsync(false).ReturnsAsync(false);

        await using var host = await GatewayEndpointTestHost.StartAsync(services =>
        {
            services.AddSingleton(tasks.Object);
            services.AddSingleton(registry.Object);
            services.AddSingleton(Mock.Of<IMediaTaskSubmission>());
            services.AddSingleton(Mock.Of<IOperationTimeoutProvider>());
            services.AddSingleton(Mock.Of<IModelProviderMappingReader>());
            var keys = new Mock<IVirtualKeyRuntimeService>();
            keys.Setup(s => s.ValidateVirtualKeyAsync("test-key", null))
                .ReturnsAsync(VirtualKeyValidationOutcome.Success(new VirtualKey { Id = 1, KeyHash = "test-hash" }));
            services.AddSingleton(keys.Object);
        });

        async Task<HttpStatusCode> CancelAsync()
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            using var response = await host.Client.SendAsync(request);
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.NoContent, await CancelAsync());
        status.State = TaskState.Processing;
        var inactive = method == "DELETE" ? HttpStatusCode.Conflict : HttpStatusCode.NoContent;
        Assert.Equal(inactive, await CancelAsync());
        status.State = TaskState.Indeterminate;
        Assert.Equal(inactive, await CancelAsync());

        tasks.Verify(t => t.CancelTaskAsync("job", It.IsAny<CancellationToken>()), Times.Exactly(3));
        registry.Verify(r => r.TryCancel("job"), Times.Once);
    }

    [Theory]
    [InlineData("/v1/conduit/tasks/task_owned")]
    [InlineData("/v1/conduit/tasks/task_owned/poll?timeout=1&interval=1")]
    public async Task OwnedStatus_DoesNotExposeOperatorRecoveryEvidenceOrMutateCachedMetadata(string path)
    {
        var taskService = new Mock<IAsyncTaskService>();
        var status = new AsyncTaskStatus { TaskId = "task_owned", State = TaskState.Completed,
            Metadata = new TaskMetadata(1) { Model = "test-model", Prompt = "safe prompt", CorrelationId = "safe-correlation",
                VideoId = "safe-video", Priority = 3, Payload = "private-payload", WebhookUrl = "https://private.example/hook",
                WebhookHeaders = new() { ["Authorization"] = "Bearer private-webhook" },
                ExtensionData = new() { ["VirtualKey"] = "private-parent-key", ["Request"] = "private-request" },
                MediaProvider = new(1, 7, "provider-model", "Test"),
                ProviderInvocationWorkerId = "private-worker", Reconciliation = new() { Evidence = "private-incident",
                    ResultUrls = ["https://provider.example/media?signature=private-token"] },
                ReconciliationHistory = [new() { Evidence = "private-history" }] } };
        taskService.Setup(x => x.GetTaskStatusAsync(status.TaskId, It.IsAny<CancellationToken>())).ReturnsAsync(status);
        taskService.Setup(x => x.PollTaskUntilCompletedAsync(status.TaskId, It.IsAny<TimeSpan>(), It.IsAny<TimeSpan>(),
            It.IsAny<CancellationToken>())).ReturnsAsync(status);
        await using var host = await GatewayEndpointTestHost.StartAsync(services => services.AddSingleton(taskService.Object));
        var response = await host.Client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("test-model", json);
        Assert.Contains("safe prompt", json);
        Assert.Contains("safe-correlation", json);
        Assert.Contains("safe-video", json);
        Assert.DoesNotContain("private-", json);
        using var document = System.Text.Json.JsonDocument.Parse(json);
        var metadata = document.RootElement.GetProperty("metadata");
        foreach (var name in new[] { "payload", "webhookUrl", "webhookHeaders", "VirtualKey", "Request",
                     "reconciliation", "reconciliationHistory", "mediaProvider", "providerInvocationWorkerId" })
            Assert.True(!metadata.TryGetProperty(name, out var property) || property.ValueKind == System.Text.Json.JsonValueKind.Null);
        Assert.NotNull(status.Metadata.Reconciliation); Assert.NotNull(status.Metadata.MediaProvider);
        Assert.Equal("private-parent-key", status.Metadata.ExtensionData!["VirtualKey"]);
        Assert.Equal("Bearer private-webhook", status.Metadata.WebhookHeaders!["Authorization"]);
    }

    [Theory]
    [InlineData("GET", "/v1/conduit/tasks/task_other")]
    [InlineData("GET", "/v1/conduit/tasks/task_other/poll?timeout=1&interval=1")]
    [InlineData("POST", "/v1/conduit/tasks/task_other/cancel")]
    [InlineData("GET", "/v1/conduit/videos/generations/tasks/task_other")]
    [InlineData("POST", "/v1/conduit/videos/generations/tasks/task_other/retry")]
    [InlineData("DELETE", "/v1/conduit/videos/generations/task_other")]
    public async Task TaskRoutes_HideTasksOwnedByAnotherVirtualKey(string method, string path)
    {
        var taskService = new Mock<IAsyncTaskService>();
        taskService
            .Setup(service => service.GetTaskStatusAsync(
                "task_other", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AsyncTaskStatus
            {
                TaskId = "task_other",
                Metadata = new TaskMetadata(virtualKeyId: 2)
            });

        var keys = new Mock<IVirtualKeyRuntimeService>();
        keys.Setup(service => service.ValidateVirtualKeyAsync("test-key", null))
            .ReturnsAsync(VirtualKeyValidationOutcome.Success(new VirtualKey { Id = 1, KeyHash = "test-hash" }));
        await using var host = await GatewayEndpointTestHost.StartAsync(services =>
        {
            services.AddSingleton(taskService.Object);
            services.AddSingleton(keys.Object);
            services.AddSingleton(Mock.Of<IMediaTaskSubmission>());
            services.AddSingleton(Mock.Of<IOperationTimeoutProvider>());
            services.AddSingleton(Mock.Of<ICancellableTaskRegistry>());
            services.AddSingleton(Mock.Of<IModelProviderMappingReader>());
        });
        using var request = new HttpRequestMessage(new HttpMethod(method), path);

        var response = await host.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        taskService.Verify(service => service.GetTaskStatusAsync("task_other", It.IsAny<CancellationToken>()), Times.Once);
        taskService.VerifyNoOtherCalls();
    }
}
