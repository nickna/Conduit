# Managed JIT runtime qualification

This fixture collects the .NET 11 phase2 evidence tracked in [#1766](https://github.com/nickna/Conduit/issues/1766). It keeps source, compiler/runtime, infrastructure, protocol correctness, accounting and performance attribution explicit. It changes no production settings, database schema or financial state outside its task-owned fixtures.

## Source cohorts and execution

| Cohort | Application source | Compiler/runtime | Purpose |
| --- | --- | --- | --- |
| legacy | `f68cb5fae1130bbe1ef4fc30aca7a3266094dbaa` | SDK10.0.404/.NET10.0.15 | Unchanged pre-upgrade source, including the historical Responses defect. |
| fixed | `911d7b6bbe54b4a6b77058b75ee2a86bc2d59097` | SDK10.0.404/.NET10.0.15 | Separate #1770-fixed .NET10 control. |
| candidate | Explicit reviewed full commit SHA | SDK11.0.100/.NET11.0.0 | Migration source, including its necessary compatibility/billing corrections. |

The rebuilt controls are separate from the frozen original phase0 binaries and measurements. They use a later .NET10 compiler patch with explicitly recorded identities. Comparing fixed10 with candidate11 measures the migration's combined source/compiler/framework/runtime effects; it does not isolate a pure CLR-only cause or a later optimization.

The workflow uses native `ubuntu-24.04` and `ubuntu-24.04-arm` runners. Every comparison runs both runtime variants on the **same VM within one job**. Its host-published JIT results are distinct from final Resolute-container performance and from production observations. Actual CPU/features, OS, kernel, glibc, cgroup limits, SDK/runtime, application/driver binaries and infrastructure identities are retained. Cross-architecture or cross-VM rate comparisons do not substitute for matched pairs. QEMU rates do not qualify ARM64.

## Workloads

- `main`: the23-case phase0 Gateway catalog, repeated five times for all three sources; then seven ordinary JSON/SSE/tool/Responses cases with100 separate warmups and1,000 measured requests per run for fixed/candidate. Profiles remain separate.
- `pressure`: four separately derived 10 MiB standard/enhanced SSE fast/paced controls, with **64 KiB** requested receive buffers and actual OS values recorded. The frozen C# is unchanged; `pressure-native-catalog.json` identifies the new input cohort. One request per case/run is exploratory, not a p99 population estimate. Provider write/awaited-flush spans must be observed; pacing alone does not establish upstream pressure.
- `pressure-diagnostic`: the first **original 8 KiB** fast-reader case, once per source on the same native VM, with TCP/sysctl and bounded `ss -tinm` observations. The original catalog remains unchanged. Literal observed deadline failures remain failed protocol observations; diagnostic collection never qualifies performance or finance. Unexpected errors fail collection.
- `admin-cache`: matched Admin reads and source-backed populated cache/streaming-metrics-collector microbenchmarks. Whole-process observations are labelled separately from operation timings. A list-based collector microbenchmark does not establish durable queue throughput.

Workload and pressure C# sources are copied unchanged from phase0. They retain their historical `Phase0` names and narrative fields; external source/binary bindings identify the executed cohort. The client/provider always run on the fixed .NET10 runtime. Each Gateway cohort/run gets a fresh provider with identical logical payload IDs across runtime pairs. Unique artifact IDs and provider-instance scopes are separate: equal-length different cohort words can change BPE admission estimates.

The frozen clients remain unchanged. New collections use a separately versioned `ProviderV2` on SDK 10.0.404/runtime 10.0.15 with the same wire payloads and pacing. The original provider can lose its cancellation-timestamp callback when its registration is disposed before the exception handler runs. V2 records a current observation at catch only when the public request-aborted token is actually cancelled, retaining callback/catch provenance and the raw callback timestamp. It does not backdate cancellation, accept zero evidence or remap older datasets. Identity, complete published inputs and raw V2 fields are checked separately.

The frozen client validates complete Unicode content, fragmented tool arguments, event/usage/finish/DONE/EOF contracts, uploads and cancellation boundaries. Cancellation scenarios are not counted as completed-response capacity. Known legacy Responses502s remain failed observations with missing charges; their error rates never become successful throughput. No paid provider is contacted.

The Gateway observer is an opt-in startup hook used only in the Gateway child. `ObserverV2` adds actual Server GC/configuration metadata to the frozen observer, with the same fixed hook binary used by both runtimes. It samples working set every 100 ms and reports process-wide CPU/allocation/GC windows. Separate warmups are excluded from Gateway windows. The windows include client startup/finalization waits, server background services and observer work; there is no idle subtraction or pure per-request attribution. First-content relay timestamps come from the fixed provider/client on the same kernel clock. Gateway first-event flush can precede actual content and does not prove network-wire delivery.

**Ordinary allocation comparisons remain unavailable.** The .NET 10.0.15 DATAS/Server GC counter can omit retired-heap history, even during positive windows. The analyzer preserves raw values and reports affected allocation metrics/ratios/budgets as unavailable. `allocationGateSatisfied` and `performanceAcceptanceGranted` remain false for those measurements. Use the [separately calibrated results](../../evidence/dotnet11-qualification/managed-release.md) only for their measured workloads. See [analysis details](README-analysis.md) for the upstream fix and validity policy.

## Commands and retained inputs

Run the workflow for a reviewed candidate that is an ancestor of the qualification checkout:

```powershell
gh workflow run runtime-qualification.yml --ref <qualification-branch> -f candidate_revision=<full-reviewed-commit-sha>
```

The workflow must already exist on the default branch for manual dispatch. A PR changing this fixture runs the full matrix against its captured head revision. Earlier runs used the PR base revision. Keep each run tied to its recorded candidate and harness revisions.

### Reproducing a processor-specific result

The native ARM64 runner label can select different processors. To investigate
a Neoverse-V3 result, select `target=Arm64-V3` on a focused dispatch. For
example, use `workload=mixed`, `metric=rate` and `extended=true` for twelve
rotations. The full matrix always runs on both architectures without a model
filter. Keep its results and report N2 and V3 separately.

Each targeted job checks the native machine and all model names reported by
`LC_ALL=C lscpu` before measurement. Download the processor artifact for
each block and attempt. Match the run, checkout, requested revision, block
and model against the job and its measurements. Keep rejected assignments
alongside the accepted ones.

If GitHub assigned a different processor, wait for the run to finish. Use
“Re-run failed jobs” only when every failed job has a retained mismatch
receipt and skipped measurement. Keep successful blocks from their original
attempts. Missing evidence, failed controls and numerical misses need review.
Never replace a measured block by retrying until it passes. If the requested
hosts cannot be obtained, leave that processor's decision open.

### Focused standard streaming checks

Use `workload=mixed`, `metric=rate` and `target=both` to check the expanded
traffic sequence with identical copies. In the [first Gateway tiering trial](https://github.com/nickna/Conduit/actions/runs/47531862790),
Chat JSON was faster first and slower after other traffic on both targets.
The primary metric is validated Chat JSON requests per second. Use the
original 0.95 floor. Require both identical-copy directions within 1.05 on
both control hosts before comparing, and again on each comparison host.
Report the other metrics and cases separately with their own controls.

Keep all seven expanded cases in one process per arm and repetition, with
100 warmups and 1,000 measured requests per case. Rotate the first case
one position per repetition in catalog order. This preserves the first
five orders from the broad run and adds a sixth to balance process launch
positions. Keep all six pairs, including Chat in first position. The new
stores start empty of prior traffic. Account for 46,200 calls per arm.
Do not substitute the isolated Responses or tool results for mixed traffic.

For mixed traffic, `extended=true` repeats those six histories with the
second launch cycle reversed. Use all 12 pairs per host (92,400 calls per
arm). This fits the 90-minute job limit with seven cases per process.
The first extended mixed comparison targets the provider snapshot build
on both architectures. Its initial Chat p99 controls disagreed on both,
and ARM64 also showed noise in p95 and tool CPU. Keep the original results.
Apply the same limits independently to each metric and architecture.
Do not pool two different hosts to reach 12 pairs.

For a noisy single-case timing or peak comparison, set `extended=true` on the workflow
or pass `-Extended` to the focused runner. This selects 18 fresh processes
per arm on each host. Ordinary blocks still use six. Each six-run cycle
balances launch positions and covers every permutation. Reverse the second
cycle and rotate the third three-arm cycle. Use all 18 pairs for the median.
Keep the same requests, warmups, clients and budgets. Publish the original
failed controls separately. Never pool hosts or select a favorable cycle.

The first extended comparisons target Responses p95 on both architectures
and paced startup readiness on x64. Both varied between identical copies.
Keep the 1.05 control ceiling in both directions, including for readiness.
For the candidate, keep the larger of 5% or 2 ms for p95 and the larger of
10% or 50 ms for readiness. Report all other measured outcomes. Require
both control blocks and both comparisons per architecture as usual.

To examine a short case from the broad matrix, use `metric=cpu` and
`extended=true` with one of the following workloads. Each keeps the original
catalog entry and request markers for matching run numbers. The process
starts fresh for this case, so preceding traffic from the matrix is absent.

| Workload | Original case | Requests | Warmups | Clients |
| --- | --- | ---: | ---: | ---: |
| `chat100` | `chat-json` | 100 | 20 | 4 |
| `audio1` | `audio-1MiB-c1` | 20 | 2 | 1 |
| `audio1c4` | `audio-1MiB-c4` | 20 | 2 | 4 |
| `audio8` | `audio-8MiB-c4` | 10 | 1 | 4 |
| `fast64` | `pressure-standard-fast` with the native 64 KiB receive buffer | 1 | 0 | 1 |

CPU controls govern the workflow. Replay also checks rate, sampled peak,
completion p50 and readiness independently. Only `chat100` has the 100
requests per process needed for p95. None reaches 1,000 for p99. Keep
smaller tail samples descriptive and leave unavailable first-content
values empty. Count warmups when reconciling spend at 0.00125 USD per
audio request and 0.000075 USD per chat or pressure request.

Dispatch each workload and metric separately. The default `full` matrix stays unchanged.

```powershell
gh workflow run runtime-qualification.yml --ref <branch> -f candidate_revision=<full-sha> -f workload=paced1000 -f metric=cpu
gh workflow run runtime-qualification.yml --ref <branch> -f candidate_revision=<full-sha> -f workload=burst10000 -f metric=precise
```

Use both metrics for the original paced and burst workloads. For a separate
CPU diagnostic, `burstWarm` keeps the same provider and concurrency as
`burst10000`. Each fresh host processes 320 warmups before one fixed window of
96 measured requests. Reconcile all 416. Keep the short run to show the cost
soon after restart. A longer warmup alone cannot establish steady state.

For the ARM64 short-warmup follow-up, dispatch `workload=burst48`, `target=Arm64`,
`metric=cpu`. An identical-copy comparison in the original 16-request window exceeded
1.05. Keep that failed block. Preserve the first eight warmups and measure the next
48 requests as one window so that each process contributes more completed work. Keep
the original provider, concurrency and six balanced repetitions. Settle all 56 requests
per process. Require two new independent controls and two comparison blocks, each
within 1.05 in both control directions. This window includes the original early traffic
and more subsequent traffic. It cannot separately qualify the first 16 requests.

Use `workload=slowPair`, `target=both` and `metric=cpu` to isolate the original
two-client `standard-slow` case. Each process serves one warmup and ten measured
requests. Apply the same independent controls and 1.05 CPU ceiling. Reconcile
all eleven calls. The [two-client results](../../evidence/dotnet11-qualification/slow-pair.md)
also explain how the mixed catalog changes the process history.

For `slowReader`, compare whole-process CPU per validated stream on each
architecture with the same independent controls and 1.05 ceiling. Keep the
original standard slow reader's payload and 2 ms delay per 256-byte read.
Use eight concurrent clients and 80 measured requests after 16 warmups to
increase the amount of server work in each window. Include time spent waiting
for clients. Report this workload separately from the original two-client
case and the small receive-buffer pressure tests.

For isolated expanded core cases dispatch `workload=resp` (Responses JSON)
or `workload=tool` (standard SSE tool calls) with `metric=rate`. Select
the target explicitly. Keep the matching phase-0 case with four callers,
100 warmups and 1,000 measured requests on each fresh Gateway process.
Each arm must reconcile all 6,600 requests including warmups, with exact
logs, ledger and live spend drain. These cases omit the earlier traffic
in the broad profile. Keep both observations.

Use validated requests per second as the primary metric. Require the
identical copies to agree within 1.05 both ways on two independent control
VMs before running two comparison VMs. Use six balanced repetitions per
VM. Check the same control bound again in both comparisons. The candidate
floor is 0.95 against each copy. Apply identical-copy checks separately to
each secondary metric. Require CPU at most 1.05 and sampled peak working
set at most 1.10. For completion p50/p95/p99 allow the larger of 5% or
2 ms, and for readiness the larger of 10% or 50 ms. Apply each allowance
within a pair before taking the median ratio to the bound. Preserve first
content as descriptive and leave uncalibrated process allocations open.
For each metric require all four valid comparisons within bounds to
support that case, or all four outside to call a miss repeatable. Mixed
results or failed controls stay unresolved. Retain failures and replay
the archives with the same index as the pressure cases below.

For the separate 64 KiB comparisons dispatch `workload=standard64`,
`metric=cpu`, `target=both` and `workload=enhanced64`, `metric=peak`,
`target=X64`. Use the exact paced case from `pressure-native-catalog.json`
with the pressure client. Each fresh process serves one 10,000-chunk stream,
without preceding cases or warmups. Keep the 120-second deadline, 4,096-byte
reads and 2 ms delay. Require equal observed receive buffers, complete wire
validation, spend drain and exact reconciliation of six charges per arm.
There is no fast-reader contrast inside these blocks.

Use six balanced repetitions per VM. For standard streams test process CPU
per validated stream against 1.05. For enhanced streams test sampled peak
working set against 1.10. For both, the two identical corrected controls
must agree within **1.05** in both directions on two independent control VMs
and again on each of two comparison VMs. Use median paired ratios. Call a
miss repeatable only if both comparisons against both controls exceed the
candidate limit. All four within the limit supports this case and target
only. A mixed result or failed control stays undecided. Retain every block
and grant no exception. Replay pressure archives with `replay_stream.py`
and `--index evidence/dotnet11-qualification/dotnet11-runtime-matrix.json`
from the repository root.

For the current managed Gateway and the earlier tiering experiments, start with the
[release decision](../../evidence/dotnet11-qualification/managed-release.md).
Use the index linked by each study. When a block includes a `review` object,
replay also checks the recorded per-metric ratios and limits against the
original observations. A numerical candidate pass in one block cannot
override failed identical-copy controls or a miss on another host.

For separate thread diagnostics use `metric=threads`. Dispatch `workload=paced1000`
with `target=X64` and `workload=slowReader` with `target=Arm64`. Keep the original
warmups, measured count, ordinary
process CPU metric, both directions of both controls and the 1.05 ceiling. Immediately
outside the ordinary observer window, the host reads Linux process and task CPU ticks
from `/proc`. The diagnostic checks the Gateway PID, stable task identity and monotonic
time boundaries. `outerCpuDiagnostics` retains user plus system time for the process and
its persistent tiered compilation thread and the extra wall time at each end. Offline
replay also checks the reviewed index's separate user and system deltas against the
original ticks. Inspect the outer process delta against the ordinary inner window before
interpreting the thread.
The dedicated thread can perform other work and other threads can compile code. Treat
the breakdown as diagnostic. Never subtract this CPU from the release comparison.

For exploratory Linux user CPU stacks, dispatch `workload=userSamples`, `target=both`
and leave `metric=cpu`. This runs one fresh corrected control then one candidate on each
native host. It uses the original short paced case on x64 and slow reader on ARM64.
The [diagnostic runner](../../evidence/dotnet11-qualification/jit-diagnostics/collect_samples.py)
enables managed perf maps only for its disposable Gateway child. After warmup it samples
user instruction pointers and available call chains at 0.8 ms of task CPU using
unprivileged `perf_event_open`. It rejects denied access, overflows, reported losses,
missing managed mappings, invalid responses or failed live spend drains. Leave host
permissions and kernel settings unchanged.

Only the diagnostic directory is uploaded. It contains source and binary identities,
numeric samples, sampled method or module identities, native runtime build IDs and
an aggregate receipt. Inspect `collection.json` and require `completed=true`. Raw process
maps, environments, logs and database contents stay outside the upload. Missing frames,
brief threads between polls and kernel CPU are outside the attribution. These instrumented
single pairs cannot qualify a release or replace the independent controls.

The [performance report](../../docs/operations/dotnet11-streaming-qualification.md)
defines the workloads, limits and interpretation. Each architecture gets two independent control blocks.
Both must pass before its two candidate blocks run. Retain each artifact, including failures.
For a local native Linux block use `-Profile stream-control -StreamCase paced1000 -Metric cpu`
with the same revision, architecture and fresh output arguments below. Run `stream-comparison`
only after two successful controls for that architecture, workload and metric.
The [precise allocation procedure](Allocation/README.md) requires exact reviewed Linux runtime
images and a successful native calibration on each job. The separate callback diagnostic
(`metric=allocation`) additionally requires Clang++, Git and access to the pinned runtime sources.

Inspect `stream-control.json` for the selected metric, `summary.json` for all raw per-run diagnostics
and each financial receipt for exact totals. A successful job verifies the selected controls and
collection integrity. Review both independent candidate blocks before drawing any conclusion.
Use ordinary runs for timing and calibrated precise blocks for managed allocations.
Keep the callback diagnostic separate and reject candidate windows outside its 1% cross-check.

On a native Linux host with exactly the declared SDKs, Docker and Python installed:

```powershell
./scripts/qualification/run-runtime-matrix.ps1 -CandidateRevision <full-sha> -Architecture X64 -Profile main -OutputDirectory /absolute/fresh/output
./scripts/qualification/run-runtime-matrix.ps1 -CandidateRevision <full-sha> -Architecture Arm64 -Profile pressure -OutputDirectory /absolute/fresh/output
./scripts/qualification/run-runtime-matrix.ps1 -CandidateRevision <full-sha> -Architecture Arm64 -Profile pressure-diagnostic -OutputDirectory /absolute/fresh/transport-diagnostic
./scripts/qualification/AdminCache/run-admin-cache-matrix.ps1 -CandidateRevision <full-sha> -Architecture Arm64 -OutputDirectory /absolute/fresh/admin-cache-output
```

Three to six repetitions are supported; five is the default. The cap protects the frozen provider's bounded observation inventory. Use a fresh directory for every cohort. Source archives, all published application/tool binaries, exact configuration/catalog/script copies, individual client/provider/observer reports, raw metrics, SQL/RDB snapshots and analysis are retained. Failed cohorts remain separate. Token/body sizes and wire framing remain bounded.

## Accounting and interpretation

Before every Gateway SIGTERM, a fixed .NET10 read-only `DrainProbe` waits for the exact expected request-log count, log/ledger/spend/balance equality and empty known PostgreSQL spend queues while the consumer remains alive. It runs outside the measured window and retains every poll. Response EOF, Redis-zero and exit0 alone cannot prove durable settlement: an actual legacy smoke retained two audio spends in PostgreSQL after shutdown. A restored copy settled both once across11→10→11 without changing unrelated historical holds.

Final PostgreSQL/Redis snapshots are checked with exact Decimal/rate/unit arithmetic and no financial tolerance. Explicit after-usage indeterminate holds remain part of the expected policy; tools never release or reconcile them. Before-usage estimates are checked against persisted token cohorts, rates and reservation bounds rather than billed as unseen final provider usage. Normal RequestLogs have no universal billing ID, so the financial check uses exact scoped cohorts/counts plus the declared reservation contract instead of inventing per-request joins. Cross-store snapshots are not distributed atomic transactions.

The historical control is allowed to produce only its specifically verified #1770 failure signature and missing-charge amount. It remains unqualified. Any additional legacy failure, or any fixed/candidate financial failure, fails collection. The pressure profile has no legacy Responses requests and requires ordinary financial success.

[Analysis details](README-analysis.md) document per-run medians/ranges, same-run paired budgets, histogram boundaries, meaningful tail sample sizes and exact financial expectations. Working phase0 budgets are diagnostics: throughput>=95%; response tails<=max(1.05×baseline, baseline+2ms); CPU/allocation+5%; sampled memory+10%; readiness<=max(1.10×baseline, baseline+50ms). Low-count long/pressure tails remain exploratory. A passing collection job writes `performanceAcceptanceGranted:false`; review and diagnose every breach before a release decision. It never accepts a tradeoff automatically.

Actual packaged correctness, three-service rollout/rollback, image-policy scans, Data Protection, host configuration and controlled shutdown/failure receipts are separate qualification cohorts. NativeAOT keeps its declared x64 canary scope. Production migration/promotion requires separate authorization and the existing exact-revision release process; these fixtures do not operate a production environment.
