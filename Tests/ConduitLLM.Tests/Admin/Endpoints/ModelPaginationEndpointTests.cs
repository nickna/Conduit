using System.Net;
using System.Text.Json;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Configuration.Repositories;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

using Moq;

namespace ConduitLLM.Tests.Admin.Endpoints;

public sealed class ModelPaginationEndpointTests
{
    private readonly Mock<IModelRepository> _models = new(MockBehavior.Strict);
    private readonly Mock<IModelAuthorRepository> _authors = new(MockBehavior.Strict);

    [Theory]
    [InlineData("models")]
    [InlineData("models/")]
    [InlineData("models?page=abc&pageSize=abc")]
    [InlineData("models/paged")]
    [InlineData("models/paged/?page=0&pageSize=-1")]
    public async Task Model_lists_normalize_to_one_default_page(string path)
    {
        _models.Setup(repository => repository.GetPaginatedWithFilterAsync(
                1, 50, null, null, null, It.Is<CancellationToken>(ct => ct.CanBeCanceled)))
            .ReturnsAsync((new List<Model> { new() { Id = 41, Name = "Example" } }, 151));

        using var host = CreateHost();
        await AssertPageAsync(host, path, 1, 50, 4);
        Assert.Single(_models.Invocations);
    }

    [Theory]
    [InlineData("models", true)]
    [InlineData("models/paged", false)]
    public async Task Model_lists_pass_filters_and_clamped_page_to_one_query(string path, bool hasProviders)
    {
        _models.Setup(repository => repository.GetPaginatedWithFilterAsync(
                2, 100, "Example", "chat", hasProviders, It.Is<CancellationToken>(ct => ct.CanBeCanceled)))
            .ReturnsAsync((new List<Model> { new() { Id = 41, Name = "Example" } }, 151));

        using var host = CreateHost();
        await AssertPageAsync(host,
            $"{path}/?page=2&pageSize=500&search=Example&capability=chat&hasProviders={hasProviders}",
            2, 100, 2);
        Assert.Single(_models.Invocations);
    }

    [Theory]
    [InlineData("models/paged?page=abc")]
    [InlineData("models/paged?pageSize=abc")]
    [InlineData("models?hasProviders=abc")]
    [InlineData("models/paged?hasProviders=abc")]
    public async Task Malformed_typed_parameters_fail_before_querying(string path)
    {
        using var host = CreateHost();
        using var response = await host.Client.GetAsync($"/v1/admin/{path}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_models.Invocations);
    }

    [Theory]
    [InlineData("model-authors", 1, 50, 4)]
    [InlineData("model-authors/?page=abc&pageSize=0", 1, 50, 4)]
    [InlineData("model-authors?page=3&pageSize=25", 3, 25, 7)]
    [InlineData("model-authors/?page=2&pageSize=500", 2, 100, 2)]
    public async Task Authors_fetch_only_the_requested_page(string path, int page, int pageSize, int totalPages)
    {
        _authors.Setup(repository => repository.GetPaginatedAsync(
                page, pageSize, It.Is<CancellationToken>(ct => ct.CanBeCanceled)))
            .ReturnsAsync((new List<ModelAuthor> { new() { Id = 41, Name = "Example" } }, 151));

        using var host = CreateHost();
        await AssertPageAsync(host, path, page, pageSize, totalPages);
        Assert.Single(_authors.Invocations);
    }

    private static async Task AssertPageAsync(
        AdminEndpointTestHost host, string path, int page, int pageSize, int totalPages)
    {
        using var response = await host.Client.GetAsync($"/v1/admin/{path}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var row = Assert.Single(document.RootElement.GetProperty("data").EnumerateArray());
        Assert.Equal(41, row.GetProperty("id").GetInt32());
        Assert.Equal("Example", row.GetProperty("name").GetString());
        var pagination = document.RootElement.GetProperty("pagination");
        Assert.Equal(page, pagination.GetProperty("page").GetInt32());
        Assert.Equal(pageSize, pagination.GetProperty("pageSize").GetInt32());
        Assert.Equal(151, pagination.GetProperty("totalItems").GetInt32());
        Assert.Equal(totalPages, pagination.GetProperty("totalPages").GetInt32());
    }

    private AdminEndpointTestHost CreateHost() => AdminEndpointTestHost.Create(services =>
    {
        services.AddHttpContextAccessor();
        services.ConfigureHttpJsonOptions(options => AdminJsonOptions.Configure(options.SerializerOptions));
        services.AddSingleton(_models.Object);
        services.AddSingleton(_authors.Object);
        services.AddSingleton(Mock.Of<IModelSeriesRepository>());
        services.AddSingleton(Mock.Of<IAdminModelProviderMappingService>());
        services.AddSingleton(Mock.Of<IProviderRepository>());
        services.AddSingleton(Mock.Of<IEventBus>());
        services.AddScoped<ModelEndpoints>();
    }, endpoints =>
    {
        ModelEndpoints.MapModelEndpoints(endpoints);
        endpoints.MapModelAuthorEndpoints();
    });
}
