# Native Responses and tool calls with one provider read

**28 of 28 decisions met the agreed limits.** Both workloads completed more requests per second and used less CPU per request than the corrected .NET 10 build on both architectures. All reference controls passed. The median monitored SELECT count fell from eight per call in the earlier candidate to six in this one.

The [provider change](https://github.com/nickna/Conduit/commit/923e387f14f61927b8432c0ab68936db013e2943) reads provider status and credentials together when the built-in repositories share a context factory. The [selection notes](provider-selection.md) describe overrides and rotation. The comparison uses the [Responses-corrected .NET 10 reference](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) and its byte-identical copy on each host.

The two workflows covered [Responses JSON](https://github.com/nickna/Conduit/actions/runs/47544120682) (success) and [Standard streamed tool calls](https://github.com/nickna/Conduit/actions/runs/47544123944) (success). Each workflow checks collection and throughput controls. The decisions below also check the controls and candidate limits for each metric separately.

## How to read the results

Each block ran 18 fresh Gateway processes per build. Four clients issued 100 warmups and 1,000 measured calls per process against a loopback provider. Three six-run cycles balance launch positions. All 18 pairs count. For every metric, both directional median ratios between reference copies must be at most 1.05 in two dedicated controls and two comparison blocks.

The candidate must meet the budget against both copies on both comparison hosts. Require rate at least 0.95, CPU per validated call at most 1.05 and sampled peak working set at most 1.10. For completion allow the larger of 5% or 2 ms, and for readiness the larger of 10% or 50 ms. Apply time allowances per pair before taking the median. With valid controls, four passes count as within, four misses as a repeated miss and a split as mixed. Failed controls and mixed results remain undecided.

Ranges cover four paired medians. Decisions use unrounded values. Differences subtract the reference from the candidate. Worst control is the largest directional median across all four hosts. CPU covers the Gateway process during the measured window. Completion measures the whole request, including the stream for tool calls.

Earlier ratios come from the [18-pair Responses study](dotnet11-tiered-pgo-core-extended.md) and [six-pair tool study](dotnet11-tiered-pgo-core.md) with [the previous build](https://github.com/nickna/Conduit/commit/a846e7697daf7ccc55ee5fc5ddd8b283de279fbc). Each study has its own hosts and controls. The earlier columns provide context and cannot isolate the effect of the provider change.

## Responses JSON on x64

| Metric | Earlier ratio | Current ratio | Difference | Worst control | Decision |
| --- | --- | --- | --- | ---: | --- |
| Rate | 1.1683 to 1.1998 | 1.2660 to 1.3467 | +39.4 to +41.6 requests/s | 1.0153 | Within |
| CPU | 0.7451 to 0.7778 | 0.6344 to 0.7180 | -7.32 to -4.29 ms/request | 1.0205 | Within |
| Peak | 1.0112 to 1.0227 | 1.0171 to 1.0305 | +5.64 to +9.91 MiB | 1.0051 | Within |
| p50 | 0.8043 to 0.8372 | 0.7063 to 0.7503 | -9.37 to -6 ms | 1.0169 | Within |
| p95 | 0.9044 to 0.9543 | 0.8429 to 0.8819 | -7.94 to -4.35 ms | 1.0308 | Within |
| p99 | 0.8235 to 0.8531 | 0.8145 to 0.9474 | -17.2 to -3.26 ms | 1.0154 | Within |
| Ready | 0.9499 to 0.9656 | 0.9714 to 1.0014 | -82.6 to +2.72 ms | 1.0058 | Within |

| Archive | CPU model | Worst control across metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47544120682/artifacts/15944005169) | Intel(R) Xeon(R) 6975P-C | 1.0308 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47544120682/artifacts/15943568268) | Intel(R) Xeon(R) 6975P-C | 1.0079 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47544120682/artifacts/15945325822) | Intel(R) Xeon(R) 6975P-C | 1.0205 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47544120682/artifacts/15945515599) | AMD EPYC 7763 64-Core Processor | 1.0154 | None |

## Responses JSON on ARM64

| Metric | Earlier ratio | Current ratio | Difference | Worst control | Decision |
| --- | --- | --- | --- | ---: | --- |
| Rate | 1.1445 to 1.1583 | 1.2823 to 1.2961 | +31.7 to +40.3 requests/s | 1.0025 | Within |
| CPU | 0.7634 to 0.7820 | 0.6867 to 0.6967 | -6.7 to -5.12 ms/request | 1.0115 | Within |
| Peak | 1.0116 to 1.0212 | 1.0092 to 1.0172 | +3.12 to +5.81 MiB | 1.0035 | Within |
| p50 | 0.8454 to 0.8480 | 0.7472 to 0.7569 | -8.74 to -6.41 ms | 1.0065 | Within |
| p95 | 0.9066 to 0.9393 | 0.8287 to 0.8473 | -8.23 to -5.97 ms | 1.0112 | Within |
| p99 | 0.8066 to 0.8833 | 0.8023 to 0.8430 | -16 to -10.5 ms | 1.0185 | Within |
| Ready | 0.9684 to 0.9772 | 0.9671 to 1.0017 | -83.4 to +4.81 ms | 1.0019 | Within |

| Archive | CPU model | Worst control across metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47544120682/artifacts/15942939240) | Neoverse-V3 | 1.0115 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47544120682/artifacts/15943696749) | Neoverse-V3 | 1.0185 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47544120682/artifacts/15945575232) | Neoverse-N2 | 1.0112 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47544120682/artifacts/15944908344) | Neoverse-N2 | 1.0120 | None |

