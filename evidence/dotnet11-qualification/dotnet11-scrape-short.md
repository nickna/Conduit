# Short Gateway cases with the revised metrics filter

Twenty of 21 metric decisions were within limits. Both audio cases and the ARM64 fast transfer passed every eligible check. Chat p95 fell against both references on both hosts, but one pair of identical references differed by 5.62%. That leaves p95 undecided under the 5% control limit.

The [new build](https://github.com/nickna/Conduit/commit/e6f0ba205750b620195840225b13a104eae9316a) keeps the combined provider read. Its [Prometheus EventCounter filter](../../Shared/ConduitLLM.Core/Extensions/PrometheusMetricsEndpointExtensions.cs) excludes `System.Runtime.CompilerServices.AsyncProfilerEventSource` from adapter subscriptions. The managed Release Gateway also returns to the runtime default for dynamic PGO. The [earlier study](dotnet11-provider-short.md) disabled dynamic PGO and used the previous filter. These trials differ in both settings and use different hosts. Their ratios cannot isolate either change.

Each comparison uses the [corrected .NET 10 reference](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) and a byte-identical copy on the same native Linux host. The reference uses SDK 10.0.404 and runtime 10.0.15. The candidate uses SDK 11.0.100 and runtime 11.0.0. Removing the old Gateway `System.Runtime.TieredPGO=false` setting reproduces the new runtime configuration. All other bound runtime configurations match the earlier study. The harness does not query effective tier settings or tracing subscriptions in process.

## Decision rules

Each workload and target starts with two independent control hosts. Both must pass the primary CPU control for two comparison jobs to start. The comparisons add the candidate to both references. Each host runs 18 fresh Gateway processes per build in three balanced cycles. Every pair counts. The driver uses a loopback provider and scrapes metrics before and after each measured window.

For each metric, both directional median ratios between references must stay at or below 1.05 in all four blocks. Require candidate rate at least 0.95, process CPU per validated call at most 1.05 and sampled peak working set at most 1.10. For completion percentiles allow the larger of 5% or 2 ms. For readiness allow the larger of 10% or 50 ms. Apply time allowances per pair before taking the median. Use unrounded values.

With valid controls, a metric is within limits if it passes all four comparisons. Four misses count as a repeated miss. Split results, failed controls and missing comparisons stay undecided. Workflow success alone does not decide candidate limits. Candidate ratios divide by the reference. Ranges cover the four paired medians against both references on both comparison hosts. Current differences subtract the reference. Worst control is the largest current directional reference median across available blocks.

Only Chat reaches 100 measured calls per process for a p95 decision. None reaches 1,000 for p99. Smaller tail samples stay descriptive in the index. A fast transfer contributes one duration per process. Its p50 is that single observation. The study keeps the original workloads and request markers, with each case isolated from preceding traffic.

## chat-json on x64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47553756843) recorded `success`. Each process used 20 warmups and 100 measured requests at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 1.0971 to 1.1371 | Within | 1.0838 to 1.1200 | +8.63 to +12.2 requests/s | 1.01314 | Within |
| CPU | 0.8570 to 0.8973 | Within | 0.8719 to 0.8910 | -2.81 to -2.41 ms/request | 1.02361 | Within |
| Peak | 0.9705 to 0.9944 | Within | 0.9754 to 0.9988 | -7.8 to -0.371 MiB | 1.00267 | Within |
| p50 | 0.8197 to 0.8548 | Within | 0.8715 to 0.9436 | -3.92 to -1.56 ms | 1.01461 | Within |
| p95 | 1.1190 to 1.3177 | Control failed | 0.8954 to 0.9876 | -7.78 to -0.875 ms | 1.05618 | Control failed |
| Ready | 0.9452 to 0.9533 | Within | 1.0137 to 1.0363 | +26 to +81.8 ms | 1.00344 | Within |

p95 controls exceeded 1.05 in [comparison 2](https://github.com/nickna/Conduit/actions/runs/47553756843/job/145786191408) fixed/copy 1.0562.

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47553756843/artifacts/15948345418) | INTEL(R) XEON(R) PLATINUM 8573C | 1.02361 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47553756843/artifacts/15947712925) | Intel(R) Xeon(R) 6975P-C | 1.03470 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47553756843/artifacts/15949934871) | Intel(R) Xeon(R) 6975P-C | 1.01060 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47553756843/artifacts/15950765132) | AMD EPYC 9V74 80-Core Processor | 1.05618 | p95 |

