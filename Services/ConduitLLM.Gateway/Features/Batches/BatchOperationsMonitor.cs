using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Services;
using ConduitLLM.Core.Services;
using Npgsql;
using Prometheus;
using StackExchange.Redis;

namespace ConduitLLM.Gateway.Services.Batches;

/// <summary>Fleet gauges are sampled by the elected Gateway, including while admission is disabled.</summary>
internal sealed class BatchOperationsMonitor(NpgsqlDataSource source, IConnectionMultiplexer redis,
    ILogger<BatchOperationsMonitor> logger)
    : PeriodicCollectorBackgroundService(logger, TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(5))
{
    private static readonly Gauge QueueAge = Prometheus.Metrics.CreateGauge("conduit_batch_queue_oldest_seconds",
        "Age of the oldest ready batch, or zero for an empty queue.");
    private static readonly Gauge Stalled = Prometheus.Metrics.CreateGauge("conduit_batch_stalled_polls",
        "Polling batches overdue by five minutes with no active lease.");
    private static readonly Gauge Unresolved = Prometheus.Metrics.CreateGauge("conduit_batch_unresolved_settlements",
        "Batches requiring reconciliation or still unsettled five minutes after completion.");
    private static readonly Gauge Held = Prometheus.Metrics.CreateGauge("conduit_batch_held_dollars",
        "Redis batch-only holds in dollars across distinct billing groups with unsettled jobs.");
    private static readonly Gauge Sampled = Prometheus.Metrics.CreateGauge("conduit_batch_snapshot_timestamp_seconds",
        "Unix time of the last successful batch metrics snapshot for this source.", ["source"]);

    internal sealed record Snapshot(double QueueSeconds, long StalledPolls, long UnresolvedJobs,
        Dictionary<int, bool> Groups);

    protected override async Task CollectOnceAsync(CancellationToken ct)
    {
        var snapshot = await ReadJobsAsync(source, ct);
        QueueAge.Set(snapshot.QueueSeconds);
        Stalled.Set(snapshot.StalledPolls);
        Unresolved.Set(snapshot.UnresolvedJobs);
        Sampled.WithLabels("jobs").SetToCurrentTimeUtc();

        // Publish only a complete Redis sample. A failed read leaves the last good value
        // and its timestamp intact. Rules exclude stale replicas after leader changes.
        var dollars = await BatchSpendUpdateService.ReadJobHoldsAsync(redis.GetDatabase(), snapshot.Groups, ct);
        Held.Set((double)dollars);
        Sampled.WithLabels("funds").SetToCurrentTimeUtc();
    }

    internal static async Task<Snapshot> ReadJobsAsync(NpgsqlDataSource source, CancellationToken ct)
    {
        // PostgreSQL owns scheduling time. Scheduled provider backoff and healthy leases
        // are expected even when the provider has been running the batch for many hours.
        await using var cmd = source.CreateCommand($"""
            SELECT "VirtualKeyGroupId",
                bool_or("Settlement" = {(int)BatchSettlementState.Reserved} OR "ReservedAmount" > 0),
                extract(epoch FROM statement_timestamp() - min("CreatedAt")
                    FILTER (WHERE "State" = {(int)BatchJobState.Ready}))::double precision,
                count(*) FILTER (WHERE "State" = {(int)BatchJobState.Polling}
                    AND coalesce("NextActionAt", "UpdatedAt") < statement_timestamp() - interval '5 minutes'
                    AND ("LeaseExpiresAt" IS NULL OR "LeaseExpiresAt" <= statement_timestamp())),
                count(*) FILTER (WHERE "State" = {(int)BatchJobState.NeedsReconciliation}
                    OR "Settlement" = {(int)BatchSettlementState.NeedsReconciliation}
                    OR "CompletedAt" < statement_timestamp() - interval '5 minutes')
            FROM "BatchJobs" WHERE "Settlement" <> {(int)BatchSettlementState.Settled}
            GROUP BY "VirtualKeyGroupId"
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        Dictionary<int, bool> groups = [];
        double age = 0;
        long stalled = 0, unresolved = 0;
        while (await r.ReadAsync(ct))
        {
            groups.Add(r.GetInt32(0), r.GetBoolean(1));
            if (!r.IsDBNull(2)) age = Math.Max(age, r.GetDouble(2));
            stalled += r.GetInt64(3);
            unresolved += r.GetInt64(4);
        }
        return new(age, stalled, unresolved, groups);
    }
}
