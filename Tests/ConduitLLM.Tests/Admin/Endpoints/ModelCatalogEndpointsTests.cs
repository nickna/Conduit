using System.Net;
using System.Net.Http.Json;
using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration.ModelCatalogs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace ConduitLLM.Tests.Admin.Endpoints;

public sealed class ModelCatalogEndpointsTests : IDisposable
{
    private readonly Mock<IModelCatalogClient> _client = new();
    private readonly Mock<IModelCatalogService> _service = new();
    private readonly AdminEndpointTestHost _host;

    public ModelCatalogEndpointsTests()
    {
        _host = AdminEndpointTestHost.Create(services =>
        {
            services.AddSingleton(_client.Object);
            services.AddSingleton(_service.Object);
        }, endpoints => endpoints.MapModelCatalogEndpoints());
    }

    [Fact]
    public async Task ReadingManifestDoesNotImportAnything()
    {
        _client.Setup(x => x.GetManifestAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CatalogManifest(1, "revision", DateTimeOffset.UtcNow, []));
        var manifest = await _host.Client.GetFromJsonAsync<CatalogManifest>("/v1/admin/model-catalogs/manifest");
        Assert.Equal("revision", manifest!.CatalogVersion);
        _service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task InvalidDownloadIsAReportedFailure()
    {
        _client.Setup(x => x.GetManifestAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidDataException());
        var response = await _host.Client.GetAsync("/v1/admin/model-catalogs/manifest");
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Contains("catalog_unavailable", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task StaleApplyRequiresNewPreview()
    {
        _service.Setup(x => x.ApplyAsync(It.IsAny<CatalogApplyRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateConcurrencyException());
        var response = await _host.Client.PostAsJsonAsync("/v1/admin/model-catalogs/apply",
            new CatalogApplyRequest(["groq"], "pricing", "old", [new("groq", "q", false, true)]));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("stale_catalog_preview", await response.Content.ReadAsStringAsync());
    }

    public void Dispose() => _host.Dispose();
}
