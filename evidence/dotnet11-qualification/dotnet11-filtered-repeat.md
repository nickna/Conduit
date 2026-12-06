# Chat and fast transfer repeat with the revised metrics filter

All 11 decisions were within limits in this independent repeat. Chat p95 passed its reference controls and fell on both x64 comparison hosts. Fast transfer rate and p50 also passed on both ARM64 hosts. Both used Neoverse-N2, so the earlier Neoverse-V3 slowdown remains unresolved.

The [candidate](https://github.com/nickna/Conduit/commit/8bb7f055257d940a31f9cc6930446a97909e3b7e) differs from the [earlier study](dotnet11-filtered-short.md) only under the managed image verification scripts. The product sources and runtime configurations match. Both builds exclude `System.Runtime.CompilerServices.AsyncProfilerEventSource` from the Prometheus EventCounter adapter and disable dynamic PGO in the managed Release Gateway. This repeat uses fresh hosts. Keep each dispatch and its controls separate.

Each comparison uses the [corrected .NET 10 reference](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) and a byte-identical copy on the same native Linux host. The reference uses SDK 10.0.404 and runtime 10.0.15. The candidate uses SDK 11.0.100 and runtime 11.0.0. Only the candidate Gateway sets `System.Runtime.TieredPGO=false`. Every bound runtime configuration matches the corresponding file in the earlier study. The harness does not query effective tier settings or tracing subscriptions in process.

## Decision rules

Each workload and target starts with two independent control hosts. Both must pass the primary CPU control for two comparison jobs to start. The comparisons add the candidate to both references. Each host runs 18 fresh Gateway processes per build in three balanced cycles. Every pair counts. The driver uses a loopback provider and scrapes metrics before and after each measured window.

For each metric, both directional median ratios between references must stay at or below 1.05 in all four blocks. Require candidate rate at least 0.95, process CPU per validated call at most 1.05 and sampled peak working set at most 1.10. For completion percentiles allow the larger of 5% or 2 ms. For readiness allow the larger of 10% or 50 ms. Apply time allowances per pair before taking the median. Use unrounded values.

With valid controls, a metric is within limits if it passes all four comparisons. Four misses count as a repeated miss. Split results, failed controls and missing comparisons stay undecided. Workflow success alone does not decide candidate limits. Candidate ratios divide by the reference. Ranges cover the four paired medians against both references on both comparison hosts. Current differences subtract the reference. Worst control is the largest current directional reference median across available blocks.

Chat reaches 100 measured calls per process for a p95 decision. No case reaches 1,000 for p99. Smaller tail samples stay descriptive in the index. Fast transfer p50 is the one duration measured per process. The study keeps the original workloads and request markers, with each case isolated from preceding traffic.

## chat-json on x64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47569585074) recorded `success`. Each process used 20 warmups and 100 measured requests at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 1.1028 to 1.2452 | Within | 1.1884 to 1.2299 | +16.8 to +20.2 requests/s | 1.01617 | Within |
| CPU | 0.7655 to 0.8483 | Within | 0.7820 to 0.8293 | -5.03 to -3.79 ms/request | 1.03164 | Within |
| Peak | 0.9596 to 0.9674 | Within | 0.9609 to 1.0316 | -12.4 to +9.28 MiB | 1.01468 | Within |
| p50 | 0.7698 to 0.8828 | Within | 0.7562 to 0.8080 | -8.23 to -5.64 ms | 1.03825 | Within |
| p95 | 0.8470 to 1.0032 | Control failed | 0.8312 to 0.9707 | -12.3 to -2.85 ms | 1.03521 | Within |
| Ready | 0.9609 to 0.9969 | Within | 0.9520 to 0.9679 | -99 to -82.5 ms | 1.00563 | Within |

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47569585074/artifacts/15954357858) | Intel(R) Xeon(R) 6975P-C | 1.03825 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47569585074/artifacts/15954781371) | Intel(R) Xeon(R) 6975P-C | 1.03521 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47569585074/artifacts/15955897191) | INTEL(R) XEON(R) PLATINUM 8573C | 1.03164 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47569585074/artifacts/15955262750) | Intel(R) Xeon(R) 6975P-C | 1.01675 | None |

## pressure-standard-fast on ARM64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47571340856) recorded `success`. Each process used 0 warmups and 1 measured request at concurrency 1.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 0.9308 to 1.1366 | Mixed | 1.1203 to 1.1597 | +0.0599 to +0.0755 requests/s | 1.02644 | Within |
| CPU | 0.8036 to 0.8430 | Within | 0.7958 to 0.8361 | -711 to -542 ms/request | 1.02893 | Within |
| Peak | 0.9843 to 0.9903 | Within | 0.9818 to 0.9851 | -5.89 to -4.82 MiB | 1.00190 | Within |
| p50 | 0.8789 to 1.0757 | Mixed | 0.8598 to 0.8913 | -315 to -223 ms | 1.02683 | Within |
| Ready | 0.9826 to 0.9994 | Within | 0.9955 to 1.0018 | -12 to +4.91 ms | 1.00204 | Within |

