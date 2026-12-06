# Responses and streamed tool calls with the revised filter and dynamic PGO disabled

All 28 metric decisions were within limits on native x64 and ARM64. The largest reference ratio was 1.03191. Against .NET 10, Responses throughput rose 34.4% to 39.1% and streamed tool throughput rose 19.4% to 20.5%. CPU per validated request fell 27.1% to 40.4% across the two workloads. Every p95 and p99 comparison favored the candidate.

The [new build](https://github.com/nickna/Conduit/commit/a56a48b4791345b059dd6b633bcd3e1fdd3738c0) keeps the combined provider read. Its [Prometheus EventCounter filter](../../Shared/ConduitLLM.Core/Extensions/PrometheusMetricsEndpointExtensions.cs) excludes `System.Runtime.CompilerServices.AsyncProfilerEventSource` from adapter subscriptions. The [earlier study](dotnet11-provider-core.md) used the previous filter. The new and earlier managed Release Gateway builds both disable dynamic PGO. The [parallel study](dotnet11-scrape-core.md) keeps the new filter and uses the runtime default for dynamic PGO. Each study compares with its own references on independent hosts.

Each comparison uses the [corrected .NET 10 reference](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) and a byte-identical copy on the same native Linux host. The reference uses SDK 10.0.404 and runtime 10.0.15. The candidate uses SDK 11.0.100 and runtime 11.0.0. Only the candidate Gateway sets `System.Runtime.TieredPGO=false`. Every bound runtime configuration matches the corresponding file in the earlier study. The harness does not query effective tier settings or tracing subscriptions in process.

## Decision rules

Each workload and target starts with two independent control hosts. Both must pass the primary rate control for two comparison jobs to start. The comparisons add the candidate to both references. Each host runs 18 fresh Gateway processes per build in three balanced cycles. Every pair counts. The driver uses a loopback provider and scrapes metrics before and after each measured window.

For each metric, both directional median ratios between references must stay at or below 1.05 in all four blocks. Require candidate rate at least 0.95, process CPU per validated call at most 1.05 and sampled peak working set at most 1.10. For completion percentiles allow the larger of 5% or 2 ms. For readiness allow the larger of 10% or 50 ms. Apply time allowances per pair before taking the median. Use unrounded values.

With valid controls, a metric is within limits if it passes all four comparisons. Four misses count as a repeated miss. Split results, failed controls and missing comparisons stay undecided. Workflow success alone does not decide candidate limits. Candidate ratios divide by the reference. Ranges cover the four paired medians against both references on both comparison hosts. Current differences subtract the reference. Worst control is the largest current directional reference median across available blocks.

## Responses JSON on x64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47559676679) recorded `success`. Each process used 100 warmups and 1,000 measured requests at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 1.2660 to 1.3467 | Within | 1.3441 to 1.3910 | +46.8 to +58.3 requests/s | 1.00482 | Within |
| CPU | 0.6344 to 0.7180 | Within | 0.5961 to 0.6673 | -7.77 to -4.63 ms/request | 1.00318 | Within |
| Peak | 1.0171 to 1.0305 | Within | 1.0109 to 1.0188 | +3.57 to +6.12 MiB | 1.00406 | Within |
| p50 | 0.7063 to 0.7503 | Within | 0.6824 to 0.7228 | -9.81 to -6.2 ms | 1.00801 | Within |
| p95 | 0.8429 to 0.8819 | Within | 0.8073 to 0.8399 | -9.38 to -5.78 ms | 1.02094 | Within |
| p99 | 0.8145 to 0.9474 | Within | 0.7889 to 0.8055 | -18 to -12.2 ms | 1.01128 | Within |
| Ready | 0.9714 to 1.0014 | Within | 0.9540 to 0.9868 | -87.3 to -37.2 ms | 1.00404 | Within |

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47559676679/artifacts/15952585171) | AMD EPYC 9V74 80-Core Processor | 1.01037 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47559676679/artifacts/15952270762) | AMD EPYC 9V74 80-Core Processor | 1.01102 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47559676679/artifacts/15953244145) | AMD EPYC 7763 64-Core Processor | 1.02094 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47559676679/artifacts/15954075302) | Intel(R) Xeon(R) 6975P-C | 1.01128 | None |

