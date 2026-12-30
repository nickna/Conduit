using System.Net;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Interfaces;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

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
