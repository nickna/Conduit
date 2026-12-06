# Short Gateway cases after integrating batch support

Eighteen of 21 metric decisions were within limits. Every candidate comparison met the numerical allowance. Reference disagreement leaves three latency decisions open. They are x64 Chat p95, x64 1 MiB audio p50 and ARM64 8 MiB audio p50. The ARM64 fast transfer passed on two Neoverse-N2 hosts. The prior Neoverse-V3 slowdown remains unresolved.

The [integrated build](https://github.com/nickna/Conduit/commit/d5a5852bea5ca3b6428d71ad0c912c580ca655f1) includes batch processing and four database migrations. These workloads exercise existing Gateway routes. The earlier columns use measurements from the [Chat and transfer repeat](dotnet11-filtered-repeat.md) and the [audio study](dotnet11-filtered-audio.md), taken before batch integration. The revised Prometheus EventCounter filter and the managed Release Gateway dynamic PGO setting remain unchanged. Separate hosts and multiple source changes limit attribution.

Each comparison uses the [corrected .NET 10 reference](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) and a byte-identical copy on the same native Linux host. The reference uses SDK 10.0.404 and runtime 10.0.15. The candidate uses SDK 11.0.100 and runtime 11.0.0. Only the candidate Gateway sets `System.Runtime.TieredPGO=false`. Matching blocks have identical runtime configuration hashes across the two studies. The harness does not query effective tier settings or tracing subscriptions in process.

## Decision rules

Each workload and target starts with two independent control hosts. Both must pass the primary CPU control for two comparison jobs to start. The comparisons add the candidate to both references. Each host runs 18 fresh Gateway processes per build in three balanced cycles. Every pair counts. The driver uses a loopback provider and scrapes metrics before and after each measured window.

For each metric, both directional median ratios between references must stay at or below 1.05 in all four blocks. Require candidate rate at least 0.95, process CPU per validated call at most 1.05 and sampled peak working set at most 1.10. For completion percentiles allow the larger of 5% or 2 ms. For readiness allow the larger of 10% or 50 ms. Apply time allowances per pair before taking the median. Use unrounded values.

With valid controls, a metric is within limits if it passes all four comparisons. Four misses count as a repeated miss. Split results, failed controls and missing comparisons stay undecided. Workflow success alone does not decide candidate limits. Candidate ratios divide by the reference. Ranges cover the four paired medians against both references on both comparison hosts. Current differences subtract the reference. Worst control is the largest current directional reference median across available blocks.

Only Chat reaches 100 measured calls per process for a p95 decision. None reaches 1,000 for p99. Smaller tail samples stay descriptive in the index. A fast transfer contributes one duration per process. Its p50 is that single observation. The study keeps the original workloads and request markers, with each case isolated from preceding traffic.

## chat-json on x64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47572414863) recorded `success`. Each process used 20 warmups and 100 measured requests at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 1.1884 to 1.2299 | Within | 1.1743 to 1.2175 | +19.4 to +23.5 requests/s | 1.01021 | Within |
| CPU | 0.7820 to 0.8293 | Within | 0.7621 to 0.7735 | -5.19 to -4.49 ms/request | 1.01561 | Within |
| Peak | 0.9609 to 1.0316 | Within | 0.9929 to 0.9984 | -2.2 to -0.496 MiB | 1.00327 | Within |
| p50 | 0.7562 to 0.8080 | Within | 0.7557 to 0.8021 | -7.89 to -5.18 ms | 1.02640 | Within |
| p95 | 0.8312 to 0.9707 | Within | 0.8261 to 0.9029 | -12 to -7.05 ms | 1.05092 | Control failed |
| Ready | 0.9520 to 0.9679 | Within | 0.9942 to 1.0165 | -10 to +27 ms | 1.04986 | Within |

p95 controls exceeded 1.05 in [control 2](https://github.com/nickna/Conduit/actions/runs/47572414863/job/145838033886) fixed/copy 1.0509.

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47572414863/artifacts/15956897915) | Intel(R) Xeon(R) 6975P-C | 1.03931 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47572414863/artifacts/15957446607) | AMD EPYC 9V45 96-Core Processor | 1.05092 | p95 |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47572414863/artifacts/15958674210) | Intel(R) Xeon(R) 6975P-C | 1.02159 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47572414863/artifacts/15958599525) | AMD EPYC 9V45 96-Core Processor | 1.04986 | None |

