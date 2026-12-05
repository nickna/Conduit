using ConduitLLM.Core.Interfaces;
using ConduitLLM.Persistence.Interfaces;

using Microsoft.Extensions.Options;

namespace ConduitLLM.Gateway.Services.Batches;

internal sealed class BatchFileCleanup(
    IServiceScopeFactory scopes, IBatchObjectStore objects, IOptions<BatchFileOptions> options,
    ILogger<BatchFileCleanup> logger, TimeProvider? clock = null) : BackgroundService
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!objects.IsConfigured) return;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(options.Value.CleanupIntervalMinutes), _clock);
        do
        {
            try
            {
                await SweepAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Batch file cleanup will retry on the next pass ({FailureType})", ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    internal async Task SweepAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IBatchRuntimeStore>();
        const int pageSize = 250;
        while (true)
        {
            var expired = await store.ListExpiredFilesAsync(pageSize, ct);
            var progress = false;
            foreach (var file in expired)
            {
                if (!await store.TryDeleteFileAsync(file.VirtualKeyId, file.Id, ct)) continue;
                progress = true;
                await DeleteAsync(file.ObjectKey, ct);
            }
            if (!progress || expired.Count < pageSize) break;
        }

        // A late metadata insert must lose to the permanent tombstone before physical deletion.
        // This also retries failed purges and handles crashes between upload and admission.
        var cutoff = _clock.GetUtcNow().UtcDateTime.AddMinutes(-options.Value.OrphanGraceMinutes);
        var candidates = new List<string>(pageSize);
        await foreach (var key in objects.ListOlderThanAsync(cutoff, ct))
        {
            candidates.Add(key);
            if (candidates.Count < pageSize) continue;
            await PurgeOrphansAsync(store, candidates, ct);
            candidates.Clear();
        }
        if (candidates.Count > 0) await PurgeOrphansAsync(store, candidates, ct);
    }

    private async Task PurgeOrphansAsync(IBatchRuntimeStore store, IReadOnlyList<string> candidates, CancellationToken ct)
    {
        foreach (var key in await store.TombstoneOrphansAsync(candidates, ct))
            await DeleteAsync(key, ct);
    }

    private async Task DeleteAsync(string key, CancellationToken ct)
    {
        try
        {
            await objects.DeleteAsync(key, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Batch object cleanup will retry deletion ({FailureType})", ex.GetType().Name);
        }
    }
}
