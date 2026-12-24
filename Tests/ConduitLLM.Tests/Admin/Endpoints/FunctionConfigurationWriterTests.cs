using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Services;
using ConduitLLM.Functions.Entities;
using ConduitLLM.Functions.Enums;
using ConduitLLM.Functions.Interfaces;
using ConduitLLM.Persistence;

using Microsoft.Extensions.DependencyInjection;

using Moq;

namespace ConduitLLM.Tests.Admin.Endpoints;

public sealed class FunctionConfigurationWriterTests
{
    private const string Path = "/v1/admin/function-configurations";
    private readonly Mock<IFunctionConfigurationRepository> _configurations = new(MockBehavior.Strict);
    private readonly List<FunctionConfigurationChanged> _events = [];

    [Fact]
    public async Task ConfigurationWrites_PublishOncePerActualChangeAndKeepPatchFlagsInSync()
    {
        var config = new FunctionConfiguration
        {
            Id = 7, ConfigurationName = "search", ProviderType = FunctionProviderType.Exa,
            Purpose = FunctionPurpose.Search, IsEnabled = true, CacheTtlMinutes = 10,
            ProviderSettings = """{"region":"east","limits":{"max":10,"min":1}}"""
        };
        _configurations.Setup(r => r.CreateAsync(It.IsAny<FunctionConfiguration>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(config.Id);
        _configurations.Setup(r => r.GetByIdAsync(config.Id, It.IsAny<CancellationToken>())).ReturnsAsync(config);
        _configurations.Setup(r => r.UpdateAsync(config, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _configurations.Setup(r => r.DeleteAsync(config.Id, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        using var host = CreateHost();
        using var created = await host.Client.PostAsJsonAsync(Path, new { configurationName = "search", providerType = "exa" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal($"{Path}/7", created.Headers.Location?.OriginalString);

        await PatchAsync("""{"isEnabled":true}""");
        Assert.Single(_events);
        await PatchAsync("""{"isEnabled":false,"cacheTtlMinutes":null,"providerSettings":{"limits":{"max":null}}}""");
        Assert.False(config.IsEnabled);
        Assert.Null(config.CacheTtlMinutes);
        using var settings = JsonDocument.Parse(config.ProviderSettings);
        Assert.Equal("east", settings.RootElement.GetProperty("region").GetString());
        Assert.Equal(1, settings.RootElement.GetProperty("limits").GetProperty("min").GetInt32());
        Assert.False(settings.RootElement.GetProperty("limits").TryGetProperty("max", out _));
        using var deleted = await host.Client.DeleteAsync($"{Path}/7");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        Assert.Equal(new[] { "Created", "Updated", "Deleted" }, _events.Select(e => e.ChangeType));
        Assert.Equal(new[] { "Created" }, _events[0].ChangedProperties);
        Assert.Equal(new[] { "IsEnabled", "CacheTtlMinutes", "ProviderSettings" }, _events[1].ChangedProperties);
        Assert.Equal(new[] { "Deleted" }, _events[2].ChangedProperties);
        Assert.All(_events, e =>
        {
            Assert.Equal(7, e.FunctionConfigurationId);
            Assert.Equal("search", e.ConfigurationName);
            Assert.Equal("Exa", e.ProviderType);
            Assert.Equal("Search", e.Purpose);
            Assert.Equal(e.ChangeType == "Updated", e.IsEnabledChanged);
            Assert.Equal(e.ChangeType == "Updated", e.CacheTtlChanged);
            Assert.True(Guid.TryParse(e.CorrelationId, out _));
        });

        async Task PatchAsync(string json)
        {
            using var body = new StringContent(json, Encoding.UTF8, "application/merge-patch+json");
            using var response = await host.Client.PatchAsync($"{Path}/7", body);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    [Fact]
    public async Task DeleteWithHistory_ReturnsImpactAndConflictWithoutPublishing()
    {
        _configurations.Setup(r => r.GetDeletionImpactAsync(7, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FunctionDeletionImpact("search", 1, 2, 3, 4));
        _configurations.Setup(r => r.GetByIdAsync(7, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FunctionConfiguration { Id = 7, ConfigurationName = "search" });
        _configurations.Setup(r => r.DeleteAsync(7, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        using var host = CreateHost();
        var preview = await host.Client.GetFromJsonAsync<JsonElement>($"{Path}/deletion-preview/7");
        Assert.Equal("search", preview.GetProperty("configurationName").GetString());
        Assert.Equal(3, preview.GetProperty("executions").GetInt32());
        Assert.Equal(4, preview.GetProperty("callAudits").GetInt32());
        using var response = await host.Client.DeleteAsync($"{Path}/7");
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Empty(_events);
    }

    [Theory]
    [InlineData("mcp", "")]
    [InlineData("mcp", "file:///fixture")]
    [InlineData("custom", "")]
    public async Task CreateWithUnavailableProviderOrMissingServer_RejectsBeforePersistence(string providerType, string baseUrl)
    {
        using var host = CreateHost();
        using var response = await host.Client.PostAsJsonAsync(Path, new { configurationName = "lookup", providerType, baseUrl });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        _configurations.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetSupportedProviders_ExposesOnlyImplementedClientsAndTheirRequirements()
    {
        using var host = CreateHost();
        var providers = await host.Client.GetFromJsonAsync<JsonElement>($"{Path}/providers");
        Assert.Equal(new[] { "exa", "tavily", "mcp" },
            providers.EnumerateArray().Select(p => p.GetProperty("providerType").GetString()));
        var mcp = providers[2];
        Assert.True(mcp.GetProperty("requiresConfiguration").GetBoolean());
        Assert.True(mcp.GetProperty("requiresBaseUrl").GetBoolean());
        Assert.False(mcp.GetProperty("requiresApiKey").GetBoolean());
    }

    [Fact]
    public async Task CreateWithoutReadBack_PreservesErrorCodeAndDoesNotPublish()
    {
        _configurations.Setup(r => r.CreateAsync(It.IsAny<FunctionConfiguration>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(5);
        _configurations.Setup(r => r.GetByIdAsync(5, It.IsAny<CancellationToken>())).ReturnsAsync((FunctionConfiguration)null);
        using var host = CreateHost();
        using var response = await host.Client.PostAsJsonAsync(Path, new { configurationName = "search", providerType = "exa" });
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("function_configuration_reload_failed", problem.GetProperty("code").GetString());
        Assert.Empty(_events);
    }

    private AdminEndpointTestHost CreateHost() => AdminEndpointTestHost.Create(services =>
    {
        services.ConfigureHttpJsonOptions(options => AdminJsonOptions.Configure(options.SerializerOptions));
        services.AddHttpContextAccessor();
        services.AddAdminFunctionEndpoints();
        services.AddAdminFunctionServices();
        services.AddSingleton(_configurations.Object);
        var publisher = new Mock<IEventPublisher>(MockBehavior.Strict);
        publisher.Setup(p => p.PublishFireAndForget(
                It.IsAny<FunctionConfigurationChanged>(), It.IsAny<string>(), It.IsAny<object>()))
            .Callback<FunctionConfigurationChanged, string, object>((message, _, _) => _events.Add(message));
        services.AddSingleton(publisher.Object);
    }, endpoints => FunctionConfigurationsEndpoints.MapFunctionConfigurationsEndpoints(endpoints));
}
