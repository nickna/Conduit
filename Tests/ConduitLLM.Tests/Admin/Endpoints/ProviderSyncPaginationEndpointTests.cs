using System.Data.Common;
using System.Net.Http.Json;
using System.Text.Json;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Enums;
using ConduitLLM.Tests.TestInfrastructure;

using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

using Moq;

namespace ConduitLLM.Tests.Admin.Endpoints;

public sealed class ProviderSyncPaginationEndpointTests
{
    private const string Root = "/v1/admin/provider-sync-jobs";

    [Theory]
    [InlineData("runs", 3, 2)]
    [InlineData("drift", 2, 3)]
    public async Task SecondPage_IsReadOnceWithFilteredTotals_AndExtremePageOnlyCounts(
        string route, int firstId, int secondId)
    {
        var trace = new ReadTrace();
        await using var database = new SqliteTestDatabase(trace);
        database.Seed(Seed);
        using var host = CreateHost(database);
        var url = $"{Root}/{route}?pageSize=2";
        if (route == "drift")
            url += "&status=Dismissed&driftType=Pricing&providerId=1";

        var result = await host.Client.GetFromJsonAsync<JsonElement>($"{url}&page=2");
        AssertPage(result, 2);
        var data = result.GetProperty("data").EnumerateArray().ToList();
        Assert.Equal(new[] { firstId, secondId }, data.Select(row => row.GetProperty("id").GetInt32()));
        if (route == "drift")
        {
            Assert.Equal("OpenRouter", data[0].GetProperty("providerName").GetString());
            Assert.Equal("example", data[0].GetProperty("modelAlias").GetString());
        }
        Assert.Contains("COUNT(", trace.Commands[0]);
        Assert.Contains("LIMIT ", trace.Commands[1]);
        Assert.Contains(" OFFSET ", trace.Commands[1]);

        trace.Commands.Clear();
        var empty = await host.Client.GetFromJsonAsync<JsonElement>($"{url}&page={int.MaxValue}");
        AssertPage(empty, int.MaxValue);
        Assert.Empty(empty.GetProperty("data").EnumerateArray());
        Assert.Contains("COUNT(", Assert.Single(trace.Commands));
    }

    [Theory]
    [InlineData("drift", 50)]
    [InlineData("drift?pageSize=999", 200)]
    [InlineData("runs", 25)]
    [InlineData("runs?pageSize=999", 100)]
    public async Task EachRoute_PreservesItsDefaultAndMaximumSize(string path, int expectedPageSize)
    {
        await using var database = new SqliteTestDatabase();
        using var host = CreateHost(database);
        var result = await host.Client.GetFromJsonAsync<JsonElement>($"{Root}/{path}");
        Assert.Equal(expectedPageSize, result.GetProperty("pagination").GetProperty("pageSize").GetInt32());
    }

    private static void AssertPage(JsonElement result, int page)
    {
        var metadata = result.GetProperty("pagination");
        Assert.Equal(page, metadata.GetProperty("page").GetInt32());
        Assert.Equal(2, metadata.GetProperty("pageSize").GetInt32());
        Assert.Equal(5, metadata.GetProperty("totalItems").GetInt32());
        Assert.Equal(3, metadata.GetProperty("totalPages").GetInt32());
    }

    private static AdminEndpointTestHost CreateHost(SqliteTestDatabase database) =>
        AdminEndpointTestHost.Create(services =>
        {
            services.ConfigureHttpJsonOptions(options => AdminJsonOptions.Configure(options.SerializerOptions));
            services.AddSingleton(database.CreateDbContextFactory());
            services.AddSingleton(Mock.Of<IAdminModelCostService>());
            services.AddSingleton(Mock.Of<IAdminModelProviderMappingService>());
            services.AddScoped<IAdminProviderSyncService, AdminProviderSyncService>();
        }, endpoints => endpoints.MapProviderSyncEndpoints());

    private static void Seed(ConduitDbContext db)
    {
        db.Providers.Add(new Provider { Id = 1, ProviderType = ProviderType.OpenRouter, ProviderName = "OpenRouter" });
        db.ModelAuthors.Add(new ModelAuthor { Id = 1, Name = "Author" });
        db.ModelSeries.Add(new ModelSeries { Id = 1, AuthorId = 1, Name = "Series" });
        db.Models.Add(new Model { Id = 1, ModelSeriesId = 1, Name = "Model" });
        db.ModelProviderTypeAssociations.Add(new ModelProviderTypeAssociation
        {
            Id = 1, ModelId = 1, Identifier = "example/model"
        });
        db.ModelProviderMappings.Add(new ModelProviderMapping
        {
            Id = 1, ProviderId = 1, ModelProviderTypeAssociationId = 1,
            ModelAlias = "example", ProviderModelId = "example/model"
        });
        for (var id = 1; id <= 5; id++)
            db.ProviderMetadataSyncRuns.Add(new ProviderMetadataSyncRun { Id = id });

        var time = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (var id = 1; id <= 7; id++)
        {
            db.ProviderMetadataDriftItems.Add(new ProviderMetadataDriftItem
            {
                Id = id, ProviderId = 1, ModelProviderMappingId = 1, OpenRouterModelId = "example/model",
                LastDetectedAt = id == 5 ? time.AddMinutes(1) : time,
                Status = id == 6 ? DriftStatus.Pending : DriftStatus.Dismissed,
                DriftType = id == 7 ? DriftType.Capabilities : DriftType.Pricing
            });
        }
        db.SaveChanges();
    }

    private sealed class ReadTrace : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Assert.True(cancellationToken.CanBeCanceled);
            Commands.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }
}