## audio-1MiB-c4 on x64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47572418034) recorded `success`. Each process used 2 warmups and 20 measured requests at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 0.9988 to 1.0530 | Control failed | 1.0530 to 1.1237 | +3.94 to +5.21 requests/s | 1.01357 | Within |
| CPU | 0.7881 to 0.9089 | Control failed | 0.8627 to 0.8811 | -6.01 to -2.75 ms/request | 1.03408 | Within |
| Peak | 0.9936 to 1.0017 | Within | 1.0161 to 1.0196 | +4.39 to +5.31 MiB | 1.00862 | Within |
| p50 | 0.9478 to 0.9762 | Control failed | 0.8659 to 1.0034 | -10.8 to +0.118 ms | 1.08134 | Control failed |
| Ready | 0.9561 to 0.9649 | Within | 0.9862 to 1.0128 | -26.5 to +31.4 ms | 1.00431 | Within |

p50 controls exceeded 1.05 in [comparison 1](https://github.com/nickna/Conduit/actions/runs/47572418034/job/145853577050) copy/fixed 1.0813.

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47572418034/artifacts/15957440019) | Intel(R) Xeon(R) 6975P-C | 1.03408 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47572418034/artifacts/15956028932) | Intel(R) Xeon(R) 6975P-C | 1.01357 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47572418034/artifacts/15958792228) | INTEL(R) XEON(R) PLATINUM 8573C | 1.08134 | p50 |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47572418034/artifacts/15957653741) | Intel(R) Xeon(R) 6975P-C | 1.04638 | None |

## audio-8MiB-c4 on ARM64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47572421541) recorded `success`. Each process used 1 warmup and 10 measured requests at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 1.0626 to 1.1239 | Within | 1.0879 to 1.0941 | +0.847 to +0.914 requests/s | 1.03049 | Within |
| CPU | 0.8605 to 0.9028 | Within | 0.8380 to 0.8566 | -32.1 to -28.6 ms/request | 1.02778 | Within |
| Peak | 0.9589 to 0.9900 | Within | 0.9418 to 0.9831 | -22.4 to -6.7 MiB | 1.04525 | Within |
| p50 | 0.9295 to 0.9846 | Control failed | 0.8865 to 0.9480 | -36.1 to -16 ms | 1.06420 | Control failed |
| Ready | 0.9985 to 1.0033 | Within | 1.0197 to 1.0474 | +50.9 to +124 ms | 1.00993 | Within |

p50 controls exceeded 1.05 in [comparison 2](https://github.com/nickna/Conduit/actions/runs/47572421541/job/145857081790) copy/fixed 1.0642.

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47572421541/artifacts/15956304394) | Neoverse-N2 | 1.04525 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47572421541/artifacts/15956952396) | Neoverse-N2 | 1.02778 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47572421541/artifacts/15958882534) | Neoverse-N2 | 1.01780 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47572421541/artifacts/15958966310) | Neoverse-N2 | 1.06420 | p50 |

## pressure-standard-fast on ARM64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47572194788) recorded `success`. Each process used 0 warmups and 1 measured request at concurrency 1.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 1.1203 to 1.1597 | Within | 1.1314 to 1.1710 | +0.0655 to +0.085 requests/s | 1.02682 | Within |
| CPU | 0.7958 to 0.8361 | Within | 0.7980 to 0.8192 | -666 to -583 ms/request | 1.02753 | Within |
| Peak | 0.9818 to 0.9851 | Within | 0.9983 to 1.0002 | -0.559 to +0.0684 MiB | 1.00183 | Within |
| p50 | 0.8598 to 0.8913 | Within | 0.8527 to 0.8826 | -300 to -236 ms | 1.02660 | Within |
| Ready | 0.9955 to 1.0018 | Within | 1.0268 to 1.0397 | +69.6 to +105 ms | 1.00541 | Within |

