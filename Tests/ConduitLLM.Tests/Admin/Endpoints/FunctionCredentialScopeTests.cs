using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Functions.Entities;
using ConduitLLM.Functions.Enums;
using ConduitLLM.Functions.Interfaces;
using ConduitLLM.Functions.Security;

using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace ConduitLLM.Tests.Admin.Endpoints;

public sealed class FunctionCredentialScopeTests
{
    private const string Path = "/v1/admin/function-credentials";
    private readonly Mock<IFunctionCredentialRepository> _credentials = new(MockBehavior.Strict);
    private readonly Mock<IFunctionConfigurationRepository> _configurations = new(MockBehavior.Strict);

    [Theory]
    [InlineData("mcp", null)]
    [InlineData("mcp", 3)]
    [InlineData("tavily", 3)]
    [InlineData("custom", null)]
    public async Task Create_InvalidScopeRejectedBeforeSaving(string providerType, int? functionConfigurationId)
    {
        _configurations.Setup(r => r.GetByIdAsync(3, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FunctionConfiguration { Id = 3, ProviderType = FunctionProviderType.Exa, ConfigurationName = "search" });
        using var host = CreateHost();
        using var response = await host.Client.PostAsJsonAsync(Path, new { providerType, functionConfigurationId, apiKey = "fixture" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        _credentials.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(3)]
    public async Task Rename_ReturnsProviderAndPreservesSecretAndScope(int? configurationId)
    {
        var credential = new FunctionCredential
        {
            Id = 7, ProviderType = FunctionProviderType.Exa, FunctionConfigurationId = configurationId,
            ApiKey = "fixture", KeyName = "original"
        };
        _credentials.Setup(r => r.GetByIdAsync(7, It.IsAny<CancellationToken>())).ReturnsAsync(credential);
        _credentials.Setup(r => r.UpdateAsync(credential, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        using var host = CreateHost();
        using var content = new StringContent("""{"keyName":"changed"}""", Encoding.UTF8, "application/merge-patch+json");
        using var response = await host.Client.PatchAsync($"{Path}/7", content);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var dto = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("exa", dto.GetProperty("providerType").GetString());
        Assert.Equal("changed", dto.GetProperty("keyName").GetString());
        Assert.False(dto.TryGetProperty("apiKey", out _));
        Assert.Equal("********", dto.GetProperty("maskedApiKey").GetString());
        Assert.Equal(configurationId, credential.FunctionConfigurationId);
        Assert.Equal("fixture", credential.ApiKey);
    }

    [Fact]
    public async Task Create_OpenMcpServerAcceptsExplicitScopeWithoutSecret()
    {
        var server = new FunctionConfiguration { Id = 3, ProviderType = FunctionProviderType.Mcp,
            ConfigurationName = "weather", BaseUrl = "https://fixture.test/mcp" };
        _configurations.Setup(r => r.GetByIdAsync(3, It.IsAny<CancellationToken>())).ReturnsAsync(server);
        _credentials.Setup(r => r.CreateAsync(It.Is<FunctionCredential>(k =>
            k.FunctionConfigurationId == 3 && k.ProviderType == FunctionProviderType.Mcp && k.ApiKey == null),
            It.IsAny<CancellationToken>())).ReturnsAsync(8);
        _credentials.Setup(r => r.GetByIdAsync(8, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FunctionCredential { Id = 8, FunctionConfigurationId = 3, ProviderType = FunctionProviderType.Mcp });
        using var host = CreateHost();
        using var response = await host.Client.PostAsJsonAsync(Path, new
        {
            providerType = "mcp", functionConfigurationId = 3, keyName = "anonymous"
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var dto = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("mcp", dto.GetProperty("providerType").GetString());
        Assert.Equal(3, dto.GetProperty("functionConfigurationId").GetInt32());
        Assert.False(dto.TryGetProperty("apiKey", out _));
    }

    private AdminEndpointTestHost CreateHost() => AdminEndpointTestHost.Create(services =>
    {
        services.ConfigureHttpJsonOptions(o => AdminJsonOptions.Configure(o.SerializerOptions));
        services.AddSingleton(_credentials.Object);
        services.AddSingleton(_configurations.Object);
        var protector = new Mock<IFunctionCredentialProtector>();
        protector.Setup(p => p.Protect(It.IsAny<string>())).Returns<string>(s => s);
        services.AddSingleton(protector.Object);
        services.AddSingleton(Mock.Of<IFunctionClientFactory>());
    }, endpoints => FunctionCredentialsEndpoints.MapFunctionCredentialsEndpoints(endpoints));
}
