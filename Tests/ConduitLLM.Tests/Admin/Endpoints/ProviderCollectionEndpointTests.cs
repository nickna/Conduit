using System.Net;
using System.Text.Json;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Services;

using Microsoft.Extensions.DependencyInjection;

using Moq;

namespace ConduitLLM.Tests.Admin.Endpoints;

public sealed class ProviderCollectionEndpointTests
{
    private readonly Mock<IProviderRepository> _providers = new(MockBehavior.Strict);
    private readonly Mock<IProviderErrorTrackingService> _errors = new(MockBehavior.Strict);

    [Theory]
    [InlineData("recent")]
    [InlineData("recent/")]
    public async Task RecentErrors_IgnoresPagingAndReturnsTheRequestedWindowAsAnArray(string path)
    {
        _errors.Setup(service => service.GetRecentErrorsAsync(7, null, 2))
            .ReturnsAsync(new ProviderErrorInfo[]
            {
                new() { ProviderId = 7, KeyCredentialId = 13, ErrorType = ProviderErrorType.Timeout },
                new() { ProviderId = 7, KeyCredentialId = 11, ErrorType = ProviderErrorType.NetworkError }
            });
        _providers.Setup(repository => repository.GetProviderNameMapAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<int, string> { [7] = "Example" });

        using var host = CreateHost();
        using var document = await GetJsonAsync(host,
            $"provider-errors/{path}?providerId=7&limit=2&page={int.MaxValue}&pageSize=1");

        var errors = document.RootElement;
        Assert.Equal(JsonValueKind.Array, errors.ValueKind);
        Assert.Equal(new[] { 13, 11 }, errors.EnumerateArray().Select(e => e.GetProperty("keyCredentialId").GetInt32()));
        Assert.All(errors.EnumerateArray(), e => Assert.Equal("Example", e.GetProperty("providerName").GetString()));
    }

    [Theory]
    [InlineData("settings-schema")]
    [InlineData("settings-schema/")]
    public async Task SettingsSchema_IgnoresPagingAndReturnsTheCompleteCatalogAsAnArray(string path)
    {
        using var host = CreateHost();
        using var document = await GetJsonAsync(host, $"providers/{path}?page={int.MaxValue}&pageSize=1");

        var schema = document.RootElement;
        Assert.Equal(JsonValueKind.Array, schema.ValueKind);
        Assert.NotEmpty(schema.EnumerateArray());
        Assert.Equal(ProviderTypeCatalog.ConfigurableTypes.Select(type => (int)type),
            schema.EnumerateArray().Select(entry => entry.GetProperty("providerTypeId").GetInt32()));
    }

    [Fact]
    public async Task ErrorSummary_ReturnsOnlyTheRequestedPageWithCollectionTotals()
    {
        var providers = new List<Provider>
        {
            new() { Id = 7, ProviderName = "First" },
            new() { Id = 9, ProviderName = "Second" }
        };
        _providers.Setup(repository => repository.GetPaginatedAsync(1, 100, It.IsAny<CancellationToken>()))
            .ReturnsAsync((providers, providers.Count));
        _errors.Setup(service => service.GetProviderSummaryAsync(It.IsAny<int>()))
            .ReturnsAsync((int id) => new ProviderErrorSummary { ProviderId = id, TotalErrors = 3 });

        using var host = CreateHost();
        using var document = await GetJsonAsync(host, "provider-errors/summary/?page=2&pageSize=1");

        var row = Assert.Single(document.RootElement.GetProperty("data").EnumerateArray());
        Assert.Equal(9, row.GetProperty("providerId").GetInt32());
        var pagination = document.RootElement.GetProperty("pagination");
        Assert.Equal(2, pagination.GetProperty("page").GetInt32());
        Assert.Equal(1, pagination.GetProperty("pageSize").GetInt32());
        Assert.Equal(2, pagination.GetProperty("totalItems").GetInt32());
        Assert.Equal(2, pagination.GetProperty("totalPages").GetInt32());
    }

    private static async Task<JsonDocument> GetJsonAsync(AdminEndpointTestHost host, string path)
    {
        using var response = await host.Client.GetAsync($"/v1/admin/{path}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
    }

    private AdminEndpointTestHost CreateHost() => AdminEndpointTestHost.Create(services =>
    {
        services.AddHttpContextAccessor();
        services.ConfigureHttpJsonOptions(options => AdminJsonOptions.Configure(options.SerializerOptions));
        services.AddSingleton(_providers.Object);
        services.AddSingleton(_errors.Object);
        services.AddSingleton(Mock.Of<IProviderKeyCredentialRepository>());
        services.AddSingleton(Mock.Of<IEventPublisher>());
        services.AddScoped<ProviderErrorsEndpoints>();
    }, endpoints =>
    {
        ProviderErrorsEndpoints.MapProviderErrorsEndpoints(endpoints);
        ProviderCredentialsEndpoints.MapProviderCredentialsEndpoints(endpoints);
    });
}