## audio-8MiB-c4 on x64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47554050301) recorded `success`. Each process used 1 warmups and 10 measured requests at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 0.9282 to 0.9797 | Mixed | 0.9961 to 1.0552 | -0.06 to +0.996 requests/s | 1.01766 | Within |
| CPU | 0.9531 to 1.0130 | Within | 0.8968 to 1.0041 | -10.9 to +0.482 ms/request | 1.02236 | Within |
| Peak | 1.0125 to 1.0388 | Within | 0.9510 to 1.0057 | -19.5 to +2.2 MiB | 1.04679 | Within |
| p50 | 0.8900 to 1.0830 | Mixed | 0.9682 to 1.0072 | -5.56 to +1.16 ms | 1.04496 | Within |
| Ready | 0.9358 to 0.9632 | Within | 1.0123 to 1.0153 | +23.4 to +30.2 ms | 1.00247 | Within |

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47554050301/artifacts/15949030582) | Intel(R) Xeon(R) 6975P-C | 1.04679 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47554050301/artifacts/15947499630) | Intel(R) Xeon(R) 6975P-C | 1.04307 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47554050301/artifacts/15950227936) | Intel(R) Xeon(R) 6975P-C | 1.01204 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47554050301/artifacts/15950443276) | Intel(R) Xeon(R) 6975P-C | 1.01444 | None |

## audio-1MiB-c1 on ARM64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47554048007) recorded `success`. Each process used 2 warmups and 20 measured requests at concurrency 1.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 0.9494 to 0.9827 | Control failed | 0.9988 to 1.0434 | -0.028 to +0.994 requests/s | 1.03306 | Within |
| CPU | 0.9784 to 1.0121 | Within | 0.9205 to 0.9822 | -5.81 to -1.1 ms/request | 1.04681 | Within |
| Peak | 0.9975 to 1.0061 | Within | 1.0228 to 1.0276 | +6.16 to +7.49 MiB | 1.00300 | Within |
| p50 | 0.9851 to 1.0202 | Control failed | 0.9768 to 1.0066 | -0.809 to +0.229 ms | 1.04427 | Within |
| Ready | 0.9739 to 0.9992 | Within | 1.0353 to 1.0411 | +94.7 to +108 ms | 1.00476 | Within |

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47554048007/artifacts/15948489698) | Neoverse-N2 | 1.03231 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47554048007/artifacts/15947829235) | Neoverse-V3 | 1.01587 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47554048007/artifacts/15951785941) | Neoverse-N2 | 1.01484 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47554048007/artifacts/15951875453) | Neoverse-N2 | 1.04681 | None |

## pressure-standard-fast on ARM64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47554052415) recorded `success`. Each process used 0 warmups and 1 measured request at concurrency 1.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 0.9178 to 1.0953 | Mixed | 1.0415 to 1.0657 | +0.0196 to +0.0324 requests/s | 1.02547 | Within |
| CPU | 0.8516 to 0.8735 | Within | 0.8860 to 0.9232 | -360 to -258 ms/request | 1.01926 | Within |
| Peak | 0.9872 to 0.9918 | Within | 1.0079 to 1.0093 | +2.52 to +3.03 MiB | 1.00079 | Within |
| p50 | 0.9107 to 1.0913 | Mixed | 0.9374 to 0.9601 | -131 to -83.5 ms | 1.02576 | Within |
| Ready | 0.9420 to 0.9818 | Within | 1.0353 to 1.0417 | +97.1 to +108 ms | 1.00576 | Within |

Each client requested a 65,536-byte receive buffer. Linux reported 131,072 bytes in every process. The client had no artificial read delay.

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47554052415/artifacts/15949650324) | Neoverse-N2 | 1.02162 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47554052415/artifacts/15949510878) | Neoverse-N2 | 1.00637 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47554052415/artifacts/15951616187) | Neoverse-N2 | 1.01384 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47554052415/artifacts/15952010562) | Neoverse-N2 | 1.02576 | None |

## CPU and runtime observations

Each range compares the candidate with both references on one comparison host. Each value is the median of 18 paired differences. CPU and GC pause are Gateway process totals in milliseconds per measured window. Negative values mean less time or fewer compilations. The JIT counters include recompilations.

