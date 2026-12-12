using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Enums;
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
        _mockGroupRepository.Setup(repo => repo.ExistsAsync(7, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _mockVirtualKeyRepository.Setup(repo => repo.GetByVirtualKeyGroupIdPaginatedAsync(
                7, 3, 2, It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<VirtualKey> { key }, 5));
        using var host = CreateMembershipHost();

        var members = await host.Client.GetFromJsonAsync<JsonElement>("/v1/admin/virtual-key-groups/7/keys?page=3&pageSize=2");
        var filtered = await host.Client.GetFromJsonAsync<JsonElement>("/v1/admin/virtual-keys?virtualKeyGroupId=7&page=3&pageSize=2");

        Assert.True(JsonElement.DeepEquals(filtered, members));
        var pagination = members.GetProperty("pagination");
        Assert.Equal(3, pagination.GetProperty("page").GetInt32());
        Assert.Equal(2, pagination.GetProperty("pageSize").GetInt32());
        Assert.Equal(5, pagination.GetProperty("totalItems").GetInt32());
        Assert.Equal(3, pagination.GetProperty("totalPages").GetInt32());
        _mockVirtualKeyRepository.Verify(repo => repo.GetByVirtualKeyGroupIdPaginatedAsync(
            7, 3, 2, It.IsAny<CancellationToken>()), Times.Exactly(2));
        _mockVirtualKeyRepository.VerifyNoOtherCalls();
        _mockGroupRepository.Verify(repo => repo.GetByIdWithKeysAsync(It.IsAny<int>()), Times.Never);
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
        _mockGroupRepository.Setup(repo => repo.ExistsAsync(7, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _mockGroupRepository.Setup(repo => repo.ExistsAsync(8, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _mockVirtualKeyRepository.Setup(repo => repo.GetByVirtualKeyGroupIdPaginatedAsync(
                It.IsAny<int>(), 1, 50, It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<VirtualKey>(), 0));
        using var host = CreateMembershipHost();

        var empty = await host.Client.GetFromJsonAsync<JsonElement>("/v1/admin/virtual-key-groups/7/keys");
        Assert.Empty(empty.GetProperty("data").EnumerateArray());
        Assert.Equal(0, empty.GetProperty("pagination").GetProperty("totalItems").GetInt32());

        using var missing = await host.Client.GetAsync("/v1/admin/virtual-key-groups/8/keys");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var filtered = await host.Client.GetFromJsonAsync<JsonElement>("/v1/admin/virtual-keys?virtualKeyGroupId=8");
        Assert.True(JsonElement.DeepEquals(empty, filtered));
        _mockVirtualKeyRepository.Verify(repo => repo.GetByVirtualKeyGroupIdPaginatedAsync(
            8, 1, 50, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GroupTransactions_OrdersTiesAndReturnsEmptyMaximumPageWithFilteredTotal()
    {
        var group = new VirtualKeyGroup { Id = 7, GroupName = "Reports" };
        var timestamp = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        VirtualKeyGroupTransaction Transaction(long id, int groupId, bool deleted = false) => new()
        {
            Id = id, VirtualKeyGroupId = groupId, IsDeleted = deleted, CreatedAt = timestamp,
            TransactionType = TransactionType.Debit, ReferenceType = ReferenceType.Manual, Amount = 1m
        };

        _database.Seed(db =>
        {
            db.VirtualKeyGroups.AddRange(group, new VirtualKeyGroup { Id = 8, GroupName = "Other" });
            db.VirtualKeyGroupTransactions.AddRange(
                Transaction(1, 7), Transaction(2, 7), Transaction(3, 7, deleted: true), Transaction(4, 8));
            db.SaveChanges();
        });
        _mockGroupRepository.Setup(repo => repo.GetByIdAsync(7, It.Is<CancellationToken>(ct => ct.CanBeCanceled)))
            .ReturnsAsync(group);
        using var host = CreateMembershipHost();
        const string path = "/v1/admin/virtual-key-groups/7/transactions";

        var first = await host.Client.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal(new[] { 2L, 1L },
            first.GetProperty("data").EnumerateArray().Select(t => t.GetProperty("id").GetInt64()));
        Assert.Equal(50, first.GetProperty("pagination").GetProperty("pageSize").GetInt32());

        var last = await host.Client.GetFromJsonAsync<JsonElement>($"{path}?page={int.MaxValue}&pageSize=100");
        Assert.Empty(last.GetProperty("data").EnumerateArray());
        var pagination = last.GetProperty("pagination");
        Assert.Equal(int.MaxValue, pagination.GetProperty("page").GetInt32());
        Assert.Equal(100, pagination.GetProperty("pageSize").GetInt32());
        Assert.Equal(2, pagination.GetProperty("totalItems").GetInt32());
        Assert.Equal(1, pagination.GetProperty("totalPages").GetInt32());
    }

    [Theory]
    [InlineData("", 1, 50)]
    [InlineData("?page=bad&pageSize=0", 1, 50)]
    [InlineData("?page=2&pageSize=125", 2, 100)]
    [InlineData("?page=2147483647&pageSize=100", int.MaxValue, 100)]
    public async Task VirtualKeys_UnfilteredList_RequestsOneNormalizedPage(string query, int page, int pageSize)
    {
        _mockVirtualKeyRepository.Setup(repo => repo.GetPaginatedAsync(page, pageSize, It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<VirtualKey>(), 0));
        using var host = CreateMembershipHost();

        var result = await host.Client.GetFromJsonAsync<JsonElement>("/v1/admin/virtual-keys" + query);

        Assert.Empty(result.GetProperty("data").EnumerateArray());
        var pagination = result.GetProperty("pagination");
        Assert.Equal(page, pagination.GetProperty("page").GetInt32());
        Assert.Equal(pageSize, pagination.GetProperty("pageSize").GetInt32());
        _mockVirtualKeyRepository.Verify(repo => repo.GetPaginatedAsync(
            page, pageSize, It.IsAny<CancellationToken>()), Times.Once);
        _mockVirtualKeyRepository.VerifyNoOtherCalls();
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
