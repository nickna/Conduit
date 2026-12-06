# Responses and streamed tool calls after integrating batch support

All 28 metric decisions were within limits on native x64 and ARM64. The largest reference ratio was 1.04098. Against .NET 10, Responses throughput rose 27.3% to 35.6% and streamed tool throughput rose 19.0% to 20.3%. CPU per validated request fell 29.9% to 36.7% across the two workloads. Every p95 and p99 comparison favored the integrated build.

The [integrated build](https://github.com/nickna/Conduit/commit/d5a5852bea5ca3b6428d71ad0c912c580ca655f1) includes batch processing and four database migrations. These workloads exercise existing Gateway routes. The earlier columns use measurements from the [Responses and tools study](dotnet11-filtered-core.md), taken before batch integration. The revised Prometheus EventCounter filter and the managed Release Gateway dynamic PGO setting remain unchanged. Separate hosts and multiple source changes limit attribution.

Each comparison uses the [corrected .NET 10 reference](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) and a byte-identical copy on the same native Linux host. The reference uses SDK 10.0.404 and runtime 10.0.15. The candidate uses SDK 11.0.100 and runtime 11.0.0. Only the candidate Gateway sets `System.Runtime.TieredPGO=false`. Matching blocks have identical runtime configuration hashes across the two studies. The harness does not query effective tier settings or tracing subscriptions in process.

## Decision rules

Each workload and target starts with two independent control hosts. Both must pass the primary rate control for two comparison jobs to start. The comparisons add the candidate to both references. Each host runs 18 fresh Gateway processes per build in three balanced cycles. Every pair counts. The driver uses a loopback provider and scrapes metrics before and after each measured window.

For each metric, both directional median ratios between references must stay at or below 1.05 in all four blocks. Require candidate rate at least 0.95, process CPU per validated call at most 1.05 and sampled peak working set at most 1.10. For completion percentiles allow the larger of 5% or 2 ms. For readiness allow the larger of 10% or 50 ms. Apply time allowances per pair before taking the median. Use unrounded values.

With valid controls, a metric is within limits if it passes all four comparisons. Four misses count as a repeated miss. Split results, failed controls and missing comparisons stay undecided. Workflow success alone does not decide candidate limits. Candidate ratios divide by the reference. Ranges cover the four paired medians against both references on both comparison hosts. Current differences subtract the reference. Worst control is the largest current directional reference median across available blocks.

## Responses JSON on x64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47572188204) recorded `success`. Each process used 100 warmups and 1,000 measured requests at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 1.3441 to 1.3910 | Within | 1.2731 to 1.3405 | +52.1 to +56.2 requests/s | 1.00947 | Within |
| CPU | 0.5961 to 0.6673 | Within | 0.6635 to 0.6782 | -4.54 to -3.75 ms/request | 1.00522 | Within |
| Peak | 1.0109 to 1.0188 | Within | 1.0303 to 1.0382 | +9.98 to +12.4 MiB | 1.00762 | Within |
| p50 | 0.6824 to 0.7228 | Within | 0.7231 to 0.7629 | -6.08 to -4.64 ms | 1.00718 | Within |
| p95 | 0.8073 to 0.8399 | Within | 0.8315 to 0.8704 | -6.15 to -4.17 ms | 1.01983 | Within |
| p99 | 0.7889 to 0.8055 | Within | 0.8208 to 0.8405 | -10.9 to -9.11 ms | 1.03127 | Within |
| Ready | 0.9540 to 0.9868 | Within | 1.0054 to 1.0078 | +9.29 to +14.8 ms | 1.00488 | Within |

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47572188204/artifacts/15956445499) | INTEL(R) XEON(R) PLATINUM 8573C | 1.03127 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47572188204/artifacts/15955741338) | Intel(R) Xeon(R) 6973P-C | 1.01851 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47572188204/artifacts/15958010071) | Intel(R) Xeon(R) 6975P-C | 1.02640 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47572188204/artifacts/15957825602) | AMD EPYC 9V45 96-Core Processor | 1.02536 | None |