## Responses JSON on ARM64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47559676679) recorded `success`. Each process used 100 warmups and 1,000 measured requests at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 1.2823 to 1.2961 | Within | 1.3471 to 1.3711 | +45.5 to +47 requests/s | 1.01183 | Within |
| CPU | 0.6867 to 0.6967 | Within | 0.6313 to 0.6388 | -6.93 to -6.23 ms/request | 1.01258 | Within |
| Peak | 1.0092 to 1.0172 | Within | 1.0012 to 1.0136 | +0.408 to +4.56 MiB | 1.00439 | Within |
| p50 | 0.7472 to 0.7569 | Within | 0.7084 to 0.7273 | -8.96 to -7.49 ms | 1.01033 | Within |
| p95 | 0.8287 to 0.8473 | Within | 0.7907 to 0.8063 | -8.81 to -7.83 ms | 1.02586 | Within |
| p99 | 0.8023 to 0.8430 | Within | 0.8045 to 0.8215 | -14.6 to -13.1 ms | 1.01173 | Within |
| Ready | 0.9671 to 1.0017 | Within | 0.9840 to 0.9987 | -44 to -3.41 ms | 1.00549 | Within |

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47559676679/artifacts/15952415745) | Neoverse-N2 | 1.01515 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47559676679/artifacts/15952285960) | Neoverse-N2 | 1.02586 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47559676679/artifacts/15954330003) | Neoverse-N2 | 1.01258 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47559676679/artifacts/15953761705) | Neoverse-N2 | 1.01183 | None |

## Standard streamed tool calls on x64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47559679321) recorded `success`. Each process used 100 warmups and 1,000 measured requests at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 1.1681 to 1.2170 | Within | 1.1943 to 1.2048 | +17.4 to +19.6 requests/s | 1.00185 | Within |
| CPU | 0.6337 to 0.7247 | Within | 0.6840 to 0.6958 | -6.2 to -5.84 ms/request | 1.00597 | Within |
| Peak | 1.0108 to 1.0270 | Within | 1.0059 to 1.0240 | +1.97 to +7.89 MiB | 1.01063 | Within |
| p50 | 0.8051 to 0.8413 | Within | 0.8209 to 0.8359 | -7.27 to -6.87 ms | 1.00531 | Within |
| p95 | 0.8691 to 0.9011 | Within | 0.8598 to 0.8712 | -7.58 to -7 ms | 1.01412 | Within |
| p99 | 0.8292 to 0.8686 | Within | 0.7946 to 0.8137 | -16.9 to -14.4 ms | 1.03191 | Within |
| Ready | 0.9495 to 0.9880 | Within | 0.9549 to 0.9825 | -86 to -34 ms | 1.00194 | Within |

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47559679321/artifacts/15951672920) | AMD EPYC 7763 64-Core Processor | 1.03191 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47559679321/artifacts/15951952277) | Intel(R) Xeon(R) 6975P-C | 1.01267 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47559679321/artifacts/15954485046) | Intel(R) Xeon(R) 6975P-C | 1.01063 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47559679321/artifacts/15953726015) | Intel(R) Xeon(R) 6975P-C | 1.01412 | None |

## Standard streamed tool calls on ARM64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47559679321) recorded `success`. Each process used 100 warmups and 1,000 measured requests at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 1.1685 to 1.1932 | Within | 1.1971 to 1.2018 | +15.7 to +21 requests/s | 1.00550 | Within |
| CPU | 0.7261 to 0.7323 | Within | 0.6781 to 0.7286 | -7.87 to -3.95 ms/request | 1.00667 | Within |
| Peak | 1.0056 to 1.0152 | Within | 0.9974 to 1.0175 | -0.918 to +5.92 MiB | 1.00494 | Within |
| p50 | 0.8307 to 0.8434 | Within | 0.8265 to 0.8342 | -8.52 to -5.94 ms | 1.00484 | Within |
| p95 | 0.8661 to 0.8807 | Within | 0.8504 to 0.8612 | -8.5 to -6.34 ms | 1.00686 | Within |
| p99 | 0.8051 to 0.8341 | Within | 0.7807 to 0.7971 | -20.2 to -13.1 ms | 1.02130 | Within |
| Ready | 0.9927 to 0.9978 | Within | 0.9931 to 0.9983 | -12.6 to -2.52 ms | 1.00743 | Within |

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47559679321/artifacts/15951963256) | Neoverse-N2 | 1.00648 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47559679321/artifacts/15952310787) | Neoverse-N2 | 1.00743 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47559679321/artifacts/15953722043) | Neoverse-N2 | 1.02130 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47559679321/artifacts/15954195577) | Neoverse-V3 | 1.00663 | None |

