using System.Net;
using System.Text;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Interfaces;

using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace ConduitLLM.Tests.Admin.Endpoints;

public sealed class BatchManagementEndpointsTests : IDisposable
{
    private sealed class Actions : IAdminBatchActions
    {
        public int Calls;
        public Task<BatchCancelResult> CancelAsync(string id, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(id switch
            {
                "complete" => BatchCancelResult.Terminal, "live" => BatchCancelResult.Requested, _ => BatchCancelResult.Missing
            });
        }
        public Task<string?> FindDownloadAsync(string id, BatchFilePurpose purpose, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(id == "live" ? $"private-{purpose}" : null);
        }
    }

    private readonly Actions _actions = new();
    private readonly Mock<IBatchObjectStore> _storage = new(MockBehavior.Strict);
    private readonly AdminEndpointTestHost _host;
    public BatchManagementEndpointsTests()
    {
        _host = AdminEndpointTestHost.Create(s => { s.AddSingleton<IAdminBatchActions>(_actions); s.AddSingleton(_storage.Object); },
            e => e.MapAdminBatchEndpoints());
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("GET", "/live")]
    [InlineData("GET", "/live/files/output")]
    [InlineData("POST", "/live/cancel")]
    public async Task AnonymousRequestsNeverReachBatchServices(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), "/v1/admin/batches" + path);
        request.Headers.Add("X-Test-Anonymous", "1");
        using var response = await _host.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, _actions.Calls);
        _storage.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("live", HttpStatusCode.Accepted)]
    [InlineData("complete", HttpStatusCode.Conflict)]
    [InlineData("absent", HttpStatusCode.NotFound)]
    public async Task CancellationReturnsWorkerRequestOutcome(string id, HttpStatusCode expected)
    {
        using var response = await _host.Client.PostAsync($"/v1/admin/batches/{id}/cancel", null);
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(1, _actions.Calls);
        if (expected == HttpStatusCode.Accepted)
        {
            using var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(id, json.RootElement.GetProperty("id").GetString());
            Assert.True(json.RootElement.GetProperty("cancellationRequested").GetBoolean());
        }
    }

    [Theory]
    [InlineData("GET", "/live/files/output")]
    [InlineData("POST", "/live/cancel")]
    [InlineData("GET", "/live")]
    [InlineData("GET", "")]
    public async Task AuthenticatedNonOperatorsCannotAccessBatches(string method, string path)
    {
        using var host = AdminEndpointTestHost.Create(s =>
        {
            s.AddSingleton<IAdminBatchActions>(_actions);
            s.AddSingleton(_storage.Object);
            s.AddAuthorization(o => o.AddPolicy("MasterKeyPolicy", p => p.RequireClaim("MasterKey", "true")));
        }, e => e.MapAdminBatchEndpoints());
        using var request = new HttpRequestMessage(new HttpMethod(method), "/v1/admin/batches" + path);
        using var response = await host.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, _actions.Calls);
        _storage.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("input", "Input")]
    [InlineData("output", "Output")]
    [InlineData("error", "Error")]
    public async Task RetainedFileStreamsOnlyTheSelectedRole(string kind, string purpose)
    {
        _storage.SetupGet(s => s.IsConfigured).Returns(true);
        using var content = new MemoryStream(Encoding.UTF8.GetBytes("{\"custom_id\":\"one\"}\n"));
        _storage.Setup(s => s.OpenAsync("private-" + purpose, It.IsAny<CancellationToken>()))
            .ReturnsAsync(content);
        using var response = await _host.Client.GetAsync($"/v1/admin/batches/live/files/{kind}?fileId=foreign&virtualKeyId=2");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/octet-stream", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("{\"custom_id\":\"one\"}\n", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("absent/files/output", HttpStatusCode.NotFound)]
    [InlineData("absent/files/private-key", HttpStatusCode.BadRequest)]
    public async Task MissingAndUnknownFilesNeverReadStorage(string path, HttpStatusCode expected)
    {
        using var response = await _host.Client.GetAsync("/v1/admin/batches/" + path);
        Assert.Equal(expected, response.StatusCode);
        _storage.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task StorageFailureDoesNotDisclosePrivateObjectDetails(HttpStatusCode expected)
    {
        _storage.SetupGet(s => s.IsConfigured).Returns(true);
        IOException failure = expected == HttpStatusCode.NotFound
            ? new FileNotFoundException("private-bucket/internal-key")
            : new IOException("private-bucket/internal-key");
        _storage.Setup(s => s.OpenAsync("private-Input", It.IsAny<CancellationToken>())).ThrowsAsync(failure);
        using var response = await _host.Client.GetAsync("/v1/admin/batches/live/files/input");
        Assert.Equal(expected, response.StatusCode);
        Assert.DoesNotContain("private-bucket", await response.Content.ReadAsStringAsync());
    }

    public void Dispose() => _host.Dispose();
}
