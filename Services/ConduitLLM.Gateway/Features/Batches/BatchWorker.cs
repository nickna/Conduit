using ConduitLLM.Persistence.Interfaces;

namespace ConduitLLM.Gateway.Services.Batches;

public sealed class BatchWorkerOptions
{
    public bool DeleteProviderFiles { get; set; } = true;
    public int ProviderRetentionHours { get; set; }
}

/// <summary>PostgreSQL is the queue. Process one bounded claim per scope and renew long transfers.</summary>
internal sealed class BatchWorker(IServiceScopeFactory scopes, IServiceProviderIsService registrations,
    ILogger<BatchWorker> logger, TimeProvider? clock = null) : BackgroundService
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly string _worker = $"gateway-{Guid.NewGuid():N}";
    private static readonly TimeSpan Duration = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!registrations.IsService(typeof(IBatchBilling))) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await RunOnceAsync(stoppingToken)) continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                logger.LogWarning("Batch worker will retry after {FailureType}", ex.GetType().Name);
            }
            await Task.Delay(TimeSpan.FromSeconds(2), _clock, stoppingToken);
        }
    }

    internal async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IBatchRuntimeStore>();
        var processor = scope.ServiceProvider.GetRequiredService<BatchJobProcessor>();
        var job = await store.TryClaimAsync(_worker, Duration, ct);
        if (job == null) return false;

        var lease = new BatchLease(job.Id, job.LeaseToken!.Value);
        using var active = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var heartbeat = RenewAsync(store, lease, active);
        try { await processor.ProcessAsync(job, lease, active.Token); }
        finally
        {
            await active.CancelAsync();
            await heartbeat;
        }
        return true;
    }

    private async Task RenewAsync(IBatchRuntimeStore store, BatchLease lease, CancellationTokenSource active)
    {
        using var timer = new PeriodicTimer(Duration / 3, _clock);
        try
        {
            while (await timer.WaitForNextTickAsync(active.Token))
                if (!await store.RenewAsync(lease, Duration, active.Token)) break;
        }
        catch (OperationCanceledException) when (active.IsCancellationRequested) { }
        finally { await active.CancelAsync(); }
    }
}
