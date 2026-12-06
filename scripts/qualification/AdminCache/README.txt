Admin/cache/collector supplemental matched qualification

Focused Admin protocol for #1783

Dispatch runtime-qualification.yml with workload=admin, target=both and a full
candidate_revision. Use metric=cpu for ordinary Admin throughput and a separate
metric=precise dispatch for calibrated managed bytes. Use metric=allocation
only to reproduce the profiler diagnostic. The original broad matrix keeps
its sample sizes and historical results. Compare each target independently.

By default a block runs six repetitions on one fresh native VM. Publish the corrected
911d7b6b control once and copy its complete Admin and Migrator outputs. Verify
the hashes before and after measurement. Alternate order in two independent
control blocks. Only if both pass the primary control criterion, run two new
comparison blocks, each using all six permutations of fixed, copy and candidate.
Each arm starts a fresh Admin process against its own seeded database and Redis
namespace. Retain the fixed .NET 10 authenticated setting read with eight clients.
The first read is separate. Extend warmup to 5,000 and measure 20,000 reads with
a 120 second deadline. This gives tiering and background work more time to settle.

For a split timing or peak result, dispatch workload=admin with metric=cpu
and extended=true (or pass -Extended to the focused matrix script). Each
host runs three balanced six-repetition cycles. Verify every cycle's order
and apply the same paired median limits over all 18 repetitions on that
host. Retain the original result separately. Allocation runs stay at six.

Decide each metric separately. Require both directions of the median paired
fixed/copy ratio to be at most 1.05 in BOTH independent control blocks and BOTH
comparison blocks. A failed primary control fails its job. A failed secondary
control leaves that metric undecided even if the primary control passes.
Against each copy in each comparison block require throughput at least 0.95,
CPU and managed bytes at most 1.05, sampled peak working set at most 1.10.
For p50/p95/p99 completion use the larger of 5% or 2 ms above baseline. For
readiness use the larger of 10% or 50 ms. Evaluate the median of per-pair
ratios to each bound. Only call a miss repeatable if it recurs against both
copies in both valid comparison blocks. Report mixed results as inconclusive.
Keep every block separate, including failures. No job accepts a tradeoff.

Server windows cover 25,000 calls including warmups, the client lifecycle,
observer and server background work. Client throughput and latency cover only
the 20,000 measured calls. Allocation runs attach the same native profiler as
the stream controls to Admin only. Require successful thread calibration and
agreement within 1% of the .NET 11 precise process delta. Ignore throughput,
latency, CPU and memory in those runs. The old .NET 10 Server GC process
counter remains unusable. Replay a downloaded block with
python scripts/qualification/admin_control.py PATH_TO_BLOCK

Use metric=precise for a separate allocation comparison without a profiler.
Keep the same 1.05 control and candidate ceilings. Each VM must reproduce the
retired-heap omission on the pinned .NET 10 runtime and recover independent
thread totals within 1%. The observer retains raw counters and brackets the
.NET 10 reading with stable heap inventories. The analyzer restores omitted
bytes on .NET 10 only. It uses the native precise total on .NET 11. Failed
calibration or inconsistent inventories invalidate the block. Preserve any
earlier profiler failures. This method cannot repair historical windows.

Original broad matrix

The standalone entrypoint is run-admin-cache-matrix.ps1. Required arguments:
  -CandidateRevision <40hex> -Architecture X64|Arm64 -OutputDirectory <freshpath>
Optional: -Runs 3..6 (default5), -FunctionalSmoke, -BuildOnly,
  -LegacyDotnet <path>, -CandidateDotnet <path>, -ObserverProject <csprojpath>.
Default execution requires native Linux, matching process architecture, both
SDK10.0.404 and11.0.100 installed, runtime10.0.15/11.0.0, Docker, Git, tar,
PowerShell and Python. No production service image/registry is changed.

Example after promotion (adjust the explicit sibling observer project path):
pwsh -File scripts/qualification/AdminCache/run-admin-cache-matrix.ps1 \
  -CandidateRevision 66c5c3dad682d40d13ed7391b327ea2397553d58 \
  -Architecture X64 -OutputDirectory artifacts/admin-cache-X64 -Runs 5 \
  -ObserverProject scripts/qualification/ObserverV2/Conduit.ServerObserver.csproj

Normal execution archives f68/911/candidate into output/work/{legacy,fixed,candidate}.
It publishes Admin+Migrator, compiles cache/collector wrappers against those
archived Core/Composition ProjectReferences, then publishes one fixed f68.NET10
client, one fixed.NET10 server observer and one fixed.NET10 micro observer.
Private toolchain global.json files select the exact build SDK without editing
archived source SDK declarations. Recipes, all published files, source-tree/
archive hashes and fixed harness inputs are retained. Wrapper bodies link the
byte-identical frozen/Cache.Program.cs and Collector.Program.cs files; compiler
and target framework changes are explicit, not a workload or service optimization.

The default ObserverProject is ../ObserverV2/Conduit.ServerObserver.csproj.
An explicit parameter keeps promotion independent of folder naming. The observer
source is copied to output/work/observer-project before compilation; the original
is not edited. The same observer/client binaries are used for all runtime pairs.

