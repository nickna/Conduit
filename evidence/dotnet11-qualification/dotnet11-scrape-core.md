# Responses and streamed tool calls with the revised metrics filter

All 28 metric decisions were within limits on native x64 and ARM64. Against .NET 10, Responses throughput rose 12.6% to 20.2% and streamed tool throughput rose 6.3% to 8.6%. CPU per validated request fell 11.7% to 20.9% across both workloads. The earlier build had larger throughput gains against its own references.

The [new build](https://github.com/nickna/Conduit/commit/e6f0ba205750b620195840225b13a104eae9316a) keeps the combined provider read. Its [Prometheus EventCounter filter](../../Shared/ConduitLLM.Core/Extensions/PrometheusMetricsEndpointExtensions.cs) excludes `System.Runtime.CompilerServices.AsyncProfilerEventSource` from adapter subscriptions. The managed Release Gateway also returns to the runtime default for dynamic PGO. The [earlier study](dotnet11-provider-core.md) disabled dynamic PGO and used the previous filter. These trials differ in both settings and use different hosts. Their ratios cannot isolate either change.

Each comparison uses the [corrected .NET 10 reference](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) and a byte-identical copy on the same native Linux host. The reference uses SDK 10.0.404 and runtime 10.0.15. The candidate uses SDK 11.0.100 and runtime 11.0.0. Removing the old Gateway `System.Runtime.TieredPGO=false` setting reproduces the new runtime configuration. All other bound runtime configurations match the earlier study. The harness does not query effective tier settings or tracing subscriptions in process.

## Decision rules

Each workload and target starts with two independent control hosts. Both must pass the primary rate control for two comparison jobs to start. The comparisons add the candidate to both references. Each host runs 18 fresh Gateway processes per build in three balanced cycles. Every pair counts. The driver uses a loopback provider and scrapes metrics before and after each measured window.

For each metric, both directional median ratios between references must stay at or below 1.05 in all four blocks. Require candidate rate at least 0.95, process CPU per validated call at most 1.05 and sampled peak working set at most 1.10. For completion percentiles allow the larger of 5% or 2 ms. For readiness allow the larger of 10% or 50 ms. Apply time allowances per pair before taking the median. Use unrounded values.

With valid controls, a metric is within limits if it passes all four comparisons. Four misses count as a repeated miss. Split results, failed controls and missing comparisons stay undecided. Workflow success alone does not decide candidate limits. Candidate ratios divide by the reference. Ranges cover the four paired medians against both references on both comparison hosts. Current differences subtract the reference. Worst control is the largest current directional reference median across available blocks.

## Responses JSON on x64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47554043436) recorded `success`. Each process used 100 warmups and 1,000 measured requests at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 1.2660 to 1.3467 | Within | 1.1787 to 1.2016 | +29.2 to +31.8 requests/s | 1.01625 | Within |
| CPU | 0.6344 to 0.7180 | Within | 0.7908 to 0.8094 | -3.01 to -2.66 ms/request | 1.00911 | Within |
| Peak | 1.0171 to 1.0305 | Within | 1.0221 to 1.0241 | +7.19 to +7.79 MiB | 1.00331 | Within |
| p50 | 0.7063 to 0.7503 | Within | 0.8097 to 0.8381 | -4.44 to -3.58 ms | 1.01632 | Within |
| p95 | 0.8429 to 0.8819 | Within | 0.8812 to 0.9004 | -4.43 to -3.65 ms | 1.03415 | Within |
| p99 | 0.8145 to 0.9474 | Within | 0.9234 to 0.9418 | -4.99 to -3.8 ms | 1.02520 | Within |
| Ready | 0.9714 to 1.0014 | Within | 1.0101 to 1.0336 | +19.3 to +64.4 ms | 1.00528 | Within |

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47554043436/artifacts/15948858617) | AMD EPYC 7763 64-Core Processor | 1.03306 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47554043436/artifacts/15948089705) | Intel(R) Xeon(R) 6975P-C | 1.01904 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47554043436/artifacts/15952050106) | Intel(R) Xeon(R) 6975P-C | 1.03415 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47554043436/artifacts/15951407567) | Intel(R) Xeon(R) 6975P-C | 1.02520 | None |