## Responses JSON on ARM64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47572188204) recorded `success`. Each process used 100 warmups and 1,000 measured requests at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 1.3471 to 1.3711 | Within | 1.3303 to 1.3563 | +43 to +65.4 requests/s | 1.00888 | Within |
| CPU | 0.6313 to 0.6388 | Within | 0.6365 to 0.6583 | -6.96 to -3.84 ms/request | 1.00474 | Within |
| Peak | 1.0012 to 1.0136 | Within | 1.0253 to 1.0393 | +8.46 to +13.2 MiB | 1.00694 | Within |
| p50 | 0.7084 to 0.7273 | Within | 0.7188 to 0.7458 | -8.64 to -4.75 ms | 1.00982 | Within |
| p95 | 0.7907 to 0.8063 | Within | 0.8068 to 0.8293 | -8.34 to -4.93 ms | 1.01864 | Within |
| p99 | 0.8045 to 0.8215 | Within | 0.7977 to 0.8208 | -14.3 to -9.63 ms | 1.04098 | Within |
| Ready | 0.9840 to 0.9987 | Within | 1.0186 to 1.0383 | +27.6 to +110 ms | 1.00426 | Within |

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47572188204/artifacts/15955233715) | Neoverse-N2 | 1.04098 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47572188204/artifacts/15956211471) | Neoverse-N2 | 1.01418 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47572188204/artifacts/15957434662) | Neoverse-N2 | 1.00982 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47572188204/artifacts/15957885489) | Neoverse-V3 | 1.02428 | None |

## Standard streamed tool calls on x64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47572191627) recorded `success`. Each process used 100 warmups and 1,000 measured requests at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 1.1943 to 1.2048 | Within | 1.1900 to 1.1989 | +16.4 to +18.2 requests/s | 1.00649 | Within |
| CPU | 0.6840 to 0.6958 | Within | 0.6332 to 0.7015 | -7.47 to -5.82 ms/request | 1.00549 | Within |
| Peak | 1.0059 to 1.0240 | Within | 1.0283 to 1.0379 | +9.47 to +12.7 MiB | 1.01037 | Within |
| p50 | 0.8209 to 0.8359 | Within | 0.8237 to 0.8324 | -7.51 to -7.02 ms | 1.00364 | Within |
| p95 | 0.8598 to 0.8712 | Within | 0.8715 to 0.9077 | -7.49 to -4.92 ms | 1.04043 | Within |
| p99 | 0.7946 to 0.8137 | Within | 0.8302 to 0.8661 | -13.9 to -11 ms | 1.01368 | Within |
| Ready | 0.9549 to 0.9825 | Within | 1.0138 to 1.0283 | +26.6 to +62.9 ms | 1.00643 | Within |

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47572191627/artifacts/15955634179) | Intel(R) Xeon(R) 6975P-C | 1.04043 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47572191627/artifacts/15956182417) | Intel(R) Xeon(R) 6975P-C | 1.01156 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47572191627/artifacts/15957807330) | AMD EPYC 9V74 80-Core Processor | 1.00682 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47572191627/artifacts/15958225516) | Intel(R) Xeon(R) 6975P-C | 1.01059 | None |

## Standard streamed tool calls on ARM64

The [workflow](https://github.com/nickna/Conduit/actions/runs/47572191627) recorded `success`. Each process used 100 warmups and 1,000 measured requests at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | ---: | --- |
| Rate | 1.1971 to 1.2018 | Within | 1.1899 to 1.2026 | +15.5 to +15.8 requests/s | 1.00400 | Within |
| CPU | 0.6781 to 0.7286 | Within | 0.6720 to 0.6886 | -7.95 to -7.66 ms/request | 1.00540 | Within |
| Peak | 0.9974 to 1.0175 | Within | 1.0093 to 1.0181 | +3.27 to +6.27 MiB | 1.01185 | Within |
| p50 | 0.8265 to 0.8342 | Within | 0.8245 to 0.8337 | -8.63 to -7.87 ms | 1.00906 | Within |
| p95 | 0.8504 to 0.8612 | Within | 0.8466 to 0.8669 | -8.95 to -7.93 ms | 1.01161 | Within |
| p99 | 0.7807 to 0.7971 | Within | 0.7774 to 0.8279 | -20.2 to -16.7 ms | 1.03549 | Within |
| Ready | 0.9931 to 0.9983 | Within | 1.0314 to 1.0419 | +87.1 to +109 ms | 1.00185 | Within |

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47572191627/artifacts/15956346819) | Neoverse-N2 | 1.03549 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47572191627/artifacts/15955503261) | Neoverse-N2 | 1.01486 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47572191627/artifacts/15957847136) | Neoverse-N2 | 1.01846 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47572191627/artifacts/15957694397) | Neoverse-N2 | 1.01520 | None |

