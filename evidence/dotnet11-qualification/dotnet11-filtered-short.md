# Short Gateway cases with the revised filter and dynamic PGO disabled

Seventeen of 21 decisions were within limits, including CPU, sampled peak and readiness for every case. The two ARM64 fast transfers differed by host on rate and p50. On x64, Chat p95 and audio p50 had favorable or near-equal candidate ratios but failed reference controls. All four decisions remain open.

The [new build](https://github.com/nickna/Conduit/commit/a56a48b4791345b059dd6b633bcd3e1fdd3738c0) keeps the combined provider read. Its [Prometheus EventCounter filter](../../Shared/ConduitLLM.Core/Extensions/PrometheusMetricsEndpointExtensions.cs) excludes `System.Runtime.CompilerServices.AsyncProfilerEventSource` from adapter subscriptions. The [earlier study](dotnet11-provider-short.md) used the previous filter. The new and earlier managed Release Gateway builds both disable dynamic PGO. The [parallel study](dotnet11-scrape-short.md) keeps the new filter and uses the runtime default for dynamic PGO. Each study compares with its own references on independent hosts.

Each comparison uses the [corrected .NET 10 reference](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) and a byte-identical copy on the same native Linux host. The reference uses SDK 10.0.404 and runtime 10.0.15. The candidate uses SDK 11.0.100 and runtime 11.0.0. Only the candidate Gateway sets `System.Runtime.TieredPGO=false`. Every bound runtime configuration matches the corresponding file in the earlier study. The harness does not query effective tier settings or tracing subscriptions in process.

## Decision rules

Each workload and target starts with two independent control hosts. Both must pass the primary CPU control for two comparison jobs to start. The comparisons add the candidate to both references. Each host runs 18 fresh Gateway processes per build in three balanced cycles. Every pair counts. The driver uses a loopback provider and scrapes metrics before and after each measured window.

For each metric, both directional median ratios between references must stay at or below 1.05 in all four blocks. Require candidate rate at least 0.95, process CPU per validated call at most 1.05 and sampled peak working set at most 1.10. For completion percentiles allow the larger of 5% or 2 ms. For readiness allow the larger of 10% or 50 ms. Apply time allowances per pair before taking the median. Use unrounded values.

With valid controls, a metric is within limits if it passes all four comparisons. Four misses count as a repeated miss. Split results, failed controls and missing comparisons stay undecided. Workflow success alone does not decide candidate limits. Candidate ratios divide by the reference. Ranges cover the four paired medians against both references on both comparison hosts. Current differences subtract the reference. Worst control is the largest current directional reference median across available blocks.

Only Chat reaches 100 measured calls per process for a p95 decision. None reaches 1,000 for p99. Smaller tail samples stay descriptive in the index. A fast transfer contributes one duration per process. Its p50 is that single observation. The study keeps the original workloads and request markers, with each case isolated from preceding traffic.

## chat-json on x64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47559380065) recorded `success`. Each process used 20 warmups and 100 measured requests at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 1.0971 to 1.1371 | Within | 1.1028 to 1.2452 | +10.1 to +21.3 requests/s | 1.00985 | Within |
| CPU | 0.8570 to 0.8973 | Within | 0.7655 to 0.8483 | -5.28 to -3.5 ms/request | 1.02528 | Within |
| Peak | 0.9705 to 0.9944 | Within | 0.9596 to 0.9674 | -12.8 to -10.2 MiB | 1.00894 | Within |
| p50 | 0.8197 to 0.8548 | Within | 0.7698 to 0.8828 | -7.94 to -3.45 ms | 1.03146 | Within |
| p95 | 1.1190 to 1.3177 | Control failed | 0.8470 to 1.0032 | -15.8 to +0.279 ms | 1.08811 | Control failed |
| Ready | 0.9452 to 0.9533 | Within | 0.9609 to 0.9969 | -91.7 to -8.73 ms | 1.01626 | Within |

p95 controls exceeded 1.05 in [comparison 2](https://github.com/nickna/Conduit/actions/runs/47559380065/job/145811668057) copy/fixed 1.0881.

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47559380065/artifacts/15951003784) | Intel(R) Xeon(R) 6975P-C | 1.04297 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47559380065/artifacts/15950644173) | AMD EPYC 7763 64-Core Processor | 1.02528 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47559380065/artifacts/15952703790) | AMD EPYC 9V74 80-Core Processor | 1.03146 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47559380065/artifacts/15953457661) | AMD EPYC 7763 64-Core Processor | 1.08811 | p95 |

## audio-8MiB-c4 on x64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47559684116) recorded `success`. Each process used 1 warmup and 10 measured requests at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 0.9282 to 0.9797 | Mixed | 1.1074 to 1.1688 | +1.85 to +2.68 requests/s | 1.02653 | Within |
| CPU | 0.9531 to 1.0130 | Within | 0.8326 to 0.8436 | -20.9 to -18.3 ms/request | 1.04617 | Within |
| Peak | 1.0125 to 1.0388 | Within | 0.9702 to 1.0038 | -11.9 to +1.44 MiB | 1.02722 | Within |
| p50 | 0.8900 to 1.0830 | Mixed | 0.8170 to 0.9288 | -36.3 to -12.7 ms | 1.07237 | Control failed |
| Ready | 0.9358 to 0.9632 | Within | 0.9521 to 0.9674 | -92.4 to -65.8 ms | 1.01483 | Within |

