using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Tests.Admin.Endpoints;

using Microsoft.Extensions.DependencyInjection;

using Moq;

namespace ConduitLLM.Tests.Admin.Services;

public partial class AdminVirtualKeyServiceTests
{
    [Theory]
    [InlineData("""{"chat-large":{"rpm":7,"tpm":900}}""", true)]
    [InlineData(null, false)]
    [InlineData("{broken", false)]
    public async Task GroupMembership_ReturnsSameKeyAsFilteredList(string? overrides, bool hasOverrides)
    {
        var key = new VirtualKey
        {
            Id = 11, KeyName = "reports", VirtualKeyGroupId = 7, KeyHash = "abcdef0123456789",
            Metadata = """{"team":"analytics"}""", AllowedFunctionConfigurationIds = "3,1",
            RateLimitRpm = 30, ModelRateLimits = overrides
        };
        _mockGroupRepository.Setup(repo => repo.GetByIdWithKeysAsync(7))
            .ReturnsAsync(new VirtualKeyGroup { Id = 7, VirtualKeys = [key] });
        _mockVirtualKeyRepository.Setup(repo => repo.GetByVirtualKeyGroupIdPaginatedAsync(
                7, It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<VirtualKey> { key }, 1));
        using var host = CreateMembershipHost();

        var members = await host.Client.GetFromJsonAsync<JsonElement>("/v1/admin/virtual-key-groups/7/keys");
        var filtered = await host.Client.GetFromJsonAsync<JsonElement>("/v1/admin/virtual-keys?virtualKeyGroupId=7");

        Assert.True(JsonElement.DeepEquals(filtered, members));
        var member = Assert.Single(members.GetProperty("data").EnumerateArray());
        Assert.Equal(11, member.GetProperty("id").GetInt32());
        Assert.Equal("analytics", member.GetProperty("metadata").GetProperty("team").GetString());
        Assert.Equal("condt_abcdef...", member.GetProperty("keyPrefix").GetString());
        Assert.False(member.TryGetProperty("keyHash", out _));
        Assert.False(member.TryGetProperty("resourceETag", out _));
        var limits = member.GetProperty("modelRateLimits");
        if (hasOverrides)
        {
            var model = limits.GetProperty("chat-large");
            Assert.Equal(7, model.GetProperty("rpm").GetInt32());
            Assert.Equal(900, model.GetProperty("tpm").GetInt32());
        }
        else
        {
            Assert.Equal(JsonValueKind.Null, limits.ValueKind);
        }
    }

    [Fact]
    public async Task GroupMembership_DistinguishesEmptyAndMissingGroups()
    {
        _mockGroupRepository.Setup(repo => repo.GetByIdWithKeysAsync(7))
            .ReturnsAsync(new VirtualKeyGroup { Id = 7 });
        _mockGroupRepository.Setup(repo => repo.GetByIdWithKeysAsync(8))
            .ReturnsAsync((VirtualKeyGroup?)null);
        using var host = CreateMembershipHost();

        var empty = await host.Client.GetFromJsonAsync<JsonElement>("/v1/admin/virtual-key-groups/7/keys");
        Assert.Empty(empty.GetProperty("data").EnumerateArray());
        Assert.Equal(0, empty.GetProperty("pagination").GetProperty("totalItems").GetInt32());

        using var missing = await host.Client.GetAsync("/v1/admin/virtual-key-groups/8/keys");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    private AdminEndpointTestHost CreateMembershipHost() => AdminEndpointTestHost.Create(services =>
    {
        services.AddHttpContextAccessor();
        services.AddSingleton<IAdminVirtualKeyService>(_service);
        services.AddSingleton(_mockVirtualKeyRepository.Object);
        services.AddSingleton(_mockGroupRepository.Object);
        services.AddSingleton(Mock.Of<IRefundService>());
        services.AddScoped<IConfigurationDbContext>(_ => _database.CreateContext());
        services.AddScoped<VirtualKeysEndpoints>();
        services.AddScoped<VirtualKeyGroupsEndpoints>();
        services.ConfigureHttpJsonOptions(options => AdminJsonOptions.Configure(options.SerializerOptions));
    }, endpoints =>
    {
        VirtualKeysEndpoints.MapVirtualKeysEndpoints(endpoints);
        VirtualKeyGroupsEndpoints.MapVirtualKeyGroupsEndpoints(endpoints);
    });
}
