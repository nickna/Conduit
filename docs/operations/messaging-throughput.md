# Messaging throughput and headroom

Wolverine listeners poll PostgreSQL queues. Watch the queue depth and delivery
rate together. A healthy-looking latency graph can hide diminishing capacity
because most messages wait for the next poll even when the queue is nearly idle.

## Estimate capacity

A listener can claim one batch per poll. Its handlers also need enough time
to finish each batch. Estimate the maximum messages per second from the
smaller of these two rates, using seconds for both durations.

```text
receive rate = batch size / poll interval
handler rate = concurrent handlers / mean handler duration
```

Check the [endpoint policy](../../Shared/ConduitLLM.Contracts/Messaging/ConduitEndpointPolicies.cs)
for `PrefetchCount` and concurrency. The [Wolverine listener](../../Shared/ConduitLLM.Messaging.Wolverine/WolverineEndpointPolicy.cs)
maps prefetch to the maximum receive batch and sets the polling interval.

For example, `spend-update-events` processes messages sequentially on one
active listener for the whole cluster. Ten messages every 250 ms yields a
theoretical 40 messages per second. A handler taking more than 25 ms on
average lowers that rate. Measure with realistic database latency. Adding
Gateway replicas leaves this listener's concurrency unchanged.

## Monitor and tune

Measure each queue's mean production handler duration under representative load,
including database and network waits. Use the [benchmark](#reproducing-the-measurements)
at that cost to set the queue's capacity and alert thresholds. For example, a
100 ms spend handler limits a single listener to about 10 messages per second
even when polling supports 40.

| Signal | Suggested action |
| --- | --- |
| Sustained delivery rate divided by measured capacity | Warn at 60% and page at 80%. |
| Pending rows in `wolverine_queues.wolverine_queue_<name>` | Page when depth exceeds ten seconds of measured capacity for five minutes. |

1. When the receive rate limits throughput, try a larger batch in the
   benchmark before changing `PrefetchCount`. Strict ordering still applies.
2. If the handler is slower, check database round trips and contention before
   increasing the batch size. Preserve spend ordering and verify balance and
   ledger behavior across keys sharing the same group.
3. A shorter polling interval adds database work even at idle. Account for
   the listeners on each host when sizing the database. Measure scans twice
   over a known interval and divide the difference by elapsed seconds.

```sql
SELECT schemaname || '.' || relname AS table, seq_scan + idx_scan AS scans
FROM pg_stat_all_tables
WHERE schemaname LIKE 'wolverine%'
ORDER BY scans DESC;
```

## Reproducing the measurements

The [transport harness](../../Tests/ConduitLLM.Benchmarks/Messaging/TransportThroughputHarness.cs)
runs a real Wolverine host with the application endpoint policies. Use a
disposable PostgreSQL server that can create the benchmark database
(`conduit_msgbench` by default). Never use the application database. The harness
publishes synthetic messages with the same queue names as the live services.
It simulates handler work with a delay. Include the measured production duration
in `--handler-cost-ms` for each queue. The zero-delay run measures only transport capacity.

```bash
# Ceiling for one queue, sweeping simulated handler cost
dotnet run -c Release --project Tests/ConduitLLM.Benchmarks -- transport-throughput \
    --queue spend --messages 600 --handler-cost-ms 0,5,15,30,60

# Latency at a fixed offered load (the only way to get a meaningful latency figure)
dotnet run -c Release --project Tests/ConduitLLM.Benchmarks -- transport-throughput \
    --queue spend --messages 400 --handler-cost-ms 15 --rate 20

# Effect of a proposed retune, before committing it to ConduitEndpointPolicies
dotnet run -c Release --project Tests/ConduitLLM.Benchmarks -- transport-throughput \
    --queue spend --messages 800 --receive-batch 50
```

Choose `spend`, `webhook`, `image`, `video` or `gateway-default` for `--queue`.
Omit `--rate` to measure maximum throughput. Set it below that limit when
measuring latency so a growing backlog won't dominate the result.
