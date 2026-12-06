# Managed .NET 11 performance qualification

This procedure supplements the [original qualification](dotnet11-managed-qualification.md)
for [#1766](https://github.com/nickna/Conduit/issues/1766). The
[fixture instructions](../../scripts/qualification/README.md#focused-standard-streaming-checks)
show how to reproduce the focused runs. See the [current decision by target](../../evidence/dotnet11-qualification/managed-release.md)
and the [earlier stream results](../../evidence/dotnet11-qualification/dotnet11-streaming-results.md).

## Decision rule

The comparison uses the Responses-corrected .NET 10 control `911d7b6b` with SDK 10.0.404
and runtime 10.0.15. The candidate uses SDK 11.0.100 and runtime 11.0.0. This measures the
combined application, dependency, compiler and runtime changes. The historical legacy failures
and unresolved holds remain in the original report.

For standard streaming, select Gateway CPU per validated stream (`cpu`).
Measure managed bytes in a separate instrumented block (`precise`) on the
calibrated workloads. The [workflow](../../.github/workflows/runtime-qualification.yml)
requires `peak` for `enhanced64` and `rate` for `resp`, `tool` and `mixed`.
Use `cpu` for the short catalog checks. Apply
[#1783](https://github.com/nickna/Conduit/issues/1783) independently to each
workload, metric and architecture.

1. Publish the corrected control once per block. Verify matching source and every published
   Gateway and migrator file in copies A and B. Check the inventories again after measurement.
2. By default use six paired repetitions with fresh processes and providers. Alternate AB and BA. Each arm
   has its own isolated PostgreSQL database and Redis index. Use identical logical requests,
   separate warmups, default GC, full wire validation, live queue drains and exact SQL/Redis
   reconciliation. Include background work and client startup in the server window.
3. In each of two independent native blocks require **both** median paired ratios A/B and B/A
   to be at most **1.05**. A failed control invalidates that metric on that target. Keep the result
   and investigate repeatability before changing the procedure.
4. In each of two further blocks include the candidate and run all six orderings once. Check
   both control directions again. A regression is repeatable when the candidate
   misses the [applicable limit](dotnet11-managed-qualification.md#qualifying-an-ef-core-11-build)
   against **both** copies for the same workload and metric in **both** blocks with valid
   controls. CPU and bytes have a 1.05 ceiling, peak memory a 1.10 ceiling and rate a
   0.95 floor. Apply the latency allowances within each pair. A single miss is
   inconclusive. No workflow accepts a release tradeoff.

For noisy single-case CPU, peak memory or throughput blocks, record the reason for a
longer test before dispatching with `extended=true`. Each host runs three
balanced cycles with fresh processes. Use all 18 pairs for each median.
Keep both dedicated control blocks and both comparison blocks, the same
request counts per process, and every original outcome. Never pool hosts
or select the fastest cycle. The same rule applies to secondary measures
such as readiness and completion time. A failed control invalidates that
metric independently. Calibrated allocation runs still use six pairs.

Use `workload=mixed` and `metric=rate` for the expanded traffic sequence.
Each process runs seven cases in rotating order. In extended mode the
second six-pair cycle repeats the same workload histories in reverse
launch order. Use all 12 pairs per host. This keeps the job under the
repository's 90-minute cap on the reference runners. The primary comparison
is Chat JSON throughput. Apply the 0.95 floor against both references and
the same 1.05 ceiling in both control directions. Check each additional
metric separately. Record the CPU model even when all jobs share an
architecture. A disagreement between models needs a check on deployment
hardware.

| Standard SSE workload | Provider | Per process | Purpose |
| --- | --- | --- | --- |
| Paced | 1,000 chunks of 32 characters, requested 2 ms gap | 8 warmups, 12 measured, concurrency 4 | Concurrent stream with provider delay |
| Burst | 10,000 chunks of 32 characters, no delay | 8 warmups, 16 measured, concurrency 4 | Stress the path implicated by the earlier long-stream CPU result |
| Extended paced | Same pacing and payload shape as paced | 32 warmups, 48 measured, concurrency 4 | Reduce the influence of startup work on short CPU windows |
| Longer burst window | Same unpaced 10,000 chunks | 8 warmups, 48 measured, concurrency 4 | Include the same early traffic with more measured work when short controls vary |
| Extended burst | Same unpaced 10,000 chunks | 320 warmups, 96 measured, concurrency 4 | Check sensitivity to time spent warming the JIT |
| Two slow readers (`slowPair`) | 1,000 chunks of 256 characters, client waits 2 ms per 256-byte read | 1 warmup, 10 measured, concurrency 2 | Isolate the original slow case on a fresh process |
| Slow reader | 1,000 chunks of 256 characters, client waits 2 ms per 256-byte read | 16 warmups, 80 measured, concurrency 8 | Exercise client pacing in a longer CPU window |

All use loopback HTTP and a deterministic synthetic provider. The burst repeats the original
chunk count and payload size at higher concurrency. These tests do not model a specific production
network, real token cadence or a saturated deployment. Report observed validated completions
per second, median first content and completion, process CPU and sampled working set. With
at most 96 measured requests per process, p95 and p99 remain exploratory. Keep run-level
quantiles and paired ratios separate across hosts.

Use `paced48`, `burst48` or `burstWarm` for the longer runs. Record actual warmup duration from
each separate client's measured interval. A fixed warmup count cannot establish that tiered
compilation has finished. Report both short and extended results. A long-lived process may
amortize startup costs that recur after restarts or scale-out.

## Independent managed allocation measurement

The [runtime counter defect](https://github.com/dotnet/runtime/pull/131069) can omit allocations
from retired Server GC heaps on .NET 10. A positive process delta is insufficient evidence.
The ordinary analyzer keeps those raw values and excludes them from ratios.

Use `metric=precise` in separate allocation runs. The
[allocation procedure](../../scripts/qualification/Allocation/README.md) records exact runtime
and debug identities, the unsupported read-only diagnostic and its limits. On the pinned
.NET 10 image, add the inactive heap totals at each endpoint while preserving the runtime's
unused-context adjustment. Reject unstable brackets. Require an independent native calibration
on every job that demonstrates the raw omission and checks the restored total against the
allocating threads. On .NET 11 use the public precise process counter unchanged. Reconcile
all service activity as in ordinary blocks. The original raw evidence remains unchanged.

### Secondary callback diagnostic

The alternative `metric=allocation` builds a small native profiler against the pinned
[.NET 10.0.15 profiling interfaces](https://github.com/dotnet/runtime/tree/a3788b71495457354b64ca8040b6ded5ff6ca4f9/src/tests/profiler/native).
Only Gateway loads it. Each synchronous
[object allocation callback](https://learn.microsoft.com/en-us/dotnet/framework/unmanaged-api/profiling/icorprofilercallback-objectallocated-method)
adds the [object size](https://learn.microsoft.com/en-us/dotnet/framework/unmanaged-api/profiling/icorprofilerinfo4-getobjectsize2-method)
rounded to eight-byte alignment to a monotonic process total. Retirement of a GC heap cannot
subtract an earlier callback. The same binary observes each arm within a block.

Each process warms the probe, then requires exact agreement with the allocating thread's own
counter for variable-length arrays and strings, including large and pinned arrays. A size lookup
error invalidates the capture. Require positive deltas, actual Server GC and agreement within
1% of the reliable .NET 11 precise process delta in **every** candidate window. That cross-check
allows for adjacent reads while other threads allocate. It does not relax the 5% comparison.
The metric covers observed managed heap objects during the server window, including background
and observer work. It excludes native memory, stack storage and unused allocation contexts.
The profiler changes allocation paths and scheduling. Its CPU, latency and throughput are
unsuitable for ordinary performance comparisons. This evidence applies only to the measured
workloads and cannot repair historical counters or establish allocations for Admin.