p50 controls exceeded 1.05 in [comparison 1](https://github.com/nickna/Conduit/actions/runs/47559684116/job/145818292381) fixed/copy 1.0724.

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47559684116/artifacts/15950819635) | AMD EPYC 9V45 96-Core Processor | 1.04617 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47559684116/artifacts/15952565284) | INTEL(R) XEON(R) PLATINUM 8573C | 1.01825 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47559684116/artifacts/15953785541) | Intel(R) Xeon(R) 6975P-C | 1.07237 | p50 |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47559684116/artifacts/15954141354) | Intel(R) Xeon(R) 6975P-C | 1.01788 | None |

## audio-1MiB-c1 on ARM64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47559681621) recorded `success`. Each process used 2 warmups and 20 measured requests at concurrency 1.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 0.9494 to 0.9827 | Control failed | 1.0636 to 1.1164 | +1.43 to +2.49 requests/s | 1.03185 | Within |
| CPU | 0.9784 to 1.0121 | Within | 0.8600 to 0.8946 | -9.72 to -6.85 ms/request | 1.02300 | Within |
| Peak | 0.9975 to 1.0061 | Within | 0.9983 to 1.0044 | -0.473 to +1.19 MiB | 1.00209 | Within |
| p50 | 0.9851 to 1.0202 | Control failed | 0.9482 to 0.9697 | -1.95 to -1.03 ms | 1.02662 | Within |
| Ready | 0.9739 to 0.9992 | Within | 0.9708 to 1.0015 | -81.3 to +4 ms | 1.00115 | Within |

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47559681621/artifacts/15952080679) | Neoverse-V3 | 1.00533 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47559681621/artifacts/15950814363) | Neoverse-V3 | 1.00838 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47559681621/artifacts/15953980850) | Neoverse-N2 | 1.03185 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47559681621/artifacts/15953244134) | Neoverse-N2 | 1.02662 | None |

## pressure-standard-fast on ARM64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47559686708) recorded `success`. Each process used 0 warmups and 1 measured request at concurrency 1.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 0.9178 to 1.0953 | Mixed | 0.9308 to 1.1366 | -0.0817 to +0.0649 requests/s | 1.00643 | Mixed |
| CPU | 0.8516 to 0.8735 | Within | 0.8036 to 0.8430 | -651 to -181 ms/request | 1.00939 | Within |
| Peak | 0.9872 to 0.9918 | Within | 0.9843 to 0.9903 | -5.07 to -2.99 MiB | 1.00628 | Within |
| p50 | 0.9107 to 1.0913 | Mixed | 0.8789 to 1.0757 | -256 to +63 ms | 1.00646 | Mixed |
| Ready | 0.9420 to 0.9818 | Within | 0.9826 to 0.9994 | -49.8 to -0.877 ms | 1.00228 | Within |

Each client requested a 65,536-byte receive buffer. Linux reported 131,072 bytes in every process. The client had no artificial read delay.

Rate missed in comparison 2/fixed (0.9308, -0.0817 requests/s), 2/copy (0.9345, -0.0771 requests/s). p50 missed in comparison 2/fixed (1.0757, +63 ms), 2/copy (1.0720, +60 ms).

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47559686708/artifacts/15951716029) | Neoverse-V3 | 1.00939 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47559686708/artifacts/15951483948) | Neoverse-N2 | 1.00734 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47559686708/artifacts/15953627703) | Neoverse-N2 | 1.00926 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47559686708/artifacts/15953018456) | Neoverse-V3 | 1.00628 | None |

## CPU and runtime observations

Each range compares the candidate with both references on one comparison host. Each value is the median of 18 paired differences. CPU and GC pause are Gateway process totals in milliseconds per measured window. Negative values mean less time or fewer compilations. The JIT counters include recompilations.

| Case and host | Target | CPU ms | Compilations | Compilation elapsed ms | GC pause ms |
| --- | --- | --- | --- | --- | --- |
| audio-1MiB-c1 1 | ARM64 | -194 to -178 | -228 to -80 | -72.7 to -64.9 | -7.27 to -4.93 |
| audio-1MiB-c1 2 | ARM64 | -150 to -137 | -174 to -7.5 | -54.4 to -28.5 | -1.42 to +5.36 |
| audio-8MiB-c4 1 | x64 | -208 to -183 | -33.5 to +8.5 | -67.4 to -36 | -6.26 to -3.82 |
| audio-8MiB-c4 2 | x64 | -209 to -200 | -380 to -331 | -99.5 to -84.2 | -4.12 to -2.51 |
| chat-json 1 | x64 | -351 to -350 | +265 to +318 | -13.4 to +29 | -9.33 to -3.48 |
| chat-json 2 | x64 | -528 to -513 | -3 to +52.5 | -50.3 to +0.277 | -3.79 to -0.88 |
| pressure-standard-fast 1 | ARM64 | -651 to -582 | -657 to -588 | -213 to -197 | -29.5 to -29 |
| pressure-standard-fast 2 | ARM64 | -184 to -181 | -436 to -246 | -20.8 to -10.5 | -21.7 to -17.3 |