Each client requested a 65,536-byte receive buffer. Linux reported 131,072 bytes in every process. The client had no artificial read delay.

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47571340856/artifacts/15955231190) | Neoverse-N2 | 1.00907 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47571340856/artifacts/15955710168) | Neoverse-N2 | 1.01744 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47571340856/artifacts/15956404782) | Neoverse-N2 | 1.02893 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47571340856/artifacts/15956374053) | Neoverse-N2 | 1.00486 | None |

## CPU and runtime observations

Each range compares the candidate with both references on one comparison host. Each value is the median of 18 paired differences. CPU and GC pause are Gateway process totals in milliseconds per measured window. Negative values mean less time or fewer compilations. The JIT counters include recompilations.

| Case and host | Target | CPU ms | Compilations | Compilation elapsed ms | GC pause ms |
| --- | --- | --- | --- | --- | --- |
| chat-json 1 | x64 | -503 to -379 | +368 to +409 | +28.1 to +45.8 | -7.48 to -7.41 |
| chat-json 2 | x64 | -495 to -455 | +218 to +246 | +9.06 to +39.6 | -54.9 to -17.1 |
| pressure-standard-fast 1 | ARM64 | -672 to -542 | -656 to -478 | -192 to -154 | -25.4 to -22.9 |
| pressure-standard-fast 2 | ARM64 | -711 to -702 | -694 to -586 | -235 to -158 | -28.6 to -27.9 |

For compilation counts and elapsed time, subtract the before scrape from the after scrape for `system_runtime_dotnet_jit_compiled_methods` and `system_runtime_dotnet_jit_compilation_time`. Multiply elapsed seconds by 1,000. The two scrapes bracket the primary measurement window. These cumulative counters cannot localize a stall.

## Metrics collection

Every before and after scrape reported the connected source count in `prometheus_net_eventcounteradapter_sources_connected_total`. This gauge records a count. It does not name sources or establish a cause for timing changes.

| Build | Scrapes | Connected sources by number of scrapes |
| --- | ---: | --- |
| fixed | 288 | 4 in 72, 5 in 216 |
| copy | 288 | 4 in 72, 5 in 216 |
| candidate | 144 | 4 in 36, 5 in 108 |

The index includes the [parallel results](dotnet11-scrape-short.md) for context. Removing the candidate Gateway override reproduces its parallel runtime configuration. Every other bound runtime configuration matches between the repeat and the default PGO study. Each study retains its own controls and decisions.

## Fast transfers by CPU model

Each row represents one comparison host running a single transfer per process. Ranges give the paired medians against the fixed reference and its copy on that host. The [previous filter](dotnet11-provider-short.md) and [default dynamic PGO](dotnet11-scrape-short.md) studies used different product settings. The last two studies used matching product sources. The index preserves each revision and control result separately.