Each client requested a 65,536-byte receive buffer. Linux reported 131,072 bytes in every process. The client had no artificial read delay.

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47572194788/artifacts/15956086179) | Neoverse-V3 | 1.02590 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47572194788/artifacts/15956491052) | Neoverse-N2 | 1.02753 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47572194788/artifacts/15957832763) | Neoverse-N2 | 1.01287 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47572194788/artifacts/15958451409) | Neoverse-N2 | 1.00757 | None |

See the [additional ARM64 1 MiB audio study](dotnet11-integrated-audio.md) for the separate four-client follow-up to the integrated broad matrix.

## CPU and runtime observations

Each range compares the candidate with both references on one comparison host. Each value is the median of 18 paired differences. CPU and GC pause are Gateway process totals in milliseconds per measured window. Negative values mean less time or fewer compilations. The JIT counters include recompilations.

| Case and host | Target | CPU ms | Compilations | Compilation elapsed ms | GC pause ms |
| --- | --- | --- | --- | --- | --- |
| audio-1MiB-c4 1 | x64 | -120 to -117 | +99.5 to +102 | +32.3 to +39 | -5.36 to -3.85 |
| audio-1MiB-c4 2 | x64 | -55.2 to -55 | -9.5 to -3.5 | -17.3 to -7.37 | -0.58 to +3.2 |
| audio-8MiB-c4 1 | ARM64 | -321 to -297 | -138 to -84 | -62.7 to -60.5 | -4.96 to -1.75 |
| audio-8MiB-c4 2 | ARM64 | -290 to -286 | -116 to -62.5 | -91.8 to -84 | +0.761 to +3.24 |
| chat-json 1 | x64 | -519 to -514 | +255 to +302 | +11.9 to +21.5 | -7 to -3.62 |
| chat-json 2 | x64 | -456 to -449 | -146 to -115 | -166 to -142 | -11.3 to -10.9 |
| pressure-standard-fast 1 | ARM64 | -635 to -583 | -680 to -384 | -154 to -125 | -27.3 to -25.4 |
| pressure-standard-fast 2 | ARM64 | -666 to -615 | -544 to -506 | -156 to -123 | -31.4 to -29.1 |

For compilation counts and elapsed time, subtract the before scrape from the after scrape for `system_runtime_dotnet_jit_compiled_methods` and `system_runtime_dotnet_jit_compilation_time`. Multiply elapsed seconds by 1,000. The two scrapes bracket the primary measurement window. These cumulative counters cannot localize a stall.

## Metrics collection

Every before and after scrape reported the connected source count in `prometheus_net_eventcounteradapter_sources_connected_total`. This gauge records a count. It does not name sources or establish a cause for timing changes.

| Build | Scrapes | Connected sources by number of scrapes |
| --- | ---: | --- |
| fixed | 576 | 4 in 72, 5 in 504 |
| copy | 576 | 4 in 72, 5 in 504 |
| candidate | 288 | 4 in 36, 5 in 252 |

The index preserves the earlier decisions and source changes for context. Each study uses its own controls.

## Fast transfers by CPU model