| Case and host | Target | CPU ms | Compilations | Compilation elapsed ms | GC pause ms |
| --- | --- | --- | --- | --- | --- |
| audio-1MiB-c1 1 | ARM64 | -116 to -92.3 | -450 to -202 | -43.5 to -32.9 | -4.87 to -3.68 |
| audio-1MiB-c1 2 | ARM64 | -59.7 to -22 | -104 to -74 | +28.6 to +31.5 | -7.91 to -1.25 |
| audio-8MiB-c4 1 | x64 | -109 to -106 | -82.5 to -76.5 | -12 to -11.1 | -6.89 to -2.07 |
| audio-8MiB-c4 2 | x64 | -6.11 to +4.82 | +33 to +64 | +14.9 to +32.6 | -0.566 to +0.0015 |
| chat-json 1 | x64 | -257 to -241 | +91.5 to +132 | +101 to +126 | -11.9 to -1.78 |
| chat-json 2 | x64 | -281 to -280 | +78 to +106 | +23.7 to +31.9 | -3.3 to -1.34 |
| pressure-standard-fast 1 | ARM64 | -360 to -258 | -650 to -618 | -89.4 to -79 | -28.4 to -28.3 |
| pressure-standard-fast 2 | ARM64 | -340 to -318 | -660 to -407 | -59.6 to +12.6 | -26.5 to -23.1 |

For compilation counts and elapsed time, subtract the before scrape from the after scrape for `system_runtime_dotnet_jit_compiled_methods` and `system_runtime_dotnet_jit_compilation_time`. Multiply elapsed seconds by 1,000. The two scrapes bracket the primary measurement window. These cumulative counters cannot localize a stall.

## First requests in Chat

The driver warms the same Gateway with 20 calls, collects a metrics scrape and launches a fresh client for 100 measured calls at concurrency four. Rank by validated duration within each process. The sixth slowest call determines p95. For each build and host, the slowest six calls in 18 processes give 108 observations. The table counts how many of those started among the first four measured calls. It also compares the median of the first four and the median of the following 96 in each process. Both ranges give paired median differences in ms against the two references. The p95 calculation retains all 100 calls.

| Host | First four among slowest six, fixed / copy / candidate | First four difference | Next 96 difference |
| --- | --- | --- | --- |
| 1 | 27 / 35 / 26 | -5.48 to -4.58 | -3.87 to -3.42 |
| 2 | 71 / 70 / 64 | -6.24 to -4.34 | -2.48 to -1.97 |

In the [earlier Chat comparisons](dotnet11-provider-chat-threshold.md), the first four calls added 26–33 ms in the original and 38–40 ms in the repeat. With the revised filter and default dynamic PGO, their paired median fell 4.3–6.2 ms. The median among the next 96 fell 2.0–3.9 ms. All four p95 differences favored the candidate, down 0.88–7.78 ms. Comparison 2 failed its p95 control, so this remains descriptive. Across each 100-call window, Gateway CPU fell 241–281 ms even as compilation elapsed time rose 24–126 ms.

## Verification and replay

Replay checked 16 original ZIP digests, archived source trees, harness bindings, published files, process order, measurements, metric controls and settlement. Across 720 Gateway processes, 23,580 measured calls and 4,140 warmups settled. Expected cost, logged cost and ledger debits each totaled 9.05850000 USD. Holds, missing known charges and indeterminate spend were zero.

Audio cost 0.00125 USD per call. Chat and pressure cost 0.000075 USD per call. First-content durations were present for 23,580 of 23,580 measured calls. First content is descriptive and separate from completion.

The index includes descriptive counters from the two scrapes. The interval brackets the primary measurement window. Compilation elapsed times can overlap across threads. They do not measure process CPU. These isolated host-published results grant no allocation waiver, package approval or production rollout.

Use Python 3.11 or newer with a clean LF checkout of the [measured revision](https://github.com/nickna/Conduit/commit/e6f0ba205750b620195840225b13a104eae9316a). Save the [index](dotnet11-scrape-short.json) and one or more original ZIPs in the working directory. Replay checks the block decisions, including failed controls. The additional scrape diagnostics are described in the index.

~~~sh
python scripts/qualification/replay_stream.py --index dotnet11-scrape-short.json PATH_TO_ZIP
~~~