## Standard streamed tool calls on x64

| Metric | Earlier ratio | Current ratio | Difference | Worst control | Decision |
| --- | --- | --- | --- | ---: | --- |
| Rate | 1.1117 to 1.1610 | 1.1681 to 1.2170 | +15.5 to +15.9 requests/s | 1.0152 | Within |
| CPU | 0.6758 to 0.7985 | 0.6337 to 0.7247 | -10.2 to -5.41 ms/request | 1.0055 | Within |
| Peak | 1.0189 to 1.0320 | 1.0108 to 1.0270 | +3.63 to +8.95 MiB | 1.0097 | Within |
| p50 | 0.8415 to 0.8799 | 0.8051 to 0.8413 | -10.4 to -6.58 ms | 1.0043 | Within |
| p95 | 0.9080 to 0.9554 | 0.8691 to 0.9011 | -9.17 to -5.33 ms | 1.0239 | Within |
| p99 | 0.8154 to 0.8361 | 0.8292 to 0.8686 | -19 to -10.5 ms | 1.0172 | Within |
| Ready | 0.9602 to 0.9717 | 0.9495 to 0.9880 | -97.6 to -35.4 ms | 1.0059 | Within |

| Archive | CPU model | Worst control across metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47544123944/artifacts/15943259510) | Intel(R) Xeon(R) 6975P-C | 1.0193 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47544123944/artifacts/15943259783) | AMD EPYC 7763 64-Core Processor | 1.0157 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47544123944/artifacts/15944832818) | AMD EPYC 7763 64-Core Processor | 1.0092 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47544123944/artifacts/15945695319) | Intel(R) Xeon(R) 6975P-C | 1.0239 | None |

## Standard streamed tool calls on ARM64

| Metric | Earlier ratio | Current ratio | Difference | Worst control | Decision |
| --- | --- | --- | --- | ---: | --- |
| Rate | 1.0947 to 1.1121 | 1.1685 to 1.1932 | +12.6 to +14.6 requests/s | 1.0142 | Within |
| CPU | 0.7863 to 0.8016 | 0.7261 to 0.7323 | -7.45 to -6.43 ms/request | 1.0085 | Within |
| Peak | 0.9953 to 1.0331 | 1.0056 to 1.0152 | +1.94 to +5.17 MiB | 1.0076 | Within |
| p50 | 0.8825 to 0.8980 | 0.8307 to 0.8434 | -8.73 to -7.27 ms | 1.0188 | Within |
| p95 | 0.9126 to 0.9463 | 0.8661 to 0.8807 | -8.67 to -6.92 ms | 1.0169 | Within |
| p99 | 0.8132 to 0.8536 | 0.8051 to 0.8341 | -17.3 to -15.6 ms | 1.0271 | Within |
| Ready | 0.9739 to 1.0014 | 0.9927 to 0.9978 | -20.5 to -5.48 ms | 1.0025 | Within |

| Archive | CPU model | Worst control across metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47544123944/artifacts/15944130266) | Neoverse-N2 | 1.0271 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47544123944/artifacts/15942634867) | Neoverse-N2 | 1.0195 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47544123944/artifacts/15945790212) | Neoverse-N2 | 1.0169 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47544123944/artifacts/15945435850) | Neoverse-N2 | 1.0188 | None |

## Monitored database work

Each cell shows the range of block medians for monitored SELECTs per validated call. The earlier and current candidate columns use only their comparison hosts.

| Workload | Target | Current reference and copy | Earlier candidate | Current candidate |
| --- | --- | ---: | ---: | ---: |
| Responses JSON | x64 | 8 | 8 | 6 |
| Responses JSON | ARM64 | 8–8.0105 | 8 | 6 |
| Standard streamed tool calls | x64 | 8 | 8 | 6 |
| Standard streamed tool calls | ARM64 | 8 | 8 | 6 |

For each case ID under `measure/`, subtract the `-before.prometheus` sample from `-after.prometheus` for `conduit_db_query_executions_total{type="select"}` and divide by 1,000. These scrapes bracket the measurement and can include concurrent activity. The counter does not identify individual SQL statements or attribute CPU savings.

## Verification and scope

Replay checked 16 original ZIP digests, source trees, archived harness and published file bindings, process order, client results, metric decisions and settlement. Across 720 Gateway processes, 720,000 measured calls and 72,000 warmups settled. Expected cost, logged cost and ledger debits each totaled 59.40000000 USD. Holds, indeterminate spend and missing known charges were zero.

The candidate used SDK 11.0.100 and runtime 11.0.0. References used SDK 10.0.404 and runtime 10.0.15. Published runtime configurations match the earlier studies. Only the candidate Gateway sets `System.Runtime.TieredPGO=false`. The harness does not probe the effective value inside the process.

The index preserves the original Gateway assembly hashes. Two candidate hashes occurred across hosts. The source trees matched. Comparing the two assemblies shows the compiler numbered two anonymous delegates in opposite order. Each host used its own exact published bytes throughout its block.

These isolated host-published workloads do not decide mixed traffic, allocation, image performance or production readiness. No waiver was applied.

Use Python 3.11 or newer with a clean LF checkout of the [measured revision](https://github.com/nickna/Conduit/commit/923e387f14f61927b8432c0ab68936db013e2943). Save the [index](dotnet11-provider-core.json) and one or more original ZIPs in the working directory. The index includes the archived block and additional per-metric checks for replay.

~~~sh
python scripts/qualification/replay_stream.py --index dotnet11-provider-core.json PATH_TO_ZIP
~~~
