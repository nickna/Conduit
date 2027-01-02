using System.Net;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Options;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Moq;

namespace ConduitLLM.Tests.Admin.Endpoints;

public sealed class IpFilterEndpointsFailureTests
{
    [Fact]
    public async Task IpFilter_RepositoryFailure_ReturnsServerErrorAndLogsOncePerRequest()
    {
        var service = new Mock<IAdminIpFilterService>();
        service.Setup(x => x.GetEnabledFiltersAsync())
            .ThrowsAsync(new RepositoryFailureException());
        service.Setup(x => x.GetFilterByIdAsync(1))
            .ThrowsAsync(new RepositoryFailureException());
        var logs = new IpFilterTestLogs();

        using var host = AdminEndpointTestHost.Create(services =>
        {
            services.AddHttpContextAccessor();
            services.AddSingleton(service.Object);
            services.AddSingleton<ILoggerProvider>(logs);
            services.AddScoped<IpFilterEndpoints>();
        }, endpoints => IpFilterEndpoints.MapIpFilterEndpoints(endpoints), useExceptionHandling: true);

        using var enabled = await host.Client.GetAsync("/v1/admin/ip-filters/enabled");
        using var byId = await host.Client.GetAsync("/v1/admin/ip-filters/1");

        Assert.Equal(HttpStatusCode.InternalServerError, enabled.StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, byId.StatusCode);
        Assert.Equal(2, logs.Entries.Count(e => e.Level == LogLevel.Error && e.Exception is RepositoryFailureException));
    }

    [Theory]
    [InlineData("/v1/admin/ip-filters")]
    [InlineData("/v1/admin/ip-filters/enabled")]
    [InlineData("/v1/admin/ip-filters/by-virtual-key/2")]
    [InlineData("/v1/admin/ip-filters/1")]
    public async Task IpFilter_RepositoryReadFailure_ReturnsServerErrorAndLogsOncePerRequest(string path)
    {
        var failure = new InvalidOperationException("DB error");
        var repository = new Mock<IIpFilterRepository>();
        repository.Setup(x => x.ListAsync(default)).ThrowsAsync(failure);
        repository.Setup(x => x.GetEnabledAsync(default)).ThrowsAsync(failure);
        repository.Setup(x => x.GetByVirtualKeyIdAsync(2, default)).ThrowsAsync(failure);
        repository.Setup(x => x.GetByIdAsync(1, default)).ThrowsAsync(failure);
        var logs = new IpFilterTestLogs();
        using var host = CreateHost(repository.Object, logs);

        using var response = await host.Client.GetAsync(path);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var error = Assert.Single(logs.Entries, entry => entry.Level == LogLevel.Error);
        var lookup = Assert.IsType<IpFilterLookupException>(error.Exception);
        Assert.Same(failure, lookup.InnerException);
    }

    [Fact]
    public async Task IpFilter_NoMatchingRules_ReturnsEmptyListAndNotFoundWithoutErrors()
    {
        var repository = new Mock<IIpFilterRepository>(MockBehavior.Strict);
        repository.Setup(x => x.GetEnabledAsync(default)).ReturnsAsync(Array.Empty<IpFilterEntity>());
        repository.Setup(x => x.GetByIdAsync(1, default)).ReturnsAsync((IpFilterEntity?)null);
        var logs = new IpFilterTestLogs();
        using var host = CreateHost(repository.Object, logs);

        var enabled = await AdminPaginationAssertions.ReadPageAsync(
            host.Client, "/v1/admin/ip-filters/enabled", 1, 50, 0, 0);
        using var byId = await host.Client.GetAsync("/v1/admin/ip-filters/1");

        Assert.Empty(enabled.EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, byId.StatusCode);
        Assert.DoesNotContain(logs.Entries, entry => entry.Level == LogLevel.Error);
    }

    private static AdminEndpointTestHost CreateHost(IIpFilterRepository repository, ILoggerProvider logs) =>
        AdminEndpointTestHost.Create(services =>
        {
            services.AddHttpContextAccessor();
            services.AddSingleton(repository);
            services.AddSingleton(new Mock<IGlobalSettingRepository>().Object);
            services.AddSingleton(new Mock<IOptionsMonitor<IpFilterOptions>>().Object);
            services.AddSingleton(logs);
            services.AddScoped<IAdminIpFilterService, AdminIpFilterService>();
            services.AddScoped<IpFilterEndpoints>();
        }, endpoints => IpFilterEndpoints.MapIpFilterEndpoints(endpoints), useExceptionHandling: true);

    private sealed class RepositoryFailureException : Exception
    {
        public RepositoryFailureException() : base("Repository unavailable")
        {
        }
    }
}
