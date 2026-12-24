# Managed runtime qualification

Use this harness to compare a reviewed .NET 11 build with .NET 10 controls
on the same native Linux host. It collects protocol, performance and billing
evidence with a loopback provider. The comparison includes changes to the
application, compiler and dependencies as well as the runtime.

| Task | Start here |
| --- | --- |
| Recheck an existing result without running workloads | [Replay summaries and reconcile spend](README-analysis.md) |
| Compare Gateway throughput, streaming or CPU | [Focused standard streaming checks](#focused-standard-streaming-checks) |
| Measure reader backpressure or investigate deadlines | [Pressure profiles](Pressure/PHASE2.md) |
| Check Admin settings, caches or the metrics collector | [Admin procedure](AdminCache/README.txt) |
| Compare managed bytes across runtime versions | [Allocation calibration](Allocation/README.md) |
| Reproduce the Gateway pricing experiment | [Pricing lab](Pricing/README.md) |
| Rehearse packaged upgrades and rollback | [Managed image rehearsal](../ci/managed-qualification/README.md) |

## Choose a workflow

[Managed runtime qualification](../../.github/workflows/runtime-qualification.yml)
runs the **full matrix** on pull requests to `master` that change the workflow
or anything under `scripts/qualification/`, including documentation. It tests
the PR head as the candidate. Record that SHA and the workflow checkout SHA
separately. For manual runs, supply a reviewed 40-character commit SHA that
is an ancestor of the checkout. A manual run defaults to the full matrix.

Each full run schedules four jobs on Linux x64 and four on ARM64. All builds
for one comparison run on the same VM. Keep results separate by host and
processor. Use native hardware for both architectures.

| Profile | What the job measures |
| --- | --- |
| `main` | All three builds run the [23-case catalog](phase0-catalog.json). The fixed and candidate builds then repeat seven core cases with 100 warmups and 1,000 measured requests each. |
| `pressure` | All three builds run the [64 KiB catalog](pressure-native-catalog.json) with fast and paced readers on standard and enhanced streams. |
| `pressure-diagnostic` | One original 8 KiB fast-reader case per build. Check TCP observations and deadline failures separately. This job cannot establish performance or settlement. |
| `admin-cache` | [Admin reads and microbenchmarks](AdminCache/README.txt). Collector timings alone cannot establish durable queue throughput. |

For one workload, dispatch the [streaming](../../.github/workflows/stream-qualification.yml)
or [Admin](../../.github/workflows/admin-qualification.yml) jobs through
`runtime-qualification.yml`. This example uses an authenticated GitHub CLI
to start a focused comparison on both architectures. It consumes runner time.

```powershell
$branch = Read-Host 'Workflow branch'
$candidate = Read-Host 'Full reviewed candidate SHA'
gh workflow run runtime-qualification.yml --ref $branch `
  -f "candidate_revision=$candidate" -f workload=paced1000 -f metric=cpu -f target=both
```

### Reproducing a processor-specific result

Use `target=X64`, `Arm64` or `both` for ordinary focused runs. Select
`Arm64-V3` to require Neoverse-V3. The full matrix ignores this filter.

The [processor check](check_processor.py) runs before measurement on a
targeted job. Keep the processor receipt for each block and attempt. Match
the architecture, model, revision and block to the measurement. Report N2
and V3 separately.

If a different processor was assigned, wait for the workflow to finish.
Re-run failed jobs only when **every** failed job has a mismatch receipt
and skipped measurement. Preserve successful blocks and rejected assignments.
Investigate missing evidence and failed controls. Never replace a measured
result by retrying until it passes.

### Focused standard streaming checks

Use the [workload selector and decision rule](../../docs/operations/dotnet11-streaming-qualification.md)
for the metric and limits. Each row below gives counts **per process**
before repetition. Reconcile warmups as well as measured calls.

| `workload` | Warmups | Measured | Clients | Traffic |
| --- | ---: | ---: | ---: | --- |
| [paced1000](paced1000.json) | 8 | 12 | 4 | 1,000 chunks, 2 ms apart |
| [paced48](paced48.json) | 32 | 48 | 4 | Same paced stream, longer window |
| [burst10000](burst10000.json) | 8 | 16 | 4 | 10,000 chunks without pacing |
| [burst48](burst48.json) | 8 | 48 | 4 | Longer burst window |
| [burstWarm](burstWarm.json) | 320 | 96 | 4 | Longer warmup and burst window |
| [slowPair](slowPair.json) | 1 | 10 | 2 | Read 256 bytes at a time with a 2 ms delay |
| [slowReader](slowReader.json) | 16 | 80 | 8 | Same slow reader with more clients |
| `chat100` | 20 | 100 | 4 | Short JSON chat |
| `audio1` / `audio1c4` | 2 | 20 | 1 / 4 | 1 MiB upload |
| `audio8` | 1 | 10 | 4 | 8 MiB upload |
| `fast64` / `standard64` / `enhanced64` | 0 | 1 | 1 | Fast standard, paced standard or paced enhanced [pressure stream](Pressure/PHASE2.md) |
| `resp` / `tool` | 100 | 1,000 | 4 | Isolated Responses JSON or standard SSE tool calls |
| `mixed` | 700 | 7,000 | 4 | Seven cases in one process, rotating the first case each repetition |

Use `metric=cpu` for ordinary streaming, uploads and short chat. Select
`peak` for `enhanced64` and `rate` for `resp`, `tool` and `mixed`. For mixed
traffic, compare validated Chat JSON throughput first. Keep each other case
separate. Fresh-process results cannot reproduce earlier traffic in a mixed run.

Each target gets two independent control blocks with identical copies of
the fixed build. Both must succeed before two comparison blocks add the
candidate. Recheck both control directions in each comparison. Inspect
`stream-control.json` for the selected metric and `summary.json` for
individual runs. Apply the [decision rule](../../docs/operations/dotnet11-streaming-qualification.md#decision-rule)
per workload, metric and processor, retaining failures.

Use all six paired repetitions per host. For a justified longer timing or
peak comparison set `extended=true`. This gives 18 repetitions for one case
or 12 for `mixed`. Mixed traffic therefore requires 46,200 or 92,400 calls
per build per host, including warmups. Keep the original controls.

### Investigate a measurement

- For allocation, use `metric=precise` with [calibration](Allocation/README.md).
  `metric=allocation` selects the separate callback diagnostic. Ordinary
  .NET 10.0.15 Server GC counters can omit retired heaps.
- For CPU attribution, `metric=threads` adds Linux process and task ticks
  around the ordinary observer window. Compare the two windows before
  interpreting the compilation thread. Keep all CPU in the release comparison.
- For exploratory stacks, `workload=userSamples` runs `paced1000` on x64
  and `slowReader` on ARM64, one control and one candidate each. The
  [sampler](../../evidence/dotnet11-qualification/jit-diagnostics/collect_samples.py)
  requires unprivileged perf access. Leave host permissions unchanged. Check
  `completed=true` in `diagnostic/collection.json`. Samples omit kernel CPU
  and can miss short-lived threads. These runs cannot replace control blocks.

## Reproduce a Gateway job locally

Use a dedicated native Linux host, a full Git checkout, tar, PowerShell 7,
Python, Docker and both pinned SDKs and runtimes. Reserve loopback ports 15476 and
16476 for PostgreSQL and Redis and 18080, 18083 and 18084 for the Gateway,
provider and observer. Keep the output outside the checkout. The
[runner](run-runtime-matrix.ps1) archives its own sources and checks that
the inventory of unrelated containers is unchanged.

| Build | Source | SDK / runtime |
| --- | --- | --- |
| Legacy | `f68cb5fae1130bbe1ef4fc30aca7a3266094dbaa` | 10.0.404 / 10.0.15 |
| Fixed control | `911d7b6bbe54b4a6b77058b75ee2a86bc2d59097` | 10.0.404 / 10.0.15 |
| Candidate | Reviewed commit | 11.0.100 / 11.0.0 |

Run from the repository root. This example collects the main profile on
x64. Use `-Architecture Arm64` on an ARM64 host. Give each invocation a
new output directory.

```powershell
$candidate = Read-Host 'Full reviewed candidate SHA'
$output = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N'))
./scripts/qualification/run-runtime-matrix.ps1 -CandidateRevision $candidate `
  -Architecture X64 -Profile main -OutputDirectory $output
```

`main` and `pressure` accept `-Runs` from 3 to 6 and default to 5.
To reproduce a focused block, replace `-Profile main` with
`-Profile stream-control -StreamCase paced1000 -Metric cpu`. Use
`stream-comparison` after the two controls for that target have passed.
Use `-Extended` for extended blocks.

The [frozen inputs](frozen-inputs.json) include historical clients and the
original pressure README. Keep their bytes intact. For each run the
[matched runner](run-matched.ps1) starts a fresh [ProviderV2](ProviderV2/README.md)
with matching logical payloads. Unique report names identify the build and
provider instance. The fixed client and provider run on .NET 10 throughout.

## Review a run

1. Inspect `qualification-state.json`, `published-input-integrity.json` and
   `cleanup.json` where present. Retain the original artifacts, even for a
   failure. Keep logs, connection details and database snapshots private.
2. For normal Gateway workloads, check the live spend drain **before**
   shutdown and the final financial receipt for each build. The main legacy
   control must reproduce its exact Responses failure. The fixed and
   candidate builds must pass financial checks.
3. For a new focused streaming ZIP, [prepare a block index](README-analysis.md#index-a-new-streaming-block).
   [Replay the evidence](README-analysis.md) before interpreting the
   performance results. A successful collection leaves
   `performanceAcceptanceGranted=false`. Consult the [managed release
   evidence](../../evidence/dotnet11-qualification/managed-release.md) for
   decisions. Deployment follows the separate [release process](../../docs/Versioning.md#prepare-a-release).