## Responses JSON on ARM64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47554043436) recorded `success`. Each process used 100 warmups and 1,000 measured requests at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 1.2823 to 1.2961 | Within | 1.1259 to 1.1398 | +17.7 to +27.8 requests/s | 1.00576 | Within |
| CPU | 0.6867 to 0.6967 | Within | 0.8302 to 0.8412 | -3.08 to -1.64 ms/request | 1.00499 | Within |
| Peak | 1.0092 to 1.0172 | Within | 1.0176 to 1.0323 | +6 to +10.8 MiB | 1.00564 | Within |
| p50 | 0.7472 to 0.7569 | Within | 0.8645 to 0.8757 | -4.02 to -2.13 ms | 1.00858 | Within |
| p95 | 0.8287 to 0.8473 | Within | 0.8953 to 0.9214 | -4.42 to -2.07 ms | 1.01153 | Within |
| p99 | 0.8023 to 0.8430 | Within | 0.9473 to 0.9903 | -3.82 to -0.425 ms | 1.01754 | Within |
| Ready | 0.9671 to 1.0017 | Within | 1.0098 to 1.0392 | +14.4 to +106 ms | 1.00235 | Within |

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47554043436/artifacts/15948971127) | Neoverse-N2 | 1.01754 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47554043436/artifacts/15948832402) | Neoverse-V3 | 1.01153 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47554043436/artifacts/15950644739) | Neoverse-N2 | 1.00858 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47554043436/artifacts/15951004139) | Neoverse-V3 | 1.01475 | None |

## Standard streamed tool calls on x64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47554045692) recorded `success`. Each process used 100 warmups and 1,000 measured requests at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 1.1681 to 1.2170 | Within | 1.0649 to 1.0859 | +5.69 to +6.43 requests/s | 1.00510 | Within |
| CPU | 0.6337 to 0.7247 | Within | 0.8003 to 0.8677 | -5.42 to -2.57 ms/request | 1.00652 | Within |
| Peak | 1.0108 to 1.0270 | Within | 1.0148 to 1.0291 | +4.91 to +9.62 MiB | 1.00305 | Within |
| p50 | 0.8051 to 0.8413 | Within | 0.9128 to 0.9358 | -4.43 to -2.64 ms | 1.00419 | Within |
| p95 | 0.8691 to 0.9011 | Within | 0.9342 to 0.9708 | -4.54 to -1.55 ms | 1.01983 | Within |
| p99 | 0.8292 to 0.8686 | Within | 0.9619 to 0.9851 | -4.07 to -1.6 ms | 1.01610 | Within |
| Ready | 0.9495 to 0.9880 | Within | 1.0150 to 1.0394 | +28.6 to +114 ms | 1.00273 | Within |

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47554045692/artifacts/15948089735) | AMD EPYC 9V45 96-Core Processor | 1.01983 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47554045692/artifacts/15949575546) | AMD EPYC 7763 64-Core Processor | 1.01610 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47554045692/artifacts/15951138502) | AMD EPYC 7763 64-Core Processor | 1.01483 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47554045692/artifacts/15950898722) | Intel(R) Xeon(R) 6975P-C | 1.00652 | None |

