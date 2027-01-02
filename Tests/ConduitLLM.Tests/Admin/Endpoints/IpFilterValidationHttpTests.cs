using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Core.Events;
using ConduitLLM.Tests.TestInfrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Moq;

namespace ConduitLLM.Tests.Admin.Endpoints;

public sealed class IpFilterValidationHttpTests : IDisposable
{
    private const string Path = "/v1/admin/ip-filters";
    private const string UnsupportedMessage = "Filter type must be exactly 'whitelist' or 'blacklist'";
    private const string Marker = "SYNTH-DESCRIPTION-MARKER-7c1e";
    private readonly SqliteTestDatabase _database = new();
    private readonly Mock<IEventBus> _events = new();
    private readonly IpFilterTestLogs _logs = new();
    private readonly AdminEndpointTestHost _host;

    public IpFilterValidationHttpTests()
    {
        _host = AdminEndpointTestHost.Create(services =>
        {
            services.AddHttpContextAccessor();
            services.ConfigureHttpJsonOptions(options => AdminJsonOptions.Configure(options.SerializerOptions));
            services.AddSingleton(_database.CreateDbContextFactory());
            services.AddScoped<IIpFilterRepository, IpFilterRepository>();
            services.AddSingleton(Mock.Of<IGlobalSettingRepository>());
            services.AddSingleton(_events.Object);
            services.AddSingleton<ILoggerProvider>(_logs);
            services.AddScoped<IAdminIpFilterService, AdminIpFilterService>();
            services.AddScoped<IpFilterEndpoints>();
        }, endpoints => IpFilterEndpoints.MapIpFilterEndpoints(endpoints),
            useExceptionHandling: true, enableRequestBuffering: true);
    }

    public void Dispose()
    {
        _host.Dispose();
        _database.Dispose();
    }

    [Theory]
    [InlineData("Blacklist", "192.0.2.1", UnsupportedMessage)]
    // Invalid CIDR reaches the exception middleware, which can re-read the buffered description.
    [InlineData("blacklist", "invalid-cidr", "The requested operation is not valid")]
    public async Task Create_InvalidRule_RejectsBeforeSavingAndKeepsDescriptionPrivate(
        string filterType, string ipAddressOrCidr, string expectedDetail)
    {
        using var response = await _host.Client.PostAsJsonAsync(Path,
            new { filterType, ipAddressOrCidr, name = "test", description = Marker });

        await AssertValidationProblemAsync(response, expectedDetail);
        await using var db = _database.CreateContext();
        Assert.False(await db.IpFilters.AnyAsync());
    }

    [Theory]
    [InlineData("allow")]
    [InlineData(null)]
    public async Task ConditionalPatch_UnsupportedFilterType_PreservesRuleAndKeepsDescriptionPrivate(
        string? filterType)
    {
        await using var db = _database.CreateContext();
        var original = new IpFilterEntity { FilterType = "blacklist", IpAddressOrCidr = "192.0.2.1" };
        db.IpFilters.Add(original);
        await db.SaveChangesAsync();

        using var response = await PatchAsync(original.Id, filterType);

        await AssertValidationProblemAsync(response, UnsupportedMessage);
        var stored = await db.IpFilters.AsNoTracking().SingleAsync();
        Assert.Equal(original.FilterType, stored.FilterType);
        Assert.Equal(original.Description, stored.Description);
        Assert.Equal(original.UpdatedAt, stored.UpdatedAt);
    }

    [Fact]
    public async Task ConditionalPatch_MissingRule_KeepsBufferedDescriptionOutOfLogs()
    {
        using var response = await PatchAsync(42, "blacklist");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain(Marker, await response.Content.ReadAsStringAsync());
        _events.VerifyNoOtherCalls();
        Assert.DoesNotContain(Marker, _logs.Text);
        Assert.DoesNotContain("RequestBody", _logs.Text);
    }

    [Fact]
    public async Task CreateAndConditionalPatch_LowercaseTypes_PersistAndPublishEachChange()
    {
        using var created = await _host.Client.PostAsJsonAsync(Path,
            new { filterType = "blacklist", ipAddressOrCidr = "192.0.2.1", name = "test" });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        await using var db = _database.CreateContext();
        var original = await db.IpFilters.AsNoTracking().SingleAsync();
        Assert.Equal("blacklist", original.FilterType);
        _events.Verify(bus => bus.PublishAsync(It.Is<IpFilterChanged>(e =>
            e.FilterId == original.Id && e.ChangeType == "Created" && e.FilterType == "blacklist"), default), Times.Once);

        using var updated = await PatchAsync(original.Id, "whitelist");

        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.NotNull(updated.Headers.ETag);
        var stored = await db.IpFilters.AsNoTracking().SingleAsync();
        Assert.Equal("whitelist", stored.FilterType);
        Assert.Equal(Marker, stored.Description);
        _events.Verify(bus => bus.PublishAsync(It.Is<IpFilterChanged>(e =>
            e.FilterId == original.Id && e.ChangeType == "Updated" && e.FilterType == "whitelist"), default), Times.Once);
        _events.VerifyNoOtherCalls();
        var captured = _logs.Text;
        Assert.Contains($"POST {Path} completed successfully", captured);
        Assert.Contains($"PATCH {Path}/{original.Id} completed successfully", captured);
        Assert.DoesNotContain(Marker, captured);
    }

    private async Task<HttpResponseMessage> PatchAsync(int id, string? filterType)
    {
        using var request = new HttpRequestMessage(HttpMethod.Patch, $"{Path}/{id}")
        {
            Content = JsonContent.Create(new { filterType, description = Marker },
                new MediaTypeHeaderValue("application/merge-patch+json"))
        };
        request.Headers.IfMatch.Add(EntityTagHeaderValue.Any);
        return await _host.Client.SendAsync(request);
    }

    private async Task AssertValidationProblemAsync(HttpResponseMessage response, string expectedDetail)
    {
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(body);
        Assert.Equal(expectedDetail, json.RootElement.GetProperty("detail").GetString());
        if (expectedDetail == UnsupportedMessage)
        {
            Assert.Equal("validation_error", json.RootElement.GetProperty("code").GetString());
        }
        Assert.DoesNotContain(Marker, body);

        _events.VerifyNoOtherCalls();
        var captured = _logs.Text;
        Assert.NotEmpty(captured);
        Assert.DoesNotContain(Marker, captured);
        Assert.DoesNotContain("completed successfully", captured);
        Assert.DoesNotContain("RequestBody", captured);
    }
}
