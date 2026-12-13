using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Enums;
using ConduitLLM.Tests.Helpers;
using ConduitLLM.Tests.TestInfrastructure;

using Microsoft.Extensions.DependencyInjection;

using Moq;

using static ConduitLLM.Tests.Admin.Endpoints.AdminPaginationAssertions;

namespace ConduitLLM.Tests.Admin.Endpoints;

public sealed class ProviderSyncPaginationTests
{
    private const string Drift = "/v1/admin/provider-sync-jobs/drift";
    private const string Runs = "/v1/admin/provider-sync-jobs/runs";

    [Fact]
    public async Task Drift_CountsOnlyItemsMatchingAllFiltersBeforeTakingThePage()
    {
        using var host = CreateHost(out var providerId);
        var filtered = $"{Drift}?status=dismissed&driftType=pricing&providerId={providerId}";
        var data = await ReadPageAsync(host.Client, filtered + "&page=2&pageSize=2",
            page: 2, pageSize: 2, totalItems: 3, totalPages: 2);

        var item = Assert.Single(data.EnumerateArray());
        Assert.Equal(3, item.GetProperty("id").GetInt32());
        Assert.Equal("Dismissed", item.GetProperty("status").GetString());
        Assert.Equal("Pricing", item.GetProperty("driftType").GetString());
        Assert.Equal(providerId, item.GetProperty("providerId").GetInt32());
        Assert.Equal("primary", item.GetProperty("modelAlias").GetString());

        var empty = await ReadPageAsync(host.Client, Drift + "?status=applied",
            page: 1, pageSize: 50, totalItems: 0, totalPages: 0);
        Assert.Empty(empty.EnumerateArray());
    }

    [Fact]
    public async Task Runs_PagesNewestFirstAndRetainsTheFullCount()
    {
        using var host = CreateHost(out _);
        var data = await ReadPageAsync(host.Client, Runs + "?page=2&pageSize=2",
            page: 2, pageSize: 2, totalItems: 3, totalPages: 2);
        Assert.Equal(1, Assert.Single(data.EnumerateArray()).GetProperty("id").GetInt32());
    }

    [Theory]
    [InlineData(Drift, 50, 200, 1)]
    [InlineData(Runs, 25, 100, 3)]
    public async Task PreservesDefaultsAndLimitsAndDoesNotWrapLargeOffsets(
        string route, int defaultSize, int maxSize, int count)
    {
        using var host = CreateHost(out _);
        var first = await ReadPageAsync(host.Client, route, 1, defaultSize, count, 1);
        Assert.Equal(count, first.GetArrayLength());
        if (route == Drift)
            Assert.Equal("Pending", Assert.Single(first.EnumerateArray()).GetProperty("status").GetString());

        await ReadPageAsync(host.Client, route + "?page=-1&pageSize=0", 1, defaultSize, count, 1);
        await ReadPageAsync(host.Client, route + "?pageSize=999", 1, maxSize, count, 1);

        // A 32-bit offset would wrap to zero and then to a negative number.
        foreach (var page in new[] { 1_073_741_825, int.MaxValue })
        {
            var beyond = await ReadPageAsync(host.Client, $"{route}?page={page}&pageSize=4", page, 4, count, 1);
            Assert.Empty(beyond.EnumerateArray());
        }
    }

    private static AdminEndpointTestHost CreateHost(out int providerId)
    {
        var database = new SqliteTestDatabase();
        using var db = database.CreateContext();
        var seed = ModelMappingTestData.Seed(db);
        providerId = seed.OpenAiProviderId;
        ModelProviderMapping Mapping(int id, string alias) => new()
        {
            ModelAlias = alias, ProviderId = id, ProviderModelId = ModelMappingSeed.OpenAiModelId,
            ModelProviderTypeAssociationId = seed.OpenAiAssociationId
        };
        var primary = Mapping(providerId, "primary");
        var secondary = Mapping(seed.SecondOpenAiProviderId, "secondary");
        static ProviderMetadataDriftItem Item(int id, ModelProviderMapping mapping,
            DriftType type = DriftType.Pricing, DriftStatus status = DriftStatus.Dismissed) => new()
        {
            Id = id, Mapping = mapping, ProviderId = mapping.ProviderId, OpenRouterModelId = mapping.ProviderModelId,
            DriftType = type, Status = status,
            // Tied detection times exercise the ascending ID tie-breaker across the page boundary.
            FirstDetectedAt = DateTime.UnixEpoch, LastDetectedAt = DateTime.UnixEpoch
        };
        db.ProviderMetadataDriftItems.AddRange(
            Item(1, primary), Item(2, primary), Item(3, primary),
            Item(4, primary, status: DriftStatus.Pending),
            Item(5, primary, DriftType.Capabilities),
            Item(6, secondary));
        db.ProviderMetadataSyncRuns.AddRange(Enumerable.Range(1, 3).Select(id => new ProviderMetadataSyncRun { Id = id }));
        db.SaveChanges();

        return AdminEndpointTestHost.Create(services =>
        {
            services.AddSingleton(database.CreateDbContextFactory());
            services.AddSingleton(Mock.Of<IAdminModelCostService>());
            services.AddSingleton(Mock.Of<IAdminModelProviderMappingService>());
            services.AddScoped<IAdminProviderSyncService, AdminProviderSyncService>();
        }, endpoints => endpoints.MapProviderSyncEndpoints(), database);
    }
}
