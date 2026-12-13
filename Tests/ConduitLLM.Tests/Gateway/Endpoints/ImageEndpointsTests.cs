using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Services;

using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace ConduitLLM.Tests.Gateway.Endpoints;

public sealed class ImageEndpointsTests
{
    private const string SyncPath = "/v1/images/generations";
    private const string TasksPath = "/v1/conduit/images/generations";
    private const string TaskId = "task-42";
    private const string CancelPath = TasksPath + "/" + TaskId;
    private const string StatusPath = CancelPath + "/status";
    private readonly Mock<IAsyncTaskService> _tasks = new();
    private readonly Mock<IEventPublisher> _events = new();
    private readonly Mock<IModelProviderMappingReader> _mappings = new();
    private readonly Mock<ILLMClientFactory> _clients = new();

    private Task<GatewayEndpointTestHost> StartAsync(bool hasBalance = true)
    {
        var keys = new Mock<IVirtualKeyRuntimeService>();
        keys.Setup(service => service.ValidateVirtualKeyAsync("test-key", null))
            .ReturnsAsync(hasBalance
                ? VirtualKeyValidationOutcome.Success(new VirtualKey { Id = 1, KeyHash = "test-hash" })
                : VirtualKeyValidationOutcome.Failure("insufficient_balance", 402, "Insufficient balance."));

        return GatewayEndpointTestHost.StartAsync(services =>
        {
            services.AddSingleton(keys.Object);
            services.AddSingleton(_tasks.Object);
            services.AddSingleton(_events.Object);
            services.AddSingleton(_mappings.Object);
            services.AddSingleton(_clients.Object);
            services.AddSingleton(Mock.Of<IMediaTaskSubmission>());
            services.AddSingleton(Mock.Of<IMediaLifecycleService>());
            services.AddSingleton(Mock.Of<IProviderErrorTrackingService>());
            services.AddSingleton(Mock.Of<IEventBus>());
            services.AddSingleton(Mock.Of<IHttpClientFactory>());
        });
    }

    [Theory]
    [InlineData("POST", SyncPath)]
    [InlineData("POST", TasksPath + "/async")]
    [InlineData("GET", StatusPath)]
    [InlineData("DELETE", CancelPath)]
    public async Task ImageRoutesRequireAuthenticationAndBalance(string method, string path)
    {
        await using var host = await StartAsync(hasBalance: false);
        using var anonymous = Request();
        anonymous.Headers.Add("X-Test-Anonymous", "true");
        using var unauthorized = await host.Client.SendAsync(anonymous);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);

        using var authenticated = Request();
        using var denied = await host.Client.SendAsync(authenticated);
        Assert.Equal(HttpStatusCode.PaymentRequired, denied.StatusCode);
        _mappings.VerifyNoOtherCalls();
        _tasks.VerifyNoOtherCalls();
        _events.VerifyNoOtherCalls();

        HttpRequestMessage Request() => new(new HttpMethod(method), path)
        {
            Content = method == "POST" ? JsonContent.Create(new { prompt = "test" }) : null
        };
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("no-metadata")]
    [InlineData("foreign")]
    [InlineData("no-caller")]
    public async Task StatusAndCancellationRequireVerifiedTaskOwnership(string scenario)
    {
        _tasks.Setup(service => service.GetTaskStatusAsync(TaskId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(scenario == "missing" ? null : new AsyncTaskStatus
            {
                TaskId = TaskId,
                State = TaskState.Processing,
                Metadata = scenario == "no-metadata" ? null : new TaskMetadata(scenario == "foreign" ? 2 : 1)
            });

        await using var host = await StartAsync();
        if (scenario == "no-caller")
            host.Client.DefaultRequestHeaders.Add("X-Test-Key-Id", "unavailable");

        using var status = await host.Client.GetAsync(StatusPath);
        using var cancel = await host.Client.DeleteAsync(CancelPath);
        foreach (var response in new[] { status, cancel })
        {
            Assert.Equal(scenario == "no-caller" ? HttpStatusCode.Unauthorized : HttpStatusCode.NotFound, response.StatusCode);
            var error = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error");
            Assert.Equal(scenario == "no-caller" ? "unauthorized" : "not_found", error.GetProperty("code").GetString());
            if (scenario != "no-caller")
                Assert.Equal("task_id", error.GetProperty("param").GetString());
        }
        if (scenario == "no-caller")
            _tasks.VerifyNoOtherCalls();
        else
            _tasks.Verify(service => service.GetTaskStatusAsync(TaskId,
                It.Is<CancellationToken>(token => token.CanBeCanceled)), Times.Exactly(2));
        _events.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(TaskState.Pending)]
    [InlineData(TaskState.Processing)]
    public async Task OwnerCanCancelAnActiveTaskOnly(TaskState state)
    {
        var task = new AsyncTaskStatus { TaskId = TaskId, TaskType = "image_generation", State = state, Metadata = new TaskMetadata(1) };
        _tasks.Setup(service => service.GetTaskStatusAsync(TaskId, It.IsAny<CancellationToken>())).ReturnsAsync(task);
        _tasks.Setup(service => service.CancelTaskAsync(TaskId, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        await using var host = await StartAsync();

        using var accepted = await host.Client.DeleteAsync(CancelPath);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        task.State = TaskState.Completed;
        using var completed = await host.Client.DeleteAsync(CancelPath);
        Assert.Equal(HttpStatusCode.BadRequest, completed.StatusCode);
        _tasks.Verify(service => service.CancelTaskAsync(TaskId, It.IsAny<CancellationToken>()), Times.Once);
        _events.Verify(publisher => publisher.PublishFireAndForget(
            It.Is<ImageGenerationCancelled>(e => e.VirtualKeyId == 1 && e.TaskId == TaskId),
            It.IsAny<string>(), It.IsAny<object?>()), Times.Once);
        _events.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SyncGenerationResolvesDefaultAliasBeforeSendingProviderModel()
    {
        _mappings.Setup(reader => reader.GetMappingByModelAliasAsync("dall-e-2"))
            .ReturnsAsync(new ModelProviderMapping
            {
                ModelAlias = "dall-e-2",
                ProviderModelId = "provider-image",
                ModelProviderTypeAssociation = new ModelProviderTypeAssociation
                {
                    Model = new Model { SupportsImageGeneration = true }
                }
            });
        var client = new Mock<ILLMClient>();
        _clients.Setup(factory => factory.GetClientAsync("dall-e-2", default)).ReturnsAsync(client.Object);
        client.Setup(provider => provider.CreateImageAsync(
                It.Is<ImageGenerationRequest>(r => r.Model == "provider-image"), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ImageGenerationResponse { Created = 123, Data = [] });
        await using var host = await StartAsync();

        using var response = await host.Client.PostAsJsonAsync(SyncPath, new { prompt = "test" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var image = await response.Content.ReadFromJsonAsync<ImageGenerationResponse>();
        Assert.Equal(123, image!.Created);
    }
}