## Standard streamed tool calls on ARM64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47554045692) recorded `success`. Each process used 100 warmups and 1,000 measured requests at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 1.1685 to 1.1932 | Within | 1.0626 to 1.0774 | +4.64 to +6.03 requests/s | 1.00800 | Within |
| CPU | 0.7261 to 0.7323 | Within | 0.8628 to 0.8825 | -3.47 to -3.31 ms/request | 1.01099 | Within |
| Peak | 1.0056 to 1.0152 | Within | 1.0191 to 1.0292 | +6.71 to +10.2 MiB | 1.01863 | Within |
| p50 | 0.8307 to 0.8434 | Within | 0.9265 to 0.9327 | -3.95 to -3.4 ms | 1.01343 | Within |
| p95 | 0.8661 to 0.8807 | Within | 0.9256 to 0.9475 | -4.6 to -3.42 ms | 1.01466 | Within |
| p99 | 0.8051 to 0.8341 | Within | 0.9574 to 0.9836 | -4.22 to -1.64 ms | 1.02282 | Within |
| Ready | 0.9927 to 0.9978 | Within | 1.0179 to 1.0409 | +49.5 to +109 ms | 1.01008 | Within |

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47554045692/artifacts/15948681860) | Neoverse-N2 | 1.01099 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47554045692/artifacts/15948484474) | Neoverse-V3 | 1.01343 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47554045692/artifacts/15951725679) | Neoverse-N2 | 1.02282 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47554045692/artifacts/15951531030) | Neoverse-N2 | 1.01863 | None |

## CPU and runtime observations

Each range compares the candidate with both references on one comparison host. Each value is the median of 18 paired differences. CPU and GC pause are Gateway process totals in milliseconds per measured window. Negative values mean less time or fewer compilations. The JIT counters include recompilations.

| Case and host | Target | CPU ms | Compilations | Compilation elapsed ms | GC pause ms |
| --- | --- | --- | --- | --- | --- |
| Responses JSON 1 | ARM64 | -3.08e+03 to -3.05e+03 | -2.18e+03 to -1.77e+03 | -238 to -186 | -30.3 to -27.9 |
| Responses JSON 2 | ARM64 | -1.71e+03 to -1.64e+03 | -1.15e+03 to -878 | -88.8 to -42.4 | -25.1 to -21.9 |
| Responses JSON 1 | x64 | -3.01e+03 to -2.99e+03 | -1.78e+03 to -1.63e+03 | -384 to -311 | -30.4 to -27.5 |
| Responses JSON 2 | x64 | -2.85e+03 to -2.66e+03 | -1.31e+03 to -1.12e+03 | -210 to -160 | -30.9 to -28.9 |
| Standard streamed tool calls 1 | ARM64 | -3.33e+03 to -3.33e+03 | -2.06e+03 to -2.02e+03 | -531 to -502 | -39.4 to -31.6 |
| Standard streamed tool calls 2 | ARM64 | -3.47e+03 to -3.31e+03 | -2.5e+03 to -2.32e+03 | -682 to -436 | -35.9 to -32.2 |
| Standard streamed tool calls 1 | x64 | -5.42e+03 to -5.27e+03 | -3.7e+03 to -3.13e+03 | -526 to -491 | -34.5 to -23.1 |
| Standard streamed tool calls 2 | x64 | -2.67e+03 to -2.57e+03 | -2.97e+03 to -2.77e+03 | -234 to -223 | -28 to -11.1 |

For compilation counts and elapsed time, subtract the before scrape from the after scrape for `system_runtime_dotnet_jit_compiled_methods` and `system_runtime_dotnet_jit_compilation_time`. Multiply elapsed seconds by 1,000. The two scrapes bracket the primary measurement window. These cumulative counters cannot localize a stall.

## Verification and replay

Replay checked 16 original ZIP digests, archived source trees, harness bindings, published files, process order, measurements, metric controls and settlement. Across 720 Gateway processes, 720,000 measured calls and 72,000 warmups settled. Expected cost, logged cost and ledger debits each totaled 59.40000000 USD. Holds, missing known charges and indeterminate spend were zero.

The index includes descriptive counters from the two scrapes. The interval brackets the primary measurement window. Compilation elapsed times can overlap across threads. They do not measure process CPU. These isolated host-published results grant no allocation waiver, package approval or production rollout.

Use Python 3.11 or newer with a clean LF checkout of the [measured revision](https://github.com/nickna/Conduit/commit/e6f0ba205750b620195840225b13a104eae9316a). Save the [index](dotnet11-scrape-core.json) and one or more original ZIPs in the working directory. Replay checks the block decisions, including failed controls. The additional scrape diagnostics are described in the index.

~~~sh
python scripts/qualification/replay_stream.py --index dotnet11-scrape-core.json PATH_TO_ZIP
~~~