## CPU and runtime observations

Each range compares the candidate with both references on one comparison host. Each value is the median of 18 paired differences. CPU and GC pause are Gateway process totals in milliseconds per measured window. Negative values mean less time or fewer compilations. The JIT counters include recompilations.

| Case and host | Target | CPU ms | Compilations | Compilation elapsed ms | GC pause ms |
| --- | --- | --- | --- | --- | --- |
| Responses JSON 1 | ARM64 | -6.5e+03 to -6.23e+03 | -1.76e+03 to -1.53e+03 | +76.1 to +80.6 | -36.3 to -29.6 |
| Responses JSON 2 | ARM64 | -6.93e+03 to -6.78e+03 | -2.24e+03 to -1.53e+03 | +9.28 to +98.2 | -36.8 to -31.4 |
| Responses JSON 1 | x64 | -7.77e+03 to -7.67e+03 | -1.38e+03 to -1.04e+03 | +271 to +362 | -36.5 to -28 |
| Responses JSON 2 | x64 | -4.74e+03 to -4.63e+03 | -153 to +0 | +150 to +246 | -30.5 to -25 |
| Standard streamed tool calls 1 | ARM64 | -7.87e+03 to -7.73e+03 | -2e+03 to -1.48e+03 | +505 to +741 | -35.9 to -35 |
| Standard streamed tool calls 2 | ARM64 | -4.01e+03 to -3.95e+03 | +464 to +757 | +713 to +814 | -35.8 to -33.1 |
| Standard streamed tool calls 1 | x64 | -5.97e+03 to -5.84e+03 | -574 to -332 | +776 to +800 | -31.3 to -27.1 |
| Standard streamed tool calls 2 | x64 | -6.2e+03 to -6.19e+03 | -1.78e+03 to -1.28e+03 | +613 to +702 | -32.8 to -26.8 |

For compilation counts and elapsed time, subtract the before scrape from the after scrape for `system_runtime_dotnet_jit_compiled_methods` and `system_runtime_dotnet_jit_compilation_time`. Multiply elapsed seconds by 1,000. The two scrapes bracket the primary measurement window. These cumulative counters cannot localize a stall.

## Metrics collection

Every before and after scrape reported the connected source count in `prometheus_net_eventcounteradapter_sources_connected_total`. This gauge records a count. It does not name sources or establish a cause for timing changes.

| Build | Scrapes | Connected sources by number of scrapes |
| --- | ---: | --- |
| fixed | 576 | 5 in 576 |
| copy | 576 | 5 in 576 |
| candidate | 288 | 5 in 288 |

The index includes the [parallel results](dotnet11-scrape-core.md) for context. Removing the candidate Gateway override reproduces its parallel runtime configuration. Every other bound runtime configuration matches between the two filtered studies. Each study retains its own controls and decisions.

## Verification and replay

Replay checked 16 original ZIP digests, archived source trees, harness bindings, published files, process order, measurements, metric controls and settlement. Across 720 Gateway processes, 720,000 measured calls and 72,000 warmups settled. Expected cost, logged cost and ledger debits each totaled 59.40000000 USD. Holds, missing known charges and indeterminate spend were zero.

The index includes descriptive counters from the two scrapes. The interval brackets the primary measurement window. Compilation elapsed times can overlap across threads. They do not measure process CPU. These isolated host-published results grant no allocation waiver, package approval or production rollout.

Use Python 3.11 or newer with a clean LF checkout of the [qualification harness](https://github.com/nickna/Conduit/commit/e6f0ba205750b620195840225b13a104eae9316a). Save the [index](dotnet11-filtered-core.json) and one or more original ZIPs in the working directory. Replay checks the block decisions, including failed controls. The additional scrape diagnostics are described in the index.

~~~sh
python scripts/qualification/replay_stream.py --index dotnet11-filtered-core.json PATH_TO_ZIP
~~~
