using System.Diagnostics.Tracing;

using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

[assembly: HostingStartup(typeof(HostProbe.HostingStartup))]

namespace HostProbe;

// Mounted only in isolated Docker tests. No application assembly references this probe.
public sealed class HostingStartup : IHostingStartup
{
    public void Configure(IWebHostBuilder builder) =>
        builder.ConfigureServices(services => services.AddHostedService<Worker>());
}

internal sealed class Worker(
    IConfiguration configuration,
    IOptions<HostOptions> options,
    IHostApplicationLifetime lifetime) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var key = Environment.GetEnvironmentVariable("PROBE_OPTION")!;
        lifetime.ApplicationStopped.Register(() => Console.WriteLine("host-probe stopped"));
        lifetime.ApplicationStarted.Register(() =>
            Console.WriteLine($"host-probe started {key}={configuration[key]} shutdown={options.Value.ShutdownTimeout.TotalSeconds}"));

        const string marker = "/tmp/managed-qualification-fault";
        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(100, stoppingToken);
            if (!File.Exists(marker))
                continue;

            File.Delete(marker);
            // The harness requests /metrics before touching the marker. Observe
            // the resulting subscriptions without adding a tracing listener.
            var sources = EventSource.GetSources();
            var counters = sources.Any(s => s.Name == "System.Runtime" && s.IsEnabled());
            var profiler = sources.Any(s =>
                s.Name == "System.Runtime.CompilerServices.AsyncProfilerEventSource" && s.IsEnabled());
            Console.WriteLine($"host-probe scrape runtime={counters} profiler={profiler}");
            throw new InvalidOperationException("Intentional managed qualification worker failure");
        }
    }
}