The job owns PostgreSQL17.12/Redis7.4.2 fixtures bound to loopback15477/16477,
three separate databases and RedisDB2/3/4. These ports belong to this separate
job, not main/pressure. It migrates/seeds each fixture with the fixed f68probe
(IpFilter:Enabled=true), performs only setting reads and synthetic populated
cache operations, then verifies full RequestLogs/ledger/group row hashes remain
unchanged. No charge/financial or Wolverine delivery-capacity claim is made.
Cleanup verifies exact task labels before deleting only owned containers/volumes/
network. Published code, source archives and raw data remain for replay.

Each of5run triplets alternates cohort order. Every cohort starts a fresh Admin
process, observes startup/readiness, runs one first authenticated read, then
the frozen admin-setting-read workload (100internalwarmups+1000measured,8clients).
HTTP time ends after complete EOF and strict expected-setting validation.
The steady server-observer window includes ALL1100validated calls plus fixed
client startup/exit and background/observer activity. CPU/allocated bytes/GC are
divided by1100, not1000. This differs from Gateway windows that exclude warmup;
do not compare absolute CPU across services. 100ms peakWS and process lifetime
peak are separate metrics. Post-window forcedGC is retention evidence only.

The actual Admin GC mode/config is recorded by the same fixed micro hook in
metadata-only mode (no second timer). That metadata-only hook also proves each
fixed client actually runs.NET10.0.15 on the requested architecture.

Cache: complete mapping/discovery/pricing graphs; cold distinct-key+immediateL1
and a fresh reader process that forbids all business-loader repairs.100warmups+
1000measured samples/state, nine states total. Loader counts prove logical
miss/fill/hit states, not an invented FusionCache emitted-counter/queue metric.
Reader mutation/ownership re-reads are outside timed intervals but included in
whole-microprocess diagnostics. Each writer and reader has6600totalcachecalls.
Synthetic populated factories are not PostgreSQL I/O or application capacity.

Both frozen loops exercise each revision's StreamingMetricsCollector at 10, 100,
1,000 and 10,000 chunks. Each invocation records 88,880 chunks over 24 measured
streams and eight warmups. One loop takes a snapshot before every chunk. The
control takes only the final snapshot. The embedded descriptions of timestamp
lists and per-chunk endpoint snapshots apply to the original implementation.
After #1788 the collector keeps bounded timing state and the endpoint checks a
first-token flag between periodic snapshots. Use the Gateway measurements for
endpoint cost. Neither loop exercises delivery, queues or Wolverine recovery.

Whole-microprocess CPU/GC/WS/alloc counters include startup, fixture construction,
warmups, validation, ownership rereads, report construction, disposal and observer.
They are normalized by all cachecalls or all32collectorstreams, not timed-row
pure costs. Collector's timed same-thread allocation counter remains separate
from awaited-cache timed process-wide allocation and whole-process counters.

Allocation qualification: retain raw counters; never clamp/filter decreases.
Default.NET10ServerGC/DATAS GC.GetTotalAllocatedBytes is affected by the retired-
heap aggregation bug, including positive undercounts. All such Admin windows
have allocation comparisons unavailable; allocation acceptance stays open.
WorkstationGC is not affected by THIS retired-heap omission, but observed negative
cache samples/timeline steps still invalidate that metric. The synchronous
collector uses GetAllocatedBytesForCurrentThread and verifies unchanged thread.
No GC policy is changed to obtain comparisons. Primary source:
https://github.com/dotnet/runtime/pull/131069

Source-origin caveat: frozen report SourceRevision=f68 and embedded Windows/noARM
text are historical fixture literals deliberately retained. Actual production
cohort/compiler/runtime/native architecture and assembly hashes are attributed
externally. Do not relabel raw frozen reports or treat the literal as current
production provenance.

Outputs:
  configuration.json; source-bindings.json; fixed-harness-bindings.json
  work/{legacy,fixed,candidate} source archives and published role directories
  prepare/ and measure/{bindings.json,manifest.json,*rawreports,*process.json}
  summary.json: strict inventory, Admin runs,9cache states,8collector modes/sizes,
    whole-process diagnostics, per-run summaries and matched-run ratios.
  *-state-before/after/final.json; cleanup.json; published-input-integrity.json
  qualification-state.json (collection only; performanceAcceptanceGranted=false)

Admin working diagnostics match the primary names/formulas:
validatedRatePerSecond>=0.95baseline;
p50/p95/p99Milliseconds<=max(1.05baseline,baseline+2ms);
serverWindowCpuMillisecondsPerValidated<=1.05baseline;
serverWindowAllocatedBytesPerValidated<=1.05baseline when counters qualified;
serverWindowSampledPeakWorkingSetBytes<=1.10baseline.
Report median/range of independent same-run ratios. Default5pairs required;
p95 requires100measured/request samples per run andp99requires1000. These are
working diagnostics, not user-approved SLOs. Startup/first-read and cache/
collector comparisons are descriptive; no new application-capacity thresholds.

-FunctionalSmoke reduces effective runs to1, Admin20+2warmups and cache5+2warmups.
Collector frozen loops stay unchanged. Smoke output cannot accept budgets.
-BuildOnly publishes inputs/config without creating fixtures or timing work.
It supports an external fixture controller for a Docker-container local smoke;
the CI default runs the complete standalone native-VM matrix.

Replay: python summarize.py --directory OUT/measure --configuration
OUT/configuration.json --output OUT/summary.replayed.json
Analyzer checks: python -m unittest discover -s THISDIR -p 'test_*.py' -v