Each row represents one comparison host running a single transfer per process. Ranges give the paired medians against the fixed reference and its copy on that host. The [previous filter](dotnet11-provider-short.md) and [default dynamic PGO](dotnet11-scrape-short.md) studies used different product settings. The [filtered repeat](dotnet11-filtered-repeat.md) used the same product sources as the previous filtered build with dynamic PGO disabled. The integrated build includes the later batch changes. The index preserves each revision and control result separately.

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
| [Integrated, PGO off 1](https://github.com/nickna/Conduit/actions/runs/47572194788/artifacts/15957832763) | Neoverse-N2 | 1.1314 to 1.1582 | 0.8613 to 0.8826 | 0.8153 to 0.8192 | Valid |
| [Integrated, PGO off 2](https://github.com/nickna/Conduit/actions/runs/47572194788/artifacts/15958451409) | Neoverse-N2 | 1.1552 to 1.1710 | 0.8527 to 0.8640 | 0.7980 to 0.8056 | Valid |

All eight Neoverse-N2 comparisons in this table passed rate and p50 against both references. The Neoverse-V3 comparison with the previous filter missed against the fixed build and passed against the copy. With the revised filter, the earlier Neoverse-V3 comparison missed against both references. The filtered repeat and the integrated run sampled only Neoverse-N2 comparison hosts, leaving the earlier Neoverse-V3 result open. Different hosts and software revisions limit attribution.

## Fast transfer timing

Each process handles one measured stream with 10,000 content chunks and no request warmup. Rate and p50 therefore describe essentially the same transfer. The client records first content when it reads the final byte of the request marker. The last column covers the rest of the transfer and validation. Each range gives paired median differences in milliseconds against the two references. Individual medians need not sum to the median total.

| Host | Full duration | Start to provider observation | Start to first content | After first content |
| --- | --- | --- | --- | --- |
| 1 | -300 to -236 | -81.5 to -71.9 | -74.9 to -70 | -204 to -157 |
| 2 | -288 to -283 | -82.8 to -75.9 | -85.8 to -77 | -205 to -203 |

On both integrated hosts, first content arrived 70 to 86 ms earlier. The remaining interval fell 157 to 205 ms. Full duration fell 236 to 300 ms in the paired medians.

## First requests in Chat

The driver warms the same Gateway with 20 calls, collects a metrics scrape and launches a fresh client for 100 measured calls at concurrency four. Rank by validated duration within each process. The sixth slowest call determines p95. For each build and host, the slowest six calls in 18 processes give 108 observations. The table counts how many of those started among the first four measured calls. It also compares the median of the first four and the median of the following 96 in each process. Both ranges give paired median differences in ms against the two references. The p95 calculation retains all 100 calls.

| Host | First four among slowest six, fixed / copy / candidate | First four difference | Next 96 difference |
| --- | --- | --- | --- |
| 1 | 28 / 26 / 17 | -9.75 to -8.56 | -7.82 to -6.98 |
| 2 | 37 / 28 / 44 | -7.28 to -4.07 | -5.21 to -5.01 |

Chat p95 fell 7.05 to 11.98 ms across the four paired medians. Both comparison hosts passed their p95 controls. Dedicated control 2 had a fixed/copy median of 1.05091648, just above 1.05. That leaves integrated p95 undecided. The earlier independent repeat used a different revision and keeps its own decision.

## Verification and replay

Replay checked 16 original ZIP digests, archived source trees, harness bindings, published files, process order, warmup settings, measurements, metric controls and settlement. Across 720 Gateway processes, 23,580 measured calls and 4,140 warmups settled. Expected cost, logged cost and ledger debits each totaled 9.05850000 USD. Holds, missing known charges and indeterminate spend were zero.

Audio cost 0.00125 USD per call. Chat and pressure cost 0.000075 USD per call. First-content durations were present for 23,580 of 23,580 measured calls. First content is descriptive and separate from completion.

The index includes descriptive counters from the two scrapes. The interval brackets the primary measurement window. Compilation elapsed times can overlap across threads. They do not measure process CPU. These isolated host-published results grant no allocation waiver, package approval or production rollout.

Use Python 3.11 or newer with a clean LF checkout of the [qualification harness](https://github.com/nickna/Conduit/commit/d5a5852bea5ca3b6428d71ad0c912c580ca655f1). Save the [index](dotnet11-integrated-short.json) and one or more original ZIPs in the working directory. Replay checks the block decisions, including failed controls. The additional scrape diagnostics are described in the index.

~~~sh
python scripts/qualification/replay_stream.py --index dotnet11-integrated-short.json PATH_TO_ZIP
~~~