| Study and archive | Model | Rate | p50 | CPU | Reference controls for these metrics |
| --- | --- | --- | --- | --- | --- |
| [Previous filter, PGO off 1](https://github.com/nickna/Conduit/actions/runs/47547139375/artifacts/15945137726) | Neoverse-V3 | 0.9178 to 1.0165 | 0.9836 to 1.0913 | 0.8516 to 0.8666 | Valid |
| [Previous filter, PGO off 2](https://github.com/nickna/Conduit/actions/runs/47547139375/artifacts/15946791212) | Neoverse-N2 | 1.0909 to 1.0953 | 0.9107 to 0.9147 | 0.8590 to 0.8735 | Valid |
| [Revised filter, default PGO 1](https://github.com/nickna/Conduit/actions/runs/47554052415/artifacts/15951616187) | Neoverse-N2 | 1.0415 to 1.0657 | 0.9374 to 0.9601 | 0.8946 to 0.9232 | Valid |
| [Revised filter, default PGO 2](https://github.com/nickna/Conduit/actions/runs/47554052415/artifacts/15952010562) | Neoverse-N2 | 1.0499 to 1.0618 | 0.9408 to 0.9516 | 0.8860 to 0.8969 | Valid |
| [Revised filter, PGO off 1](https://github.com/nickna/Conduit/actions/runs/47559686708/artifacts/15953627703) | Neoverse-N2 | 1.1236 to 1.1366 | 0.8789 to 0.8890 | 0.8036 to 0.8264 | Valid |
| [Revised filter, PGO off 2](https://github.com/nickna/Conduit/actions/runs/47559686708/artifacts/15953018456) | Neoverse-V3 | 0.9308 to 0.9345 | 1.0720 to 1.0757 | 0.8425 to 0.8430 | Valid |
| [Repeat, PGO off 1](https://github.com/nickna/Conduit/actions/runs/47571340856/artifacts/15956404782) | Neoverse-N2 | 1.1203 to 1.1597 | 0.8598 to 0.8913 | 0.7958 to 0.8361 | Valid |
| [Repeat, PGO off 2](https://github.com/nickna/Conduit/actions/runs/47571340856/artifacts/15956374053) | Neoverse-N2 | 1.1457 to 1.1585 | 0.8618 to 0.8716 | 0.8035 to 0.8093 | Valid |

Every Neoverse-N2 host in the table passed rate and p50 against both references. The earlier Neoverse-V3 host with the previous filter missed both metrics against the fixed build and passed against the copy. The Neoverse-V3 host with the revised filter missed both metrics against both references. CPU stayed within limits throughout. Neither the default PGO study nor this repeat sampled a Neoverse-V3 comparison host. Host selection, CPU model and run timing vary together, so these data cannot establish a hardware cause.

## Fast transfer timing

Each process handles one measured stream with 10,000 content chunks and no request warmup. Rate and p50 therefore describe essentially the same transfer. The client records first content when it reads the final byte of the request marker. The last column covers the rest of the transfer and validation. Each range gives paired median differences in milliseconds against the two references. Individual medians need not sum to the median total.

| Host | Full duration | Start to provider observation | Start to first content | After first content |
| --- | --- | --- | --- | --- |
| 1 | -292 to -223 | -73.2 to -66.6 | -67.6 to -61.8 | -217 to -166 |
| 2 | -315 to -286 | -77.9 to -66.3 | -81.5 to -70 | -232 to -221 |

In the repeat, first content arrived 62 to 82 ms earlier and the rest of the transfer finished 166 to 232 ms sooner. In the earlier Neoverse-V3 comparison, first content also arrived earlier, but the remaining interval grew 98 to 99 ms. The repeat reproduces the earlier Neoverse-N2 direction.

## First requests in Chat

The driver warms the same Gateway with 20 calls, collects a metrics scrape and launches a fresh client for 100 measured calls at concurrency four. Rank by validated duration within each process. The sixth slowest call determines p95. For each build and host, the slowest six calls in 18 processes give 108 observations. The table counts how many of those started among the first four measured calls. It also compares the median of the first four and the median of the following 96 in each process. Both ranges give paired median differences in ms against the two references. The p95 calculation retains all 100 calls.

| Host | First four among slowest six, fixed / copy / candidate | First four difference | Next 96 difference |
| --- | --- | --- | --- |
| 1 | 59 / 40 / 59 | -5.31 to -2.17 | -8.21 to -6.79 |
| 2 | 53 / 40 / 29 | -36.5 to -5.92 | -6.28 to -5.75 |

Both the first four starts and the next 96 had lower paired medians on both hosts. Completion p95 fell 2.85 to 12.33 ms against the references. The largest p95 control ratio was 1.03521. This repeat satisfies the p95 limit independently. The earlier run retains its failed control.

The [four-client audio study](dotnet11-filtered-audio.md) uses the same candidate and qualification harness.

## Verification and replay

Replay checked 8 original ZIP digests, archived source trees, harness bindings, published files, process order, measurements, metric controls and settlement. Across 360 Gateway processes, 18,180 measured calls and 3,600 warmups settled. Expected cost, logged cost and ledger debits each totaled 1.63350000 USD. Holds, missing known charges and indeterminate spend were zero.

The workload cost 0.000075 USD per call. First-content durations were present for 18,180 of 18,180 measured calls. First content is descriptive and separate from completion.

The index includes descriptive counters from the two scrapes. The interval brackets the primary measurement window. Compilation elapsed times can overlap across threads. They do not measure process CPU. These isolated host-published results grant no allocation waiver, package approval or production rollout.

Use Python 3.11 or newer with a clean LF checkout of the [qualification harness](https://github.com/nickna/Conduit/commit/e4de2cdfb8252bc89d90410aa44f25088d0a4c95). Save the [index](dotnet11-filtered-repeat.json) and one or more original ZIPs in the working directory. Replay checks the block decisions, including failed controls. The additional scrape diagnostics are described in the index.

~~~sh
python scripts/qualification/replay_stream.py --index dotnet11-filtered-repeat.json PATH_TO_ZIP
~~~
