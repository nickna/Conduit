# Measure managed Gateway performance

Use the [runtime workflow](../../.github/workflows/runtime-qualification.yml)
to compare a reviewed `candidate_revision` with the corrected .NET 10
control. Supply the full SHA of a commit in the workflow checkout's history.
The [runner](../../scripts/qualification/run-runtime-matrix.ps1) pins both
SDKs and runtimes. A comparison includes application and dependency changes
as well as runtime changes.

## Choose a focused comparison

Use `target=both` for native Linux x64 and ARM64. For a CPU-specific result
follow the [processor check](../../scripts/qualification/README.md#reproducing-a-processor-specific-result).
The [fixture guide](../../scripts/qualification/README.md#focused-standard-streaming-checks)
defines request counts, warmups, pacing and client behavior.

| What to measure | `workload` | `metric` |
| --- | --- | --- |
| Standard SSE with provider pacing | `paced1000`, `paced48` | `cpu` |
| Unpaced 10,000-chunk streams with different warmups or measurement windows | `burst10000`, `burst48`, `burstWarm` | `cpu` |
| Two or eight slow readers | `slowPair`, `slowReader` | `cpu` |
| Short chat, audio uploads and standard 64 KiB transfers | `chat100`, `audio1`, `audio1c4`, `audio8`, `fast64`, `standard64` | `cpu` |
| Enhanced streaming with a 64 KiB receive buffer | `enhanced64` | `peak` |
| Responses JSON, streamed tools or a rotating seven-case sequence | `resp`, `tool`, `mixed` | `rate` |

For `mixed`, compare validated Chat JSON requests per second and evaluate
the other cases separately. Keep the process alive across the seven cases
so earlier traffic can affect later requests. Report fresh-process runs
separately. The fixture uses a synthetic loopback provider. Verify real
network and load conditions in [staging](dotnet11-managed-qualification.md#staging-checks-for-the-managed-candidate).

## Decision rule

1. In each [control block](../../.github/workflows/stream-qualification.yml),
   verify that copies A and B have identical published Gateway and migrator
   files before and after measurement. Use fresh processes and providers,
   isolated PostgreSQL databases and Redis indexes, identical requests,
   separate warmups and default GC. Include background work and client startup
   in the server window. Validate wire responses, drain queues while the
   hosts run and reconcile SQL and Redis totals.
2. Use six paired repetitions per host, alternating AB and BA. For each
   metric, both median paired ratios A/B and B/A must be at most **1.05**
   in each of two independent control blocks. A failed control leaves that
   metric undecided on that target. Retain the attempt.
3. In two further blocks, include the candidate and run all six orderings.
   Recheck both control directions. Apply the [managed limits](dotnet11-managed-qualification.md#qualifying-an-ef-core-11-build)
   within pairs. A repeatable regression misses the limit against **both**
   control copies for the same metric and workload in **both** comparison
   blocks with valid controls. A single miss is inconclusive.
4. Record validated throughput, first content and completion times, CPU per
   validated request and sampled peak memory. Keep run-level quantiles,
   architecture and processor model separate. Recheck disagreements on
   deployment hardware. Retain every outcome with the [release evidence](../../evidence/dotnet11-qualification/managed-release.md).

For noisy timing or peak results, document why a longer run is needed before
setting `extended=true`. Keep the same four blocks and per-process requests.
Use every pair for each host's median, 18 for a single case or 12 for `mixed`.
Do not pool hosts or cherry-pick cycles. Allocation blocks use six pairs.

## Independent managed allocation measurement

Run `metric=precise` separately on calibrated standard streaming workloads.
The raw .NET 10 Server GC counter can omit allocations from retired heaps.
Retain the raw samples and exclude them from acceptance ratios.
Follow the [allocation procedure](../../scripts/qualification/Allocation/README.md#precise-process-samples)
for exact runtime and symbol identities, retired-heap corrections and
the limits of the read-only diagnostic.

Require independent calibration on every job. Demonstrate the omission,
check corrected totals against the allocating threads and reject unstable
brackets. Use the public precise process counter unchanged on .NET 11.
Reconcile all service activity as in timing runs.

### Secondary callback diagnostic

`metric=allocation` loads the same [allocation profiler](../../scripts/qualification/Allocation/README.md#callback-diagnostic)
into Gateway for each arm. Require successful object size lookups, exact
warmup checks against the allocating thread, Server GC, positive deltas
and agreement within 1% of the .NET 11 precise counter in every candidate
window. The ordinary allocation limit still applies.

The profiler counts observed managed objects, including observer and
background work. It changes scheduling. Exclude these runs from CPU,
latency, throughput and memory comparisons. They cannot establish Admin
allocations or repair historical counters.
