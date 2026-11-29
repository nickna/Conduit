# .NET 11 phase 3: streaming and spend experiments

Tracking: [phase 3](https://github.com/nickna/Conduit/issues/1767),
[epic](https://github.com/nickna/Conduit/issues/1763).
The [phase-2 qualification](dotnet11-managed-qualification.md) gates remain open.
PR #1772 merged at `b1d49922b8dfdc6719c6d46d123f2eb5a265dcca`; this is the
before source for the historical experiments. The current Gateway PR comparison
uses the current base commit, including the dependency changes in that commit.
Both arms use SDK 11.0.100/runtime 11.0.0,
native Linux hardware and the same default GC policy. Historical qualification
sources and datasets are unchanged.

## Implementation and scope

| Experiment | Change and compatibility boundary | Disposition |
| --- | --- | --- |
| Enhanced metrics | Replace retained timestamp/interval lists with first/last/count aggregates. Adjacent intervals telescope to `(last - first) / (count - 1)`. The Gateway reads first-token state directly. Preserve the historical distinction between timestamp count and reported token count, including a late `RecordFirstToken`. | Implemented in #1778; focused behavior and allocation-scale checks pass. Native evidence/adoption status is tracked in #1767. |
| SSE content framing | Serialize the payload with the existing generated metadata, then encode the JSON directly into the private UTF-8 frame between the `data: ` prefix and two LF bytes. This removes one string allocation per event. | The revised writer passed all three isolated x64 SSE cases against both the PR base and the previous writer. [Native comparison](https://github.com/nickna/Conduit/actions/runs/46126955503) |
| Groq metadata | Lazily create immutable generated metadata once for the stable client policy. The prototype kept the public options-taking converter independent. | Deferred to #1782. The mixed-variant benchmark showed a repeatable x64 slowdown in the public-options control, even after its method body was restored. Isolated fresh-process evidence is needed before adopting the private cache. |
| General provider parsing | Benchmark controls characterize DOM/string/typed alternatives. Existing virtual transform/mapping hooks, malformed-frame exceptions and multiline handling make a generic replacement a compatibility change. | Defer to #1779 until those behaviors are specified and qualified. Micro controls alone do not prove compatibility. |
| BodyWriter / flush coalescing | The UTF-8 candidate keeps the existing `Body.WriteAsync` followed by `Body.FlushAsync` for each event. Complete serialization before writing protects the wire from converter failure. | Defer to #1780; no benchmark establishes a gain or an acceptable latency/backpressure policy for that alternative. |
| Spend receive batch | Measure 10/25/50/100 with concurrency one, strict ordering and 250 ms polling. Distinguish handler entry, handler completion and independently observed SQL settlement. | Production policy remains batch 10 pending measured results and a separate adoption decision. No partitioning, handler concurrency or transport change. |

Standard streams skip metrics collector construction and per-chunk metrics
calls. Content chunks without usage go directly to the writer, and standard
chunks with both choices and usage keep the projection that excludes usage.
Groq measurements are provider-specific;
the generic provider stub in the Gateway matrix does not measure Groq's metadata
optimization. Micro warmups exclude cold metadata initialization and cannot
establish first-request improvement.

The writer compatibility tests preserve content/DONE LF framing and named-event platform newlines,
serializer/encoder policy, cancellation checks, per-event flush completion,
error dialects, counters and DONE idempotence. Each call owns its frame through
the asynchronous write. This ownership check does not promise ordering for
concurrent calls on an HTTP response. No reusable mutable writer buffer is shared.
The earlier prototype in `483f50eec` serialized to a temporary byte array before copying into the frame. It exceeded the standard-slow CPU budget on x64 and ARM64. [Prototype results](https://github.com/nickna/Conduit/issues/1781)

## Reproduction and evidence

The `Phase 3 streaming performance` workflow runs `main`, `pressure` and
`micro-queue` on native Linux x64 and ARM64. The x64 matrix also runs
`isolated-standard` for 100-, 1,000-, and 10,000-chunk standard SSE. Each
main job runs the full mixed and expanded core profiles on one VM, with six
balanced orders of the baseline, its byte-identical copy, and the candidate.
Each arm has its own seeded SQL/Redis state and fresh Gateway processes.
The driver hashes the published Gateway and migrator files in both control
arms to verify equality. The mixed jobs have a 180-minute deadline, the isolated SSE job has 150 minutes,
and the other jobs have 90 minutes. All jobs use read-only repository permissions. The workflow uploads evidence before checking budgets.

The gate evaluates the identical-binary comparison in both directions. A
control breach makes the evidence inconclusive, and the job prints all
observed candidate breaches alongside it. With controls within budget, the
candidate must meet the existing budgets against both baseline copies.

The mixed x64 suite put the standard workloads at different positions across
repetitions. In the byte-identical control, the baseline's 10,000-chunk CPU
varied from 167 to 874 ms per validated response. The
[isolated native experiment](https://github.com/nickna/Conduit/actions/runs/45554344845)
gave each workload its own fixture and each arm a fresh Gateway process per
repetition. Six orders balance the before, identical-binary, and candidate
arms across positions on the same runner. Candidate CPU ratios were 0.986,
0.988 and 0.944. The identical-binary ratios were 0.978, 0.976 and 1.045.
The [raw evidence](https://github.com/nickna/Conduit/actions/runs/45554344845/artifacts/14997461747)
includes the historical comparison's exact candidate and baseline revisions.

The isolated job measures 600, 480 and 240 requests per arm for the 100-,
1,000- and 10,000-chunk cases in each of twelve repetitions. The respective
warmup counts are 80, 80 and 12. The second six repetitions mirror the first
six arm orders. The frozen workload,
payload and concurrency are preserved. The same bidirectional control check
applies to every evaluated metric. All three arms must pass strict protocol
validation and financial reconciliation.

To reproduce the 1,000-chunk identical-binary control on native amd64 Linux,
use the full baseline SHA for both revisions. The harness checks relative
paths, sizes and SHA-256 hashes for all three Gateway and migrator publications
before starting the workload.

```powershell
./scripts/performance/phase3/run-paired-gateway.ps1 `
  -BaselineRevision $baseline -CandidateRevision $baseline -SameRevisionControl `
  -Architecture X64 -IsolatedStandardChunks 1000 -Runs 12 -CalibrateControl `
  -OutputDirectory ./artifacts/standard-1000-identical
./scripts/performance/phase3/check-gateway-budgets.ps1 `
  -Profile isolated-standard -IsolatedStandardChunks 1000 -CalibrateControl `
  -EvidenceDirectory ./artifacts/standard-1000-identical
```

The identical-binary check scores all six ordered pairs. Once it passes,
repeat the run with the PR SHA for `-CandidateRevision`, omit
`-SameRevisionControl` and use a fresh output directory. Apply the same
budget check to that directory. The PR run scores the baseline and its copy
in both directions and the candidate against each reference.

For a full mixed-suite calibration, run the following on native Linux with
the baseline commit's full SHA in `$baseline`. Select `X64` or `Arm64` to
match the host.

```powershell
$control = @{
  Profile = 'main'
  InterleavedControl = $true
  CalibrateControl = $true
  SameRevisionControl = $true
}
./scripts/performance/phase3/run-paired-gateway.ps1 @control `
  -BaselineRevision $baseline -CandidateRevision $baseline -Architecture X64 `
  -Runs 6 -IsolateProviderUploadStorage -OutputDirectory ./artifacts/mixed-control
./scripts/performance/phase3/check-gateway-budgets.ps1 @control `
  -EvidenceDirectory ./artifacts/mixed-control
```

For pressure, set `Profile` to `pressure`, use `-Runs 12`, omit
`-IsolateProviderUploadStorage`, and select a fresh output directory.
Both profiles verify the three publications and replay all six ordered
comparisons under the ordinary budgets. To qualify the actual PR, remove
`SameRevisionControl` from both invocations, supply the PR SHA for
`-CandidateRevision`, and collect into another fresh directory.

Phase 3 waits for the Gateway's active streams gauge to reach zero before
capturing each workload's starting and ending metrics snapshots. A client
can finish observing a cancellation while the Gateway is still finalizing
accounting and recording its terminal metrics. Both
[ARM64 control attempts](https://github.com/nickna/Conduit/actions/runs/45559660323)
caught one active warmup at the starting scrape and then counted 11 events
for a 10-stream sample. The wait stays outside the CPU measurement window.
The capture retains the first busy scrape for review, and the strict
histogram count validation still applies.

For Gateway qualification, run from a full checkout containing the candidate:

```powershell
./scripts/performance/phase3/run-paired-gateway.ps1 `
  -CandidateRevision <full-candidate-SHA> -BaselineRevision <full-base-SHA> `
  -Architecture X64 `
  -Profile main -Runs 6 -InterleavedControl -CalibrateControl -OutputDirectory <fresh-directory>
```

Repeat on matching native ARM64 hardware. Both native pressure jobs run
`-Profile pressure -Runs 12 -InterleavedControl -CalibrateControl`.
Each repetition measures the original four pressure cases against both
baseline copies. Pass `-CalibrateControl` to the budget checker for the
calibrated profiles and `-InterleavedControl` for pressure. The versioned provider, client, observer, capture and
reconciliation tools remain source-bound. Both sources must pass protocol and
financial checks. Main derives its catalog from the unchanged phase-0 fixture,
retaining all case options and increasing sample counts and warmups for
ordinary cases. It also runs seven ordinary protocol cases with 1,000 measured
requests and 100 warmups per run. Low-count long-stream and pressure tails
remain exploratory distributions.

For compatibility with the unchanged capture guards, the isolated databases,
resource labels and cohort IDs retain the `phase2` namespace. Here `fixed`
means the .NET 11 baseline, `legacy` names its byte-identical control copy,
and `candidate` is the proposed change. Unique resource ownership, source
revisions, canonical archive hashes, actual workspace tool hashes and published
input hashes are recorded. The naming does not turn these into .NET 10 cohorts.

Gateway evidence includes per-run CPU, allocation, throughput, first flush,
p50/p95/p99, failures, observed queues/drains and exact monetary reconciliation.
Recorded spend conservation and known-charge checks must pass. Legitimately
indeterminate cancellation holds remain disclosed; a snapshot is not a fabricated
atomic SQL/Redis transaction. Financial proof is distinct from performance proof.

The existing working budgets remain diagnostic: throughput >=95% of baseline;
latency <=`max(1.05 * baseline, baseline + 2 ms)`; CPU/allocation <=105%; sampled
memory <=110%. Check every workload and individual repetition, without pooling
requests or silently accepting budget breaches. Unlike the older .NET 10 ServerGC
control, both .NET 11 arms can supply valid precise process allocation windows.
Those windows include background/runtime/observer work and are not per-request
traces or instantaneous peaks.

`run-paired-micros.ps1` archives both exact production sources and overlays the
same candidate benchmark-only measurement subtree on each. Raw archives remain
untouched. It records the overlay, commands, toolchain, published files and actual
loaded assembly hashes, then runs five fresh-process pairs in alternating order.
The five samples inside each process are not five independent process pairs.
Collector, writer and provider results have separate scopes. In-memory writer
throughput is not network throughput; short CPU measurements can be below the
process-counter resolution.

`run-owned-queue.ps1` uses a uniquely labelled, loopback-only PostgreSQL 16.15
fixture pinned by digest. It enters only that container's network namespace to
apply 0/2/10 ms synthetic PostgreSQL egress delay, verifies traffic through the
qdisc, and retains actual SQL round-trip samples. The driver publishes into fresh
owned databases, waits within the warmup deadline for its read-only observation
relations, reverses batch order between repetitions and validates raw JSON types,
exact event/envelope IDs, sequence, completion, settlement and empty final queues.
Missing relations alone are polled; SQL/authentication and later sampling failures
remain errors. Handler delays are simulated work, not database latency. SQL-observed
settlement latency is an upper bound at the sampling cadence.

These synthetic handlers do not debit the application ledger, exercise Redis
depletion notifications or prove durable application follow-on publication.
Existing real financial suites and Gateway closure must remain green before any
production batch change. The fixture is not a production topology or a forecast.

## Same-runner mixed comparisons

The [full native run](https://github.com/nickna/Conduit/actions/runs/45746928196)
measured 414 primary and 126 core workload windows per architecture across
the three arms. All evaluated candidate metrics stayed within budget against
the designated baseline. The identical-binary comparison crossed three
primary thresholds on x64 and seven on ARM64 when evaluated in both
directions. Both core controls stayed within budget.

The [x64 fixed-order follow-up](https://github.com/nickna/Conduit/actions/runs/45755838964)
used larger samples for selected workloads. It cleared the first x64 control
breaches, and four other primary control comparisons exceeded budgets.
Cancellation-after-usage CPU increased against both baselines (1.129x and
1.127x), and 8 MiB audio at concurrency four had lower throughput against
both (0.907x and 0.930x). These observations warrant reproduction under
matched mixed-workload history. Both experiments retained protocol,
financial, source, and binary evidence.

## ARM64 pressure control

The [three-arm pressure repeat](https://github.com/nickna/Conduit/actions/runs/45776029990)
retained all four pressure cases, used six balanced orders and passed all
working budgets against both references. Paced standard SSE CPU ratios were
0.977 against the baseline and 1.006 against its byte-identical copy. The
baseline-to-copy ratio was 1.006. The earlier five-pair comparison measured
1.052 against the baseline. All 72 workload windows validated, and the
financial invariants passed for every arm.

## Control repeatability

Calibrated jobs put the Gateway and its observer on one CPU set and the
workload client, provider, PostgreSQL, and Redis on another. CPU sets are
derived from the current runner's allowed CPUs with hardware thread siblings
kept together. Each artifact records the layout and verifies the observed
Gateway and provider affinity before starting the workload. The resulting
CPU allocation is part of the benchmark environment.

In the calibrated mixed jobs, the simulated provider buffers multipart uploads
in a private directory on Linux tmpfs. Gateway multipart files use the normal
runner storage. Each cohort records the effective `ASPNETCORE_TEMP` of both
processes before measurement. In opposite-order runs on two x64 hosts, the
shared disk produced 1 MiB concurrent-upload p95 overages of 7.59% and 10.72%
against the baseline copy. Moving the provider files to tmpfs eliminated its
disk writes and brought the candidate within budget against both references
on both hosts. Some identical-binary comparisons still missed their budgets.
[Mixed upload storage crossover](https://github.com/nickna/Conduit/actions/runs/46141838587)

Main keeps the same endpoints, payloads, concurrency, and workload rotation.
It uses longer windows for Responses JSON, ordinary 100-, 1,000-, and
10,000-chunk SSE, and audio, where earlier controls varied across runs. Each
cancellation case measures 110 requests after one warmup in the same Gateway
process. The earlier ten-request post-usage window lasted about ten seconds. The
expanded x64 windows included three or four Gateway heartbeats and retained CPU
spent compiling during the early requests. The post-usage CPU comparison met its
budget against both baseline copies on x64 and ARM64. [Native mixed replay](https://github.com/nickna/Conduit/actions/runs/46126671112)

The isolated 100-chunk case measures 600 requests with 80 warmups per arm and
repetition. ARM64 pressure keeps its four workload definitions, including the
original pacing and zero warmups, and runs two balanced six-order blocks.
All original budgets, both directions of the byte-identical comparison, and
the protocol and financial validations apply. Only the mixed main lanes have
a 180-minute job timeout so both primary and core measurements can finish on
one runner.

## Hardware and remaining gates

Windows x64 focused tests and micros are development diagnostics. Linux ARM64
measurements require the native ARM64 workflow runner or another controlled
native ARM64 machine; emulation is not accepted. Neither hosted architecture
establishes production kernel/network behavior, native AOT ARM64 operations,
controlled host-failure behavior or the unresolved phase-2 production inventory.
Do not close those gates using this experiment's results.

## Local verification before native collection

The combined Main selection passed 220 tests with one pre-existing skipped
concurrent-collector case. The collector remains owned by one sequential stream;
this change does not add concurrent-recording support. Reflection-disabled Groq
serialization passed 12 cases. Queue contracts and raw-report rejection checks
passed separately, and the normal benchmark build had no warnings or errors.

Five fresh Windows x64 process pairs (five inner samples per case) measured the
writer at 10,000 frames. Median allocation per frame was approximately
1,393 -> 769 bytes for 32-character payloads and 6,353 -> 2,753 bytes for
1,024-character payloads, in both standard and enhanced modes. Wire digests,
event/byte counters, exact flush counts and one DONE frame matched. These are
writer-only workstation-GC prototype diagnostics, not evidence of adoption. Both binaries already contained the
optimized collector, and other uncalled Gateway code differed; they are not an
exact whole-commit native comparison or network/financial qualification.

Consult [phase 3](https://github.com/nickna/Conduit/issues/1767) for current native
results, exact measured revisions, per-experiment decisions and follow-ups. The
workflow retains individual runs; collection success alone does not accept a
performance tradeoff. No overall percentage gain is promised.
