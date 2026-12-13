using System.Net.Http.Json;
using System.Text.Json;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Core.Interfaces;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using Moq;

namespace ConduitLLM.Tests.Admin.Endpoints;

public sealed class AdminCollectionContractTests
{
    [Fact]
    public async Task PaginationIsIndependentOfLoggingAndRouteDescription()
    {
        using var host = AdminEndpointTestHost.Create(_ => { }, endpoints =>
        {
            static IResult Items() => Results.Ok(new[] { "a", "b", "c" });
            endpoints.MapGet("/paged", Items).WithCollectionPagination();
            endpoints.MapGet("/logged", Items)
                .AddEndpointFilter<OperationLoggingEndpointFilter>().WithCollectionPagination();
            endpoints.MapGet("/plain", Items)
                .AddEndpointFilter<OperationLoggingEndpointFilter>().AsBoundedCollection();
        });

        const string query = "?page=2&pageSize=2";
        foreach (var route in new[] { "/paged", "/logged" })
        {
            var data = await AdminPaginationAssertions.ReadPageAsync(host.Client, route + query, 2, 2, 3, 2);
            Assert.Equal("c", Assert.Single(data.EnumerateArray()).GetString());
        }
        Assert.Equal(new[] { "a", "b", "c" }, await host.Client.GetFromJsonAsync<string[]>("/plain" + query));
    }

    [Theory]
    [InlineData("", 50, false)]
    [InlineData("?limit=1&page=2&pageSize=1", 1, true)]
    public async Task WebhookRecovery_ReturnsBoundedArrays(string query, int limit, bool nonempty)
    {
        var recovery = new Mock<IWebhookRecovery>(MockBehavior.Strict);
        var time = DateTime.UnixEpoch;
        recovery.Setup(service => service.InspectAsync(null, null, null, limit, It.IsAny<CancellationToken>()))
            .ReturnsAsync(nonempty ? [new WebhookDeliveryInspection("receipt", "evt", "task", 1,
                "Pending", 1, 1, time, time, time, time, time, null, null)] : []);
        recovery.Setup(service => service.DeadLettersAsync(limit, It.IsAny<CancellationToken>()))
            .ReturnsAsync(nonempty ? [new WebhookDeadLetterInspection(Guid.NewGuid(), "receipt", time)] : []);

        using var host = AdminEndpointTestHost.Create(
            services => services.AddSingleton(recovery.Object), endpoints => endpoints.MapWebhookRecoveryEndpoints());
        const string path = "/v1/admin/webhook-deliveries";
        foreach (var route in new[] { path, path + "/dead-letters" })
        {
            var body = await host.Client.GetFromJsonAsync<JsonElement>(route + query);
            Assert.Equal(JsonValueKind.Array, body.ValueKind);
            Assert.Equal(nonempty ? 1 : 0, body.GetArrayLength());
        }
        recovery.VerifyAll();
    }
}
