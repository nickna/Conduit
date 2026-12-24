using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Configuration;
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
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetByProvider_MixedIdentifiers_ReturnsPrimaryForRequestedProvider(bool reverse)
    {
        var model = new Model { Id = 41, Name = "Example" };
        ModelProviderTypeAssociation[] identifiers =
        [
            new() { Id = 7, Provider = ProviderType.OpenRouter, Identifier = "vendor/other", IsPrimary = true },
            new() { Id = 8, Provider = ProviderType.OpenAI, Identifier = "secondary" },
            new() { Id = 9, Provider = ProviderType.OpenAI, Identifier = "preferred", IsPrimary = true }
        ];
        foreach (var identifier in reverse ? identifiers.Reverse() : identifiers.AsEnumerable())
        {
            model.Identifiers.Add(identifier);
        }
        _models.Setup(r => r.GetByProviderAsync(ProviderType.OpenAI, It.IsAny<CancellationToken>()))
            .ReturnsAsync([model]);

        using var host = CreateHost();
        var page = await AdminPaginationAssertions.ReadPageAsync(host.Client,
            "/v1/admin/models/provider/models/openai", 1, 50, 1, 1);
        Assert.Equal("preferred", Assert.Single(page.EnumerateArray()).GetProperty("providerModelId").GetString());
    }

    [Fact]
    public async Task IdentifierWritesAndReadsReturnTheSameResourceWhileProviderViewsSelectOnlyTheIdentifier()
    {
        var model = new Model { Id = 41, Name = "Example", SupportsStreaming = true };
        _models.Setup(r => r.GetByIdWithDetailsAsync(41, It.IsAny<CancellationToken>())).ReturnsAsync(model);
        _models.Setup(r => r.UpdateModelAsync(model, It.IsAny<CancellationToken>()))
            .Callback<Model, CancellationToken>((value, _) => Assert.Single(value.Identifiers).Id = 7)
            .ReturnsAsync(model);
        _models.Setup(r => r.GetByProviderAsync(ProviderType.OpenAI, It.IsAny<CancellationToken>()))
            .ReturnsAsync([model]);

        using var host = CreateHost();
        const string root = "/v1/admin/models/41";
        const string identifiers = root + "/identifiers";
        using var created = await host.Client.PostAsJsonAsync(identifiers, new
        {
            identifier = "provider-model",
            provider = (int)ProviderType.OpenAI,
            metadata = new { version = 3 },
            inputModalities = new[] { "image" },
            operationalCapabilities = new { supportsStreaming = false }
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var initial = await created.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, initial.GetProperty("metadata").GetProperty("version").GetInt32());
        Assert.False(initial.GetProperty("operationalCapabilities").GetProperty("supportsStreaming").GetBoolean());
        await AssertViewsAsync(initial);

        using var patch = new StringContent("""{"metadata":null,"maxInputTokens":256}""",
            Encoding.UTF8, "application/merge-patch+json");
        using var updated = await host.Client.PatchAsync(identifiers + "/7", patch);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var current = await updated.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, current.GetProperty("metadata").ValueKind);
        Assert.Equal(256, current.GetProperty("maxInputTokens").GetInt32());
        Assert.Equal("image", current.GetProperty("inputModalities")[0].GetString());
        await AssertViewsAsync(current);

        var byProvider = await AdminPaginationAssertions.ReadPageAsync(host.Client,
            "/v1/admin/models/provider/models/openai", 1, 50, 1, 1);
        var selected = Assert.Single(byProvider.EnumerateArray());
        Assert.Equal("provider-model", selected.GetProperty("providerModelId").GetString());
        Assert.True(selected.GetProperty("supportsStreaming").GetBoolean());
        Assert.Equal(JsonValueKind.Null, selected.GetProperty("identifiers").ValueKind);

        async Task AssertViewsAsync(JsonElement expected)
        {
            var list = await AdminPaginationAssertions.ReadPageAsync(host.Client, identifiers, 1, 50, 1, 1);
            var modelDto = await host.Client.GetFromJsonAsync<JsonElement>(root);
            Assert.True(JsonElement.DeepEquals(expected, Assert.Single(list.EnumerateArray())));
            Assert.True(JsonElement.DeepEquals(expected, Assert.Single(modelDto.GetProperty("identifiers").EnumerateArray())));
        }
    }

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
