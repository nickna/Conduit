using System.Net;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Functions.Entities;
using ConduitLLM.Functions.Enums;
using ConduitLLM.Functions.Interfaces;
using ConduitLLM.Persistence;
using ConduitLLM.Tests.TestInfrastructure;

using Microsoft.Extensions.DependencyInjection;

using Moq;

namespace ConduitLLM.Tests.Admin.Endpoints;

public sealed class AdminHistoryEndpointTests
{
    [Theory]
    [InlineData("")]
    [InlineData("/unread")]
    public async Task NotificationPages_EnrichOnlyTheRequestedPage(string suffix)
    {
        var notifications = new Mock<INotificationRepository>(MockBehavior.Strict);
        var keys = new Mock<IVirtualKeyRepository>(MockBehavior.Strict);
        var page = new List<Notification>
        {
            new() { Id = 5, VirtualKeyId = 35 },
            new() { Id = 6, VirtualKeyId = 35 },
            new() { Id = 7 }
        };
        if (suffix.Length == 0)
            notifications.Setup(r => r.GetPaginatedAsync(2, 3, It.Is<CancellationToken>(ct => ct.CanBeCanceled)))
                .ReturnsAsync((page, 8));
        else
            notifications.Setup(r => r.GetUnreadPaginatedAsync(2, 3, It.Is<CancellationToken>(ct => ct.CanBeCanceled)))
                .ReturnsAsync((page, 8));
        keys.Setup(r => r.GetKeyNamesByIdsAsync(
                It.Is<List<int>>(ids => ids.Count == 1 && ids[0] == 35),
                It.Is<CancellationToken>(ct => ct.CanBeCanceled)))
            .ReturnsAsync(new Dictionary<int, string> { [35] = "key-35" });

        using var host = AdminEndpointTestHost.Create(services =>
        {
            services.ConfigureHttpJsonOptions(options => AdminJsonOptions.Configure(options.SerializerOptions));
            services.AddSingleton(notifications.Object);
            services.AddSingleton(keys.Object);
            services.AddScoped<IAdminNotificationService, AdminNotificationService>();
        }, endpoints => endpoints.MapNotificationsEndpoints());
        var data = await AdminPaginationAssertions.ReadPageAsync(host.Client,
            $"/v1/admin/notifications{suffix}?page=2&pageSize=3", 2, 3, 8, 3);

        Assert.Equal(new[] { 5, 6, 7 }, data.EnumerateArray().Select(n => n.GetProperty("id").GetInt32()));
        Assert.Equal("key-35", data[0].GetProperty("virtualKeyName").GetString());
        Assert.Equal("key-35", data[1].GetProperty("virtualKeyName").GetString());
        Assert.Single(keys.Invocations);
        Assert.Single(notifications.Invocations);
    }

    [Fact]
    public async Task ExecutionPages_SendEachFilterAndOnlyOneNormalizedPageToTheRepository()
    {
        var repository = new Mock<IFunctionExecutionRepository>(MockBehavior.Strict);
        using var host = AdminEndpointTestHost.Create(services =>
        {
            services.ConfigureHttpJsonOptions(options => AdminJsonOptions.Configure(options.SerializerOptions));
            services.AddSingleton(repository.Object);
        }, endpoints => endpoints.MapFunctionExecutionsEndpoints());

        var routes = new Dictionary<string, FunctionExecutionFilter>
        {
            ["virtual-keys/17"] = new FunctionExecutionFilter.ByVirtualKey(17),
            ["configuration/9"] = new FunctionExecutionFilter.ByConfiguration(9),
            ["state/running"] = new FunctionExecutionFilter.ByState(ExecutionState.Running),
            ["expired-leases"] = new FunctionExecutionFilter.ExpiredLeases(),
            ["ready-for-retry"] = new FunctionExecutionFilter.ReadyForRetry()
        };
        const string root = "/v1/admin/function-executions";
        foreach (var (path, filter) in routes)
        {
            var execution = DurableLifecycleTestData.NewFunctionExecution(DateTime.UtcNow);
            repository.Setup(r => r.GetHistoryPageAsync(filter, 2, 100, It.Is<CancellationToken>(ct => ct.CanBeCanceled)))
                .ReturnsAsync((new List<FunctionExecution> { execution }, 101));
            var data = await AdminPaginationAssertions.ReadPageAsync(
                host.Client, $"{root}/{path}?page=2&pageSize=500", 2, 100, 101, 2);
            var item = Assert.Single(data.EnumerateArray());
            Assert.Equal(execution.Id, item.GetProperty("id").GetGuid());
            Assert.Equal(execution.VirtualKeyId, item.GetProperty("admin").GetProperty("virtualKeyId").GetInt32());
        }

        using var invalid = await host.Client.GetAsync($"{root}/state/invalid");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(routes.Count, repository.Invocations.Count);
        repository.VerifyAll();
    }
}
