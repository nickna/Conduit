# Diagnose a growing Wolverine queue

Check delivery rate alongside pending work. A low latency percentile alone
can hide a queue that is close to its polling limit. Start with the affected
[endpoint policy](../../Shared/ConduitLLM.Contracts/Messaging/ConduitEndpointPolicies.cs)
and its [PostgreSQL listener](../../Shared/ConduitLLM.Messaging.Wolverine/WolverineEndpointPolicy.cs).

## Estimate capacity

The listener polls every 250 ms. `PrefetchCount` sets the receive batch,
defaulting to 50 when omitted. Estimate messages per second with the smaller
of these rates, using seconds for both durations.

```text
receive rate = batch size / poll interval
handler rate = concurrent handlers / mean handler duration
```

`spend-update-events` uses one sequential listener across the cluster.
A batch of ten gives a theoretical 40 messages per second. With an average
100 ms handler, processing limits it to about ten per second. Adding Gateway
replicas leaves that queue's concurrency unchanged.

## Monitor and tune

Use measured capacity under representative load. Starting alert thresholds
are 60% sustained utilization for a warning and 80% for a page. Investigate
when pending work exceeds ten seconds of capacity for five minutes.
Adjust for the queue's latency requirements.

1. **Slow handlers.** Measure database and network waits and lock contention.
   Preserve spend ordering. Verify balances and ledger entries across keys
   in the same group before changing any billing policy.
2. **Full receive batches.** Try a larger batch in an isolated benchmark
   before changing `PrefetchCount`. Regenerate the [handler adapters](wolverine-static-code-generation.md)
   when the policy changes.
3. **High idle database load.** Shorter polling intervals add work on every
   listening host. Compare two samples of this read-only query over a known
   interval. Divide each scan count increase by elapsed seconds. These are
   table accesses and can include other queries.

```sql
SELECT schemaname, relname, seq_scan + COALESCE(idx_scan, 0) AS scans
FROM pg_stat_all_tables
WHERE schemaname LIKE 'wolverine%'
ORDER BY scans DESC;
```

## Reproducing the measurements

The [transport harness](../../Tests/ConduitLLM.Benchmarks/Messaging/TransportThroughputHarness.cs)
publishes synthetic events using live queue names. **Use a disposable
PostgreSQL server with no application listeners.** It defaults to localhost
port 5432, connects to `postgres` and creates or reuses `conduit_msgbench`.
Verify that target first. See [harness options](../../Tests/ConduitLLM.Benchmarks/Messaging/HarnessSupport.cs)
for `--database` and `--admin-connection`. Keep credentials out of command history.

Run from the repository root. Use `spend`, `webhook`, `image`, `video` or
`gateway-default`. The harness simulates work with a delay. Include the
measured handler cost for the target queue.

```bash
# Measure saturation at several handler costs. Zero measures transport alone.
dotnet run -c Release --project Tests/ConduitLLM.Benchmarks -- transport-throughput \
    --queue spend --messages 600 --handler-cost-ms 0,5,15,30,60

# Choose an offered rate below measured capacity for latency measurements.
dotnet run -c Release --project Tests/ConduitLLM.Benchmarks -- transport-throughput \
    --queue spend --messages 400 --handler-cost-ms 15 --rate 20

# Compare with the same workload at a larger receive batch.
dotnet run -c Release --project Tests/ConduitLLM.Benchmarks -- transport-throughput \
    --queue spend --messages 600 --handler-cost-ms 0,5,15,30,60 --receive-batch 50
```

Omit `--rate` to measure saturation. The `--receive-batch` override applies
to tuned queues. `gateway-default` uses its own fixed listener configuration.
