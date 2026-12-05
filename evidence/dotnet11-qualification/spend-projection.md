# Why Gateway spend reads fetch two columns

The [native comparison](https://github.com/nickna/Conduit/actions/runs/47501517590)
found lower Responses JSON throughput on both targets at `e430f455b`.
The [wider matrix](dotnet11-runtime-matrix.md) retains the release measurements.
In all six local orders, reading just group membership and balance improved throughput,
CPU per call and median completion against the unchanged .NET 11 build. Native checks
remain necessary on each target. This experiment grants no performance exception.

## Where the time went

For each `measure/*-responses-json.stdout.log` in the four comparison jobs,
use `measured.requests`. Subtract `requestStartTicks` from the synthetic provider's
`requestAcceptedTicks`, then separately from `validatedEndTicks`. Divide by
`stopwatchFrequency`. Average each interval across the 1,000 requests, subtract
the matched .NET 10 mean, then take the median of six differences separately for
each reference. The processes shared a monotonic clock on each VM.

| Increase in mean elapsed time | x64 | ARM64 |
| --- | ---: | ---: |
| Client start to provider acceptance | 1.26–1.64 ms | 1.54–2.19 ms |
| Client start to completed validation | 1.58–2.19 ms | 1.98–2.84 ms |

The provider's own acceptance-to-last-flush difference was below 0.004 ms in
absolute value throughout. Much of the delay preceded provider acceptance.
This interval includes transport, queueing, authentication and spend admission.

In a separate local pair, the [unprivileged sampler](jit-diagnostics/sample.py)
recorded 12,856 user CPU samples on corrected .NET 10 and 12,504 on the original
.NET 11 candidate, with zero reported ring losses. Among samples outside the
dedicated tiered compilation thread, the nearest mapped Conduit method was
`EfVirtualKeyRuntimeStore.GetByIdAsync` in 2,596/11,737 and 2,333/11,829
respectively. This identifies expensive shared work. A sampled ancestor can
include EF, driver and runtime work below it. The sampled pair itself ran at
217.44 and 215.70 requests/s. It cannot explain the native difference by itself.

## What changed

[The EF adapter](../../Shared/ConduitLLM.Configuration/Repositories/EfVirtualKeyRuntimeStore.cs)
now implements the existing optional spend snapshot interface. Its only production
callers are the group and balance helpers in
[BatchSpendUpdateService](../../Shared/ConduitLLM.Configuration/Services/BatchSpendUpdateService.cs).
They previously materialized a full key and group for those two fields. Each read
still creates a context and queries the current membership and exact decimal
balance in one joined statement. Nothing caches the answer. Authentication,
full-record callers, writes and the existing typed Npgsql path are unchanged.

[Parity tests](../../Tests/ConduitLLM.IntegrationTests/Tests/VirtualKeyRuntimePersistenceParityTests.SpendProjection.cs)
compare the narrow and full answers for missing keys, missing groups, reassignment,
changed balances and disabled or expired keys. They check the selected columns,
cancellation and subsequent connection reuse. The EF checks also exercise nullable
metadata, transaction visibility before and after rollback or commit, and retry
after PostgreSQL reports a serialization failure. In the isolated lab,
`dotnet test Tests/ConduitLLM.IntegrationTests -c Release --filter FullyQualifiedName~VirtualKeyRuntimePersistenceParityTests`
passed 11/11 on PostgreSQL 16.15 and 11/11 on 17.11.

An earlier local trial compiled the full EF lookup per model. Across six pairs it
improved throughput in three and lost in three, with a median paired ratio of 1.036.
The two-column trial then reached 194.50 and 199.84 requests/s in two reversed
orders, versus 161.25 and 163.03 for the unchanged rebuild. Other local work ran
during these exploratory trials. One earlier .NET 10 timing run lost its drain
receipt when the scratch shell script changed during execution. It was excluded
and repeated. A separate receipt check collided with a busy fixture port before
measurement and succeeded after the port was released.

## Repeating the local comparison

Use an isolated Linux workstation. This run used Ubuntu 26.04 on WSL2 x64,
kernel 6.18.58.1 and a Core i7-14700T. Pin Gateway, provider, client and launcher
to CPUs 8–11. The PostgreSQL 16.15 and Redis 7.4.2 containers use Docker's normal
scheduling. Keep ordinary GC and tiering settings. Use fresh processes and fresh
loopback databases for every arm.

1. Use the x64 comparison 1 archive from the linked native run. Verify the
   published files against `source-bindings.json`. A is the corrected .NET 10
   Gateway at `911d7b6bb` (SDK 10.0.404, runtime 10.0.15). For B and C, start
   with copies of the archive's .NET 11 candidate (SDK 11.0.100, runtime 11.0.0).
2. In separate copies of `e430f455b`, build
   `Shared/ConduitLLM.Configuration/ConduitLLM.Configuration.csproj` in Release.
   Leave B unchanged. For C take only the EF adapter change in `bd5ae502a`.
   Replace the configuration DLL in each .NET 11 directory with its corresponding
   local build. This keeps the rebuild common to B and C.
3. In a temporary copy of the [local runner](jit-diagnostics/run.sh), point
   `repo` at this checkout. Allow the catalog argument in plain mode with one
   window. Select B or C by pointing the candidate Gateway path at its directory.
   Run with the archive's `work` directory, `fixed` or `candidate`, `1 plain`,
   a fresh output directory and `measure/catalog.source.json`. The measured client
   case ID here ended in `-measure1`. The `resp` catalog uses four concurrent
   clients, 100 warmups and 1,000 measured calls. For the separate profile use
   sample mode on the original published binaries.
4. Count validated calls per elapsed client second. Compute Gateway CPU ms/call
   from the process user and system tick differences bracketing the measured
   client, divided by clock frequency and call count, then multiplied by 1,000.
   Include client launch in this CPU window. For latency use the median client
   time to validated completion. Compare within each order before taking medians.
5. Before stopping each database, check the live drain, all 1,100 client billing
   IDs against Redis settlements of 7,500 units each, zero holds or pending spend,
   and exact log cost, ledger debit and spend of 0.08250000 with balance 99.91750000.
   These local checks cover this fixture. Retain the broader reconciliation and
   independent identical-copy controls in native qualification.

## Local results

The six orders test each ordering once on one machine. No sampler ran in these windows.

Each cell lists **A, B, C** in that order. CPU is Gateway process time.

| Execution order | Requests/s | CPU ms/call | Completion p50 ms |
| --- | --- | --- | --- |
| ABC | 207.58, 204.41, 234.17 | 12.20, 12.88, 10.37 | 17.14, 17.33, 15.14 |
| CBA | 228.81, 226.13, 242.57 | 10.89, 10.96, 10.14 | 16.05, 16.69, 14.81 |
| BCA | 243.70, 216.51, 239.72 | 10.05, 11.54, 10.28 | 14.74, 17.08, 14.86 |
| ACB | 233.21, 203.47, 231.98 | 11.10, 12.93, 11.18 | 15.55, 17.90, 15.44 |
| CAB | 245.49, 216.34, 233.29 | 10.19, 11.94, 10.53 | 15.01, 16.91, 15.50 |
| BAC | 217.71, 229.75, 231.31 | 11.98, 11.01, 10.74 | 16.70, 15.78, 15.43 |

| Median of six paired ratios | Requests/s | CPU ms/call | Completion p50 |
| --- | ---: | ---: | ---: |
| B/A | 0.9366 | 1.1020 | 1.0834 |
| C/B | 1.0928 | 0.8864 | 0.8804 |
| C/A | 1.0274 | 0.9692 | 0.9583 |

Against B, C completed a median **20.08 more requests/s** and used **1.34 fewer
CPU ms/call**. Completion p50 fell by **2.04 ms**. The paired mean delay before
provider acceptance fell by a median 1.13 ms. All 19,800 billing IDs across the
18 fresh databases passed the settlement checks above.

Against A, C ran faster in three orders and slower in three. This one workstation
had no independent identical-copy blocks. Use these results to choose a change
for native measurement. They cannot establish production capacity or ARM64 behavior.
