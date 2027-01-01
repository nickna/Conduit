using System.Net;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Admin.Services;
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
        var logs = new CapturingLoggerProvider();

        using var host = AdminEndpointTestHost.Create(services =>
        {
            services.AddHttpContextAccessor();
            services.AddSingleton(service.Object);
            services.AddSingleton<ILoggerProvider>(logs);
            services.AddScoped<IpFilterEndpoints>();
        }, endpoints => IpFilterEndpoints.MapIpFilterEndpoints(endpoints), useExceptionHandling: true);

        var enabled = await host.Client.GetAsync("/v1/admin/ip-filters/enabled");
        var byId = await host.Client.GetAsync("/v1/admin/ip-filters/1");

        Assert.Equal(HttpStatusCode.InternalServerError, enabled.StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, byId.StatusCode);
        Assert.Equal(2, logs.Entries.Count(e => e.Level == LogLevel.Error && e.Exception is RepositoryFailureException));
    }

    [Fact]
    public async Task IpFilter_RepositoryReadFailure_ReturnsServerErrorAndLogsOncePerRequest()
    {
        var repository = new Mock<IIpFilterRepository>();
        repository.Setup(x => x.GetEnabledAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("DB error"));
        repository.Setup(x => x.GetByIdAsync(1, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("DB error"));
        var logs = new CapturingLoggerProvider();

        using var host = AdminEndpointTestHost.Create(services =>
        {
            services.AddHttpContextAccessor();
            services.AddSingleton(repository.Object);
            services.AddSingleton(new Mock<IGlobalSettingRepository>().Object);
            services.AddSingleton(new Mock<IOptionsMonitor<IpFilterOptions>>().Object);
            services.AddSingleton<ILoggerProvider>(logs);
            services.AddScoped<IAdminIpFilterService, AdminIpFilterService>();
            services.AddScoped<IpFilterEndpoints>();
        }, endpoints => IpFilterEndpoints.MapIpFilterEndpoints(endpoints), useExceptionHandling: true);

        var enabled = await host.Client.GetAsync("/v1/admin/ip-filters/enabled");
        var enabledErrors = logs.Entries.Count(e => e.Level == LogLevel.Error);
        var byId = await host.Client.GetAsync("/v1/admin/ip-filters/1");
        var byIdErrors = logs.Entries.Count(e => e.Level == LogLevel.Error) - enabledErrors;

        Assert.Equal(HttpStatusCode.InternalServerError, enabled.StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, byId.StatusCode);
        Assert.Equal(1, enabledErrors);
        Assert.Equal(1, byIdErrors);
        Assert.All(
            logs.Entries.Where(e => e.Level == LogLevel.Error),
            e => Assert.IsType<IpFilterLookupException>(e.Exception));
    }

    private sealed class RepositoryFailureException : Exception
    {
        public RepositoryFailureException() : base("Repository unavailable")
        {
        }
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public List<(LogLevel Level, Exception? Exception)> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(this);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger : ILogger
        {
            private readonly CapturingLoggerProvider _provider;

            public CapturingLogger(CapturingLoggerProvider provider)
            {
                _provider = provider;
            }

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                _provider.Entries.Add((logLevel, exception));
            }
        }
    }
}
