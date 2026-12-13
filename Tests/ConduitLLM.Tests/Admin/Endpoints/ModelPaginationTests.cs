using System.Net;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Tests.TestInfrastructure;

using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

using Moq;

using static ConduitLLM.Tests.Admin.Endpoints.AdminPaginationAssertions;

namespace ConduitLLM.Tests.Admin.Endpoints;

public sealed class ModelPaginationTests
{
    private const string List = "/v1/admin/models";
    private const string Paged = List + "/paged";

    [Theory]
    [InlineData(List)]
    [InlineData(Paged)]
    public async Task FiltersBeforeCountingAndLoadsOnlyTheRequestedModels(string route)
    {
        var counter = new ModelMaterializationCounter();
        using var host = CreateHost(counter);

        var data = await ReadPageAsync(host.Client,
            route + "?search=ACME&capability=VISION&hasProviders=true&page=2&pageSize=2",
            page: 2, pageSize: 2, totalItems: 3, totalPages: 2);

        Assert.Equal(1, counter.Count);
        var model = Assert.Single(data.EnumerateArray());
        Assert.Equal("Acme C", model.GetProperty("name").GetString());
        Assert.Equal("Author", model.GetProperty("series").GetProperty("authorName").GetString());
        Assert.Equal(2, model.GetProperty("identifiers").GetArrayLength());

        var unassigned = await ReadPageAsync(host.Client, route + "?hasProviders=false",
            page: 1, pageSize: 50, totalItems: 1, totalPages: 1);
        Assert.Equal("Acme D", Assert.Single(unassigned.EnumerateArray()).GetProperty("name").GetString());
    }

    [Theory]
    [InlineData(List)]
    [InlineData(Paged)]
    public async Task PreservesDefaultsAndNormalizesPageAndSize(string route)
    {
        using var host = CreateHost();
        var all = await ReadPageAsync(host.Client, route, page: 1, pageSize: 50, totalItems: 6, totalPages: 1);
        Assert.Equal(new[] { "Acme A", "Acme B", "Acme C", "Acme D", "Acme E", "Other" },
            all.EnumerateArray().Select(model => model.GetProperty("name").GetString()));

        var first = await ReadPageAsync(host.Client, route + "?page=0&pageSize=1",
            page: 1, pageSize: 1, totalItems: 6, totalPages: 6);
        Assert.Equal("Acme A", Assert.Single(first.EnumerateArray()).GetProperty("name").GetString());
        await ReadPageAsync(host.Client, route + "?page=-1&pageSize=0",
            page: 1, pageSize: 50, totalItems: 6, totalPages: 1);
        await ReadPageAsync(host.Client, route + "?pageSize=101",
            page: 1, pageSize: 100, totalItems: 6, totalPages: 1);
    }

    [Theory]
    [InlineData(List)]
    [InlineData(Paged)]
    public async Task EmptyAndOutOfRangePagesRetainTotalsWithoutWrappingToPageOne(string route)
    {
        using var host = CreateHost();
        var empty = await ReadPageAsync(host.Client, route + "?search=missing",
            page: 1, pageSize: 50, totalItems: 0, totalPages: 0);
        Assert.Empty(empty.EnumerateArray());

        // At size four, (1073741825 - 1) * 4 wraps to zero with a 32-bit offset.
        foreach (var page in new[] { 3, 1073741825, int.MaxValue })
        {
            var data = await ReadPageAsync(host.Client, $"{route}?page={page}&pageSize=4",
                page, pageSize: 4, totalItems: 6, totalPages: 2);
            Assert.Empty(data.EnumerateArray());
        }
    }

    [Fact]
    public async Task MalformedPageValuesUseDefaultsOnlyOnTheOriginalList()
    {
        using var host = CreateHost();
        await ReadPageAsync(host.Client, List + "?page=bad&pageSize=invalid",
            page: 1, pageSize: 50, totalItems: 6, totalPages: 1);
        await ReadPageAsync(host.Client, List + "?page=2147483648&pageSize=1",
            page: 1, pageSize: 1, totalItems: 6, totalPages: 6);

        foreach (var url in new[] { Paged + "?page=bad", Paged + "?pageSize=invalid",
                     List + "?hasProviders=bad", Paged + "?hasProviders=bad" })
        {
            using var response = await host.Client.GetAsync(url);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Theory]
    [InlineData("/search?query=acme&")]
    [InlineData("/provider/models/openai?")]
    [InlineData("/provider/openai?")]
    public async Task SearchAndBothProviderRoutesKeepThePagedEnvelope(string suffix)
    {
        using var host = CreateHost();
        var data = await ReadPageAsync(host.Client, List + suffix + "page=2&pageSize=1",
            page: 2, pageSize: 1, totalItems: 5, totalPages: 5);
        Assert.Equal("Acme B", Assert.Single(data.EnumerateArray()).GetProperty("name").GetString());
    }

    private static AdminEndpointTestHost CreateHost(params IInterceptor[] interceptors)
    {
        var database = new SqliteTestDatabase(interceptors);
        database.Seed(context =>
        {
            var series = new ModelSeries { Name = "Series", Author = new ModelAuthor { Name = "Author" } };
            foreach (var name in new[] { "Acme C", "Other", "Acme B", "Acme D", "Acme A", "Acme E" })
            {
                var model = new Model { Name = name, Series = series, SupportsVision = name != "Acme E" };
                if (name != "Acme D")
                    model.Identifiers.Add(new() { Identifier = name, Provider = ProviderType.OpenAI, IsPrimary = true });
                if (name == "Acme C")
                    model.Identifiers.Add(new() { Identifier = "alternate", Provider = ProviderType.Groq });
                context.Models.Add(model);
            }

            context.SaveChanges();
        });

        return AdminEndpointTestHost.Create(services =>
        {
            services.AddHttpContextAccessor();
            services.AddSingleton(database.CreateDbContextFactory());
            services.AddSingleton(Mock.Of<IEventBus>());
            services.AddScoped<IModelRepository, ModelRepository>();
            services.AddScoped<IModelSeriesRepository, ModelSeriesRepository>();
            services.AddScoped<IProviderRepository, ProviderRepository>();
            services.AddSingleton(Mock.Of<IAdminModelProviderMappingService>());
            services.AddScoped<ModelEndpoints>();
        }, endpoints => ModelEndpoints.MapModelEndpoints(endpoints), database, validateServiceProvider: true);
    }

    private sealed class ModelMaterializationCounter : IMaterializationInterceptor
    {
        public int Count { get; private set; }

        public object InitializedInstance(MaterializationInterceptionData materializationData, object entity)
        {
            if (entity is Model)
                Count++;
            return entity;
        }
    }
}