For compilation counts and elapsed time, subtract the before scrape from the after scrape for `system_runtime_dotnet_jit_compiled_methods` and `system_runtime_dotnet_jit_compilation_time`. Multiply elapsed seconds by 1,000. The two scrapes bracket the primary measurement window. These cumulative counters cannot localize a stall.

## Metrics collection

Every before and after scrape reported the connected source count in `prometheus_net_eventcounteradapter_sources_connected_total`. This gauge records a count. It does not name sources or establish a cause for timing changes.

| Build | Scrapes | Connected sources by number of scrapes |
| --- | ---: | --- |
| fixed | 576 | 4 in 72, 5 in 504 |
| copy | 576 | 4 in 72, 5 in 504 |
| candidate | 288 | 4 in 36, 5 in 252 |

The index includes the [parallel results](dotnet11-scrape-short.md) for context. Removing the candidate Gateway override reproduces its parallel runtime configuration. Every other bound runtime configuration matches between the two filtered studies. Each study retains its own controls and decisions.

## Fast transfer timing

Each process handles one measured stream with 10,000 content chunks and no request warmup. Rate and p50 therefore describe essentially the same transfer. The client records first content when it reads the final byte of the request marker. The last column covers the rest of the transfer and validation. Each range gives paired median differences in milliseconds against the two references. Individual medians need not sum to the median total.

| Host | Full duration | Start to provider observation | Start to first content | After first content |
| --- | --- | --- | --- | --- |
| 1 | -256 to -242 | -85.2 to -77.4 | -79.5 to -78.3 | -191 to -178 |
| 2 | +60 to +63 | -35.7 to -34 | -32.5 to -27.1 | +97.6 to +98.9 |

First content arrived earlier on both hosts. On the Neoverse-N2 host the client also finished sooner. On the Neoverse-V3 host the interval from first content to the last body read grew 108 to 110 ms. The provider interval from first content write to final flush grew 91 to 104 ms. The client made roughly 5,000 fewer body reads. These intervals overlap, so the timings cannot identify a bottleneck. One comparison host per CPU model cannot establish a hardware effect.

## First requests in Chat

The driver warms the same Gateway with 20 calls, collects a metrics scrape and launches a fresh client for 100 measured calls at concurrency four. Rank by validated duration within each process. The sixth slowest call determines p95. For each build and host, the slowest six calls in 18 processes give 108 observations. The table counts how many of those started among the first four measured calls. It also compares the median of the first four and the median of the following 96 in each process. Both ranges give paired median differences in ms against the two references. The p95 calculation retains all 100 calls.

| Host | First four among slowest six, fixed / copy / candidate | First four difference | Next 96 difference |
| --- | --- | --- | --- |
| 1 | 62 / 65 / 62 | -13.3 to -13.1 | -4.03 to -3.62 |
| 2 | 71 / 55 / 60 | -4.97 to -3.35 | -7.62 to -6.6 |

In the [earlier Chat comparisons](dotnet11-provider-chat-threshold.md), the first four calls added 26 to 33 ms in the original and 38 to 40 ms in the repeat. Both runs used the previous filter. Here, the median fell 3.35 to 13.27 ms for the first four and 3.62 to 7.62 ms for the following 96. All four p95 ratios were within the numeric allowance, but the 1.08811 copy/fixed ratio in comparison 2 leaves p95 undecided. The two studies ran on different hosts.

See the [independent repeat](dotnet11-filtered-repeat.md) for the later build. It checks Chat and the fast transfer with fresh controls. These decisions remain unchanged.

## Verification and replay

Replay checked 16 original ZIP digests, archived source trees, harness bindings, published files, process order, measurements, metric controls and settlement. Across 720 Gateway processes, 23,580 measured calls and 4,140 warmups settled. Expected cost, logged cost and ledger debits each totaled 9.05850000 USD. Holds, missing known charges and indeterminate spend were zero.

Audio cost 0.00125 USD per call. Chat and pressure cost 0.000075 USD per call. First-content durations were present for 23,580 of 23,580 measured calls. First content is descriptive and separate from completion.

The index includes descriptive counters from the two scrapes. The interval brackets the primary measurement window. Compilation elapsed times can overlap across threads. They do not measure process CPU. These isolated host-published results grant no allocation waiver, package approval or production rollout.

Use Python 3.11 or newer with a clean LF checkout of the [qualification harness](https://github.com/nickna/Conduit/commit/e6f0ba205750b620195840225b13a104eae9316a). Save the [index](dotnet11-filtered-short.json) and one or more original ZIPs in the working directory. Replay checks the block decisions, including failed controls. The additional scrape diagnostics are described in the index.

~~~sh
python scripts/qualification/replay_stream.py --index dotnet11-filtered-short.json PATH_TO_ZIP
~~~
