Admin setting reads, cache and collector measurements
====================================================

Use the focused Admin workflow for a controlled performance comparison. Use the
full matrix to inspect Admin, cache and collector behavior together. Both use
synthetic fixtures. Neither establishes billing correctness, queue throughput
or release approval. See scripts/qualification/README.md for the other workloads.

Focused Admin comparison
------------------------

Dispatch .github/workflows/runtime-qualification.yml with workload=admin,
target=both and the full reviewed candidate_revision. Compare architectures
independently. The reusable admin-qualification.yml runs two independent
control blocks per target. Both must succeed before the two comparison blocks.

Select one metric per dispatch. To reproduce one block locally, use the
Linux procedure below with -Block control or -Block comparison. Give every
block its own directory. Local -Metric uses the same names except for cpu,
which maps to throughput.

  cpu         Selects throughput. Measure rate, CPU, sampled peak working set,
              readiness and completion latency without a profiler.
  precise     Measure managed bytes in a separate run. Each VM must reproduce
              the .NET 10 retired-heap omission and restore thread totals
              within 1%. The analyzer requires stable heap inventories and
              corrects only .NET 10. See scripts/qualification/Allocation/README.md.
  allocation  Reproduce the native profiler diagnostic. Attach to Admin only.
              Require thread calibration and agreement within 1% of the
              .NET 11 precise delta. Discard timing and CPU comparisons from
              instrumented runs. Keep any failed calibrations in the record.

Each block publishes the corrected .NET 10 control once and copies its Admin
and Migrator outputs. The runner checks archive and file hashes. A control block
alternates fixed and copy. A comparison block runs all six orders of fixed,
copy and candidate. Keep all blocks, including failures, separate.

Each repetition starts a fresh Admin process per arm against its own seeded
database and Redis namespace. The fixed .NET 10 client authenticates and
verifies IpFilter:Enabled=true. Readiness and the first read are separate.
The steady run uses eight clients with a 120-second deadline. Client rate
and latency use 20,000 measured reads. The server window includes 5,000
warmups, so divide server work by 25,000 calls.

For a split timing or peak result, repeat metric=cpu with extended=true
(local -Metric throughput -Extended). Each block runs three balanced cycles.
Check the order in each cycle, then use all 18 repetitions on that host.
Keep the original six-repetition results. Allocation blocks always use six.

Read admin-control.json
-----------------------

1. Check source and runtime identities, cleanup, complete measurements and
   published-input-integrity.json. A primary control failure fails the job.
   Inspect metrics individually even if the top-level controlsPassed is true.
2. Require the median paired ratios fixed/copy and copy/fixed to be at most
   1.05 for each metric in all four blocks. A failed control leaves that
   metric undecided.
3. In each comparison block, check candidateWithinBudgetInThisBlock against
   fixed and copy separately. Use the median of paired ratios. For upper
   bounds with an absolute allowance, divide each observation by its own
   paired bound before taking the median.

   Validated rate                At least 95% of baseline
   CPU and managed bytes/read    Each at most 105% of baseline
   Sampled peak working set      At most 110% of baseline
   Completion p50, p95 and p99   Increase at most the larger of 5% or 2 ms
   Readiness                     Increase at most the larger of 10% or 50 ms

A repeatable miss must recur against both copies in both valid comparison
blocks. Report mixed results as inconclusive. A gain on another metric
cannot offset a miss.

Full matrix on a disposable Linux host
--------------------------------------

Run from the repository root in PowerShell 7 on native X64 or Arm64. Use Git
with full history, tar, Docker, Python, SDKs 10.0.404 and 11.0.100 and runtimes
10.0.15 and 11.0.0. Remove external GC overrides from the test environment.
Reserve loopback ports 15477 (PostgreSQL), 16477 (Redis), 18081 (Admin) and
18084 (observer). Keep the fixture private. Use a fresh output directory.

This X64 example measures the reviewed checkout. For another candidate use
its full 40-character commit SHA. It must be in the checkout's history.

  $revision = git rev-parse HEAD
  ./scripts/qualification/AdminCache/run-admin-cache-matrix.ps1 -CandidateRevision $revision -Architecture X64 -OutputDirectory artifacts/admin-cache-X64

The local runner accepts -LegacyDotnet and -CandidateDotnet paths. It copies
the default ObserverV2 project or the supplied -ObserverProject before build.
The full matrix uses five repetitions by default (-Runs 3 through 6).
-FunctionalSmoke runs once with two warmups, 20 measured reads and five
measured cache samples per state. Collector loops stay unchanged. -BuildOnly
stops after preparation of the inputs and configuration, before Docker
fixtures and workload measurements.

The runner reverses the order of legacy, fixed and candidate on even runs.
The client and seed come from the legacy revision. Each cohort has its own
Admin, Migrator and wrappers built against its own production assemblies.
Use the full revisions and hashes in source-bindings.json, the fixed harness
hashes and actual process metadata. The frozen reports' source and platform
literals describe the original fixture. Leave those reports unchanged.

  Admin       100 warmups and 1,000 measured reads. Normalize server work by
              1,100 calls. Use the throughput, latency and resource limits
              above as diagnostics. Readiness and first reads are descriptive.
              Budget checks need five pairs. Per run p95 needs 100 samples
              and p99 needs 1,000.
  Cache       Mapping, discovery and pricing each exercise a cold key, an
              immediate L1 hit and an L2 read in a fresh process. Each state
              has 100 warmups and 1,000 samples. The reader must call no
              business loaders. Ownership rereads are outside timed samples.
              Count 6,600 lookups each for writer and reader diagnostics.
  Collector   Compare a snapshot before each chunk with a final snapshot
              alone at 10, 100, 1,000 and 10,000 chunks. The 24 measured
              streams and eight warmups cover 88,880 chunks. Use Gateway
              measurements for current HTTP endpoint cost.

Both Admin server windows include client startup and exit, observation and
background work. Gateway excludes warmups, so avoid cross-service CPU ratios.
Distinguish the 100 ms sampled peak from the process lifetime peak. Forced
GC after the window measures retention only. Whole-process diagnostics for
cache and collector include startup, setup, validation, rereads and disposal.
Keep collector thread allocation separate from cache process-wide samples.

Keep raw counters, including decreases. Ordinary .NET 10.0.15 Server GC
allocation deltas can undercount even when positive. Leave affected ratios
unavailable. Never repair past windows with a later calibration or select
only positive samples. See https://github.com/dotnet/runtime/pull/131069.

Replay a saved run
------------------

Work on a copy of the extracted output. Preserve the original reports.
Locate configuration.json and set $out to its directory. In full matrix
artifacts this may be nested under runtime-qualification. Use the analyzer
from the recorded qualification checkout.

For one focused block, the following command writes admin-control.json.

  python scripts/qualification/admin_control.py $out

For the full matrix, compare the replay with summary.json.

  python scripts/qualification/AdminCache/summarize.py --directory "$out/measure" --configuration "$out/configuration.json" --output "$out/summary.replayed.json"

Inspect measure/manifest.json, process reports and counterValidityIssues.
Verify unchanged request log, ledger and group snapshots before and after
measurement. Check cleanup.json for successful removal of only the labeled
containers and network. A successful qualification-state.json records
collection only.

Run both analyzer test suites offline from the repository root.

  python -m unittest discover -s scripts/qualification -p 'test_admin_control.py' -v
  python -m unittest discover -s scripts/qualification/AdminCache -p 'test_*.py' -v