## CPU and runtime observations

Each range compares the candidate with both references on one comparison host. Each value is the median of 18 paired differences. CPU and GC pause are Gateway process totals in milliseconds per measured window. Negative values mean less time or fewer compilations. The JIT counters include recompilations.

| Case and host | Target | CPU ms | Compilations | Compilation elapsed ms | GC pause ms |
| --- | --- | --- | --- | --- | --- |
| Responses JSON 1 | ARM64 | -6.96e+03 to -6.77e+03 | -2.15e+03 to -1.71e+03 | +35 to +80.9 | -44.9 to -40 |
| Responses JSON 2 | ARM64 | -3.86e+03 to -3.84e+03 | +782 to +850 | +343 to +361 | -28.5 to -26.6 |
| Responses JSON 1 | x64 | -4.54e+03 to -4.43e+03 | +648 to +843 | +341 to +425 | -29.2 to -28.6 |
| Responses JSON 2 | x64 | -3.86e+03 to -3.75e+03 | +1.04e+03 to +1.16e+03 | +559 to +624 | -23.6 to -20.4 |
| Standard streamed tool calls 1 | ARM64 | -7.95e+03 to -7.66e+03 | -1.85e+03 to -1.29e+03 | +431 to +555 | -42.5 to -27.3 |
| Standard streamed tool calls 2 | ARM64 | -7.84e+03 to -7.8e+03 | -2.11e+03 to -1.2e+03 | +304 to +675 | -30.9 to -30.6 |
| Standard streamed tool calls 1 | x64 | -7.47e+03 to -7.35e+03 | -2.19e+03 to -2.04e+03 | +472 to +515 | -34.4 to -32.7 |
| Standard streamed tool calls 2 | x64 | -5.94e+03 to -5.82e+03 | -1.52e+03 to -540 | +749 to +889 | -23.6 to -21.5 |

For compilation counts and elapsed time, subtract the before scrape from the after scrape for `system_runtime_dotnet_jit_compiled_methods` and `system_runtime_dotnet_jit_compilation_time`. Multiply elapsed seconds by 1,000. The two scrapes bracket the primary measurement window. These cumulative counters cannot localize a stall.

## Metrics collection

Every before and after scrape reported the connected source count in `prometheus_net_eventcounteradapter_sources_connected_total`. This gauge records a count. It does not name sources or establish a cause for timing changes.

| Build | Scrapes | Connected sources by number of scrapes |
| --- | ---: | --- |
| fixed | 576 | 5 in 576 |
| copy | 576 | 5 in 576 |
| candidate | 288 | 5 in 288 |

The index preserves the earlier decisions and source changes for context. Each study uses its own controls.

## Verification and replay

Replay checked 16 original ZIP digests, archived source trees, harness bindings, published files, process order, warmup settings, measurements, metric controls and settlement. Across 720 Gateway processes, 720,000 measured calls and 72,000 warmups settled. Expected cost, logged cost and ledger debits each totaled 59.40000000 USD. Holds, missing known charges and indeterminate spend were zero.

The index includes descriptive counters from the two scrapes. The interval brackets the primary measurement window. Compilation elapsed times can overlap across threads. They do not measure process CPU. These isolated host-published results grant no allocation waiver, package approval or production rollout.

Use Python 3.11 or newer with a clean LF checkout of the [qualification harness](https://github.com/nickna/Conduit/commit/d5a5852bea5ca3b6428d71ad0c912c580ca655f1). Save the [index](dotnet11-integrated-core.json) and one or more original ZIPs in the working directory. Replay checks the block decisions, including failed controls. The additional scrape diagnostics are described in the index.

~~~sh
python scripts/qualification/replay_stream.py --index dotnet11-integrated-core.json PATH_TO_ZIP
~~~
