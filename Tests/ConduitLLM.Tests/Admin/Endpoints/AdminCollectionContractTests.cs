using System.Net.Http.Json;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Serialization;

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
        using var host = AdminEndpointTestHost.Create(ConfigureJson, endpoints =>
        {
            static IResult Items() => Results.Ok(new List<string> { "a", "b", "c" });
            endpoints.MapGet("/paged", Items).ProducesInMemoryPage<string>();
            endpoints.MapGet("/logged", Items)
                .AddEndpointFilter<OperationLoggingEndpointFilter>().ProducesInMemoryPage<string>();
            endpoints.MapGet("/plain", Items)
                .AddEndpointFilter<OperationLoggingEndpointFilter>().WithMetadata(AdminCollectionResponse.FixedArray);
        });

        const string query = "?page=2&pageSize=2";
        foreach (var route in new[] { "/paged", "/logged" })
        {
            var data = await AdminPaginationAssertions.ReadPageAsync(host.Client, route + query, 2, 2, 3, 2);
            Assert.Equal("c", Assert.Single(data.EnumerateArray()).GetString());
        }
        var plain = await host.Client.GetFromJsonAsync("/plain" + query, CoreHttpJsonContext.Default.ListString);
        Assert.Equal(new[] { "a", "b", "c" }, plain);
    }

    [Theory]
    [InlineData("", 50, 0, 1, 50, 0, null)]
    [InlineData("?limit=1", 1, 1, 1, 50, 1, "receipt-1")]
    [InlineData("?limit=1&page=2&pageSize=1", 1, 1, 2, 1, 1, null)]
    [InlineData("?limit=3&page=2&pageSize=2", 3, 3, 2, 2, 2, "receipt-3")]
    public async Task WebhookRecovery_PagesTheLimitedResult(
        string query, int limit, int count, int page, int pageSize, int totalPages, string? expectedReceipt)
    {
        var recovery = new Mock<IWebhookRecovery>(MockBehavior.Strict);
        var time = DateTime.UnixEpoch;
        var receipts = Enumerable.Range(1, count).Select(i => $"receipt-{i}").ToArray();
        recovery.Setup(service => service.InspectAsync(null, null, null, limit, It.IsAny<CancellationToken>()))
            .ReturnsAsync(receipts.Select(id => new WebhookDeliveryInspection(id, "evt", "task", 1,
                "Pending", 1, 1, time, time, time, time, time, null, null)).ToList());
        recovery.Setup(service => service.DeadLettersAsync(limit, It.IsAny<CancellationToken>()))
            .ReturnsAsync(receipts.Select(id => new WebhookDeadLetterInspection(Guid.NewGuid(), id, time)).ToList());

        using var host = AdminEndpointTestHost.Create(services =>
        {
            ConfigureJson(services);
            services.AddSingleton(recovery.Object);
        }, endpoints => endpoints.MapWebhookRecoveryEndpoints());
        const string path = "/v1/admin/webhook-deliveries";
        foreach (var (route, idProperty) in new[] { (path, "id"), (path + "/dead-letters", "deliveryId") })
        {
            var data = await AdminPaginationAssertions.ReadPageAsync(host.Client, route + query,
                page, pageSize, count, totalPages);
            if (expectedReceipt is null)
                Assert.Empty(data.EnumerateArray());
            else
                Assert.Equal(expectedReceipt, Assert.Single(data.EnumerateArray()).GetProperty(idProperty).GetString());
        }
        recovery.VerifyAll();
    }

    private static void ConfigureJson(IServiceCollection services) =>
        services.ConfigureHttpJsonOptions(options => AdminJsonOptions.Configure(options.SerializerOptions));
}
