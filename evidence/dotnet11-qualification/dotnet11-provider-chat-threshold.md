# Short Chat latency on native Linux x64

**Neither follow-up resolved short Chat p95.** The repeat exceeded the latency allowance against all four references, as in the original study. The 300-call trial missed against three of four and also exceeded the CPU limit in three comparisons. Each study had a failed p95 control. Keep those decisions open. These results give no basis to adopt the threshold for this workload.

The [original comparison](dotnet11-provider-short.md) used the [provider build](https://github.com/nickna/Conduit/commit/3db56e803c7b3d2898f32ee41c520f4c28a63cba), which disables dynamic PGO for the Release Gateway. All four original p95 comparisons exceeded their paired allowances. One reference ratio reached 1.0505164672507115. The failed control keeps that result undecided. The repeat uses new hosts and the same build. Neither follow-up replaces the original evidence.

The [alternative build](https://github.com/nickna/Conduit/commit/3677705a74138ac6d741428d92475c9e6bda6f2c) leaves dynamic PGO at its runtime default and sets the numeric Gateway runtime option `System.Runtime.TieredCompilation.CallCountThreshold` to 300. The provider implementation is unchanged. These two tiering changes travel together. The archived runtime configurations establish the requested settings. The harness does not read their effective values inside the running Gateway.

The two follow-ups use a [measurement-only merge](https://github.com/nickna/Conduit/commit/f3eee9eb03a6377c9f2b6773a6225232ea618504) with exactly the [original harness tree](https://github.com/nickna/Conduit/commit/493b2c817441d6a78a38aaea006248d34f71bce4). Its second parent makes the alternative revision available to the workflow. Each job separately archives and builds the requested candidate. Neither workflow compares the two .NET 11 candidates directly. Both use SDK 11.0.100 and runtime 11.0.0 against the [corrected .NET 10 reference](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) on SDK 10.0.404 and runtime 10.0.15.

## Independent decisions

Each study uses two dedicated control hosts and, when CPU controls pass, two more comparison hosts. Each host runs 18 fresh Gateway processes per build in three balanced launch cycles. Each process receives 20 warmups and 100 measured Chat JSON requests at concurrency four against a synthetic loopback provider. All measured calls count. No hosts or studies are pooled.

Each metric needs both directional median ratios between the reference and its byte-identical copy to be at most 1.05 on all four hosts. Require candidate rate at least 0.95, CPU per validated call at most 1.05 and sampled peak working set at most 1.10. Completion allows the larger of 5% or 2 ms. Readiness allows the larger of 10% or 50 ms. Divide by the allowed time per pair before taking the median. Use unrounded values. There are too few calls per process to decide p99.

With valid controls, all four comparisons within limits count as within and all four outside count as a repeated miss. Split comparisons, missing comparisons and failed controls stay undecided. Workflow status tests collection and primary CPU controls. Each table shows the independent decisions, with ranges across comparisons against both copies on each host. Differences subtract the reference.

### Original

The [workflow](https://github.com/nickna/Conduit/actions/runs/47547129484) recorded `success`.

| Metric | Candidate ratio | Difference | Worst control | Decision |
| --- | --- | --- | ---: | --- |
| Rate | 1.0971 to 1.1371 | +9.76 to +15 requests/s | 1.0214 | Within |
| CPU | 0.8570 to 0.8973 | -2.67 to -2.41 ms/request | 1.0070 | Within |
| Peak | 0.9705 to 0.9944 | -9.16 to -1.71 MiB | 1.0037 | Within |
| p50 | 0.8197 to 0.8548 | -5.27 to -3.63 ms | 1.0429 | Within |
| p95 | 1.1190 to 1.3177 | +11.4 to +21.9 ms | 1.0505 | Control failed |
| Ready | 0.9452 to 0.9533 | -94.1 to -86.1 ms | 1.0025 | Within |

Paired p95 ratios to the allowed time ranged from 1.0657 to 1.2550. A value above one exceeds the allowance.

p95 controls exceeded 1.05 in [comparison 1](https://github.com/nickna/Conduit/actions/runs/47547129484/job/145765039093) copy/fixed 1.0505.

| Archive | CPU model | p95 control | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47547129484/artifacts/15943784721) | AMD EPYC 9V74 80-Core Processor | 1.045453 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47547129484/artifacts/15944956218) | Intel(R) Xeon(R) 6975P-C | 1.029369 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47547129484/artifacts/15946775418) | Intel(R) Xeon(R) 6975P-C | 1.050516 | p95 |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47547129484/artifacts/15946356471) | AMD EPYC 9V45 96-Core Processor | 1.028486 | None |

### Repeat

The [workflow](https://github.com/nickna/Conduit/actions/runs/47552972028) recorded `success`.

| Metric | Candidate ratio | Difference | Worst control | Decision |
| --- | --- | --- | ---: | --- |
| Rate | 1.0793 to 1.0886 | +8.01 to +8.67 requests/s | 1.0191 | Within |
| CPU | 0.9019 to 0.9079 | -2.24 to -2.09 ms/request | 1.0065 | Within |
| Peak | 0.9771 to 0.9877 | -7.14 to -3.8 MiB | 1.0037 | Within |
| p50 | 0.8246 to 0.8746 | -5.66 to -4.09 ms | 1.0316 | Within |
| p95 | 1.1667 to 1.3358 | +14.9 to +24 ms | 1.0628 | Control failed |
| Ready | 0.9499 to 0.9760 | -95.8 to -46.1 ms | 1.0039 | Within |

Paired p95 ratios to the allowed time ranged from 1.1112 to 1.2722. A value above one exceeds the allowance.

p95 controls exceeded 1.05 in [comparison 1](https://github.com/nickna/Conduit/actions/runs/47552972028/job/145783501146) fixed/copy 1.0628.

| Archive | CPU model | p95 control | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47552972028/artifacts/15946479618) | Intel(R) Xeon(R) 6975P-C | 1.001366 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47552972028/artifacts/15947890137) | Intel(R) Xeon(R) 6975P-C | 1.005012 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47552972028/artifacts/15948642927) | Intel(R) Xeon(R) 6975P-C | 1.062847 | p95 |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47552972028/artifacts/15948947070) | Intel(R) Xeon(R) 6975P-C | 1.012074 | None |

### Threshold 300

The [workflow](https://github.com/nickna/Conduit/actions/runs/47552932874) recorded `success`.

| Metric | Candidate ratio | Difference | Worst control | Decision |
| --- | --- | --- | ---: | --- |
| Rate | 0.9626 to 0.9896 | -3.65 to -0.99 requests/s | 1.0250 | Within |
| CPU | 1.0463 to 1.0780 | +1.09 to +1.79 ms/request | 1.0108 | Mixed |
| Peak | 0.9738 to 0.9840 | -8.28 to -5 MiB | 1.0083 | Within |
| p50 | 0.9171 to 0.9521 | -2.67 to -1.57 ms | 1.0267 | Within |
| p95 | 0.9537 to 1.5146 | -3.9 to +41.1 ms | 1.1038 | Control failed |
| Ready | 1.0087 to 1.0149 | +17.5 to +34.8 ms | 1.0059 | Within |

Paired p95 ratios to the allowed time ranged from 0.9083 to 1.4425. A value above one exceeds the allowance.

CPU missed in comparison 1/fixed (1.0780, +1.79 ms/request), 1/copy (1.0712, +1.66 ms/request), 2/fixed (1.0540, +1.29 ms/request). p95 controls exceeded 1.05 in [comparison 1](https://github.com/nickna/Conduit/actions/runs/47552932874/job/145783997584) fixed/copy 1.1038.

| Archive | CPU model | p95 control | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47552932874/artifacts/15946894696) | AMD EPYC 7763 64-Core Processor | 1.028842 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47552932874/artifacts/15947281720) | Intel(R) Xeon(R) 6975P-C | 1.020008 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47552932874/artifacts/15949031066) | INTEL(R) XEON(R) PLATINUM 8573C | 1.103832 | p95 |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47552932874/artifacts/15949345123) | Intel(R) Xeon(R) 6975P-C | 1.020331 | None |

## Why the p95 decisions remain open

Each study had one comparison host where the reference copies disagreed on p95. The direction changed between the original and the repeat, even on the same CPU model. On the other host in each study the controls passed, yet the candidate still missed p95 against both copies. The table reports absolute process medians for context. The decision uses paired ratios, so dividing two standalone medians can give a different value.

| Study and host | Fixed p95 ms | Copy p95 ms | Candidate p95 ms | Candidate / fixed | Candidate / copy |
| --- | ---: | ---: | ---: | ---: | ---: |
| Original 1 | 84.8 | 87.8 | 107.3 | 1.1986 | 1.1190 |
| Original 2 | 68.0 | 67.4 | 90.9 | 1.3177 | 1.2695 |
| Repeat 1 | 81.9 | 78.8 | 105.5 | 1.2427 | 1.2685 |
| Repeat 2 | 78.1 | 81.0 | 102.2 | 1.3358 | 1.1667 |
| Threshold 300 1 | 96.5 | 86.6 | 89.1 | 0.9537 | 1.0684 |
| Threshold 300 2 | 84.5 | 83.6 | 125.7 | 1.3935 | 1.5146 |

## Request order

The [runner](../../scripts/qualification/run-matched.ps1) keeps the Gateway and provider alive across warmup and measurement. After warmup it collects metrics and launches a fresh .NET 10 load client. The measured client opens new connections. Both the Gateway and the fresh client can contribute to early timings.

With 100 calls, p95 is the sixth slowest validated duration. Each build contributes 108 such tail observations per comparison host, six in every process. The counts below show how many came from the first four starts. They describe timing concentration. All 100 calls remain in the decision. The last two columns compare the median duration of each group within each process and report paired median differences against the two references in milliseconds.

| Study and host | First four in tail, fixed / copy / candidate | First four difference | Starts 5–100 difference |
| --- | --- | --- | --- |
| Original 1 | 46 / 47 / 71 | +26.4 to +31.8 | -5.4 to -4.7 |
| Original 2 | 28 / 38 / 64 | +31.2 to +32.9 | -4.7 to -3.7 |
| Repeat 1 | 26 / 36 / 70 | +38.9 to +38.9 | -5.5 to -5.2 |
| Repeat 2 | 31 / 33 / 70 | +38.4 to +40.1 | -5.4 to -4.0 |
| Threshold 300 1 | 65 / 65 / 72 | +82.7 to +99.6 | -2.5 to -2.4 |
| Threshold 300 2 | 33 / 38 / 67 | +53.0 to +55.9 | -3.0 to -1.6 |

For the original candidate, the first four calls slowed on both hosts while the median among the next 96 improved. Four calls alone cannot fill six tail ranks. Slower later calls also matter. The index records the start ordinals and elapsed times of the six slowest calls in every comparison process.

### Timing boundaries for the first four calls

These are paired differences in milliseconds, computed as above. The [provider](../../scripts/qualification/ProviderV2/Provider.cs) records its observation after parsing the incoming JSON. Start to observation includes client, Gateway and provider work. The next interval ends at the first provider write. The [client](../../scripts/qualification/Workload/Client.cs) then records response headers and finally validates the body. The processes share a monotonic clock. Interval medians need not sum to the overall median.

| Study and host | Start to observation | Observation to write | Write to headers | Headers to validation |
| --- | --- | --- | --- | --- |
| Original 1 | +17.21 to +21.10 | +0.00 to +0.00 | +9.88 to +10.20 | +0.30 to +1.01 |
| Original 2 | +21.34 to +25.08 | -0.01 to -0.00 | +9.38 to +9.61 | +0.38 to +0.39 |
| Repeat 1 | +26.81 to +27.00 | +0.00 to +0.00 | +9.38 to +9.43 | +0.38 to +0.46 |
| Repeat 2 | +27.05 to +28.54 | +0.00 to +0.00 | +10.12 to +10.17 | +0.50 to +0.69 |
| Threshold 300 1 | +64.20 to +75.89 | +0.00 to +0.01 | +14.25 to +16.57 | +6.30 to +6.86 |
| Threshold 300 2 | +39.21 to +43.63 | -0.01 to -0.01 | +11.94 to +12.20 | +1.12 to +1.45 |

## CPU, compilation and garbage collection

Each cell compares the candidate to both references in paired medians per 100 measured calls. CPU and pause time come from the Gateway measurement window. For compilations subtract `-before.prometheus` from `-after.prometheus` for `system_runtime_dotnet_jit_compiled_methods` and `system_runtime_dotnet_jit_compilation_time`. Multiply elapsed seconds by 1,000. These scrapes bracket a slightly longer interval.

| Study and host | Process CPU ms | Compilations | Compilation elapsed ms | GC pause ms |
| --- | --- | --- | --- | --- |
| Original 1 | -266.7 to -241.4 | +2629.5 to +2766.0 | +76.5 to +86.6 | -15.0 to -8.6 |
| Original 2 | -256.2 to -248.6 | +2403.5 to +2566.0 | -46.1 to -7.9 | -13.9 to -9.3 |
| Repeat 1 | -224.2 to -209.2 | +2699.0 to +2751.5 | +139.9 to +149.2 | -10.5 to -1.1 |
| Repeat 2 | -221.4 to -221.3 | +2616.5 to +2724.5 | +60.4 to +87.6 | -14.1 to -1.5 |
| Threshold 300 1 | +165.6 to +178.5 | +2532.5 to +2585.5 | +146.6 to +161.9 | -3.7 to -1.8 |
| Threshold 300 2 | +109.2 to +129.0 | +2440.5 to +2490.5 | +47.7 to +51.9 | -2.6 to -1.6 |

The [runtime counters](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/built-in-metrics-runtime) include recompilations. The [.NET 10](https://github.com/dotnet/runtime/blob/v10.0.15/src/coreclr/vm/jitinterface.cpp#L13437-L13447) and [.NET 11](https://github.com/dotnet/runtime/blob/v11.0.0/src/coreclr/vm/jitinterface.cpp#L14066-L14076) accumulators sum elapsed intervals, which can overlap across threads. Subtracting compilation elapsed time from process CPU would be invalid. These counters cannot time individual stalls.

In the original comparison, total CPU and GC pause time fell. Compilation counts increased, but elapsed compilation time moved in opposite directions on the two hosts. Those totals do not establish the cause of p95. The timing splits support looking at work around the first concurrent requests, including before provider observation and between the provider write and client headers.

The repeat again showed slower first requests and lower total process CPU. Under the 300-call setting, the first four added 53–100 ms in paired medians and process CPU increased on both hosts. Median calls among starts 5–100 still improved. These results are consistent with work concentrated near the beginning of measurement. They cannot distinguish specific compilations from client startup, scheduling or other concurrent work.

## Earlier traffic histories

The [earlier x64 matrix archive](https://github.com/nickna/Conduit/actions/runs/47538596558/artifacts/15942293703) contains two different Chat histories on one host. Each row below is one paired observation with no independent copy control. Prior calls count earlier cases including their warmups in the same Gateway process. Each Chat case then ran its own warmup and started a fresh measurement client. The first 100 column is descriptive for the expanded case. Its full p95 still uses all 1,000 measured calls.

| Catalog | Position | Prior calls | Chat warmups | First four median, fixed / candidate ms | First 100 p95 ratio | Full p95 ratio |
| --- | ---: | ---: | ---: | --- | ---: | ---: |
| Broad | 1 | 0 | 20 | 60.5 / 105.0 | 1.4159 | 1.4159 |
| Broad | 23 | 1002 | 20 | 52.7 / 46.9 | 1.6024 | 1.6024 |
| Broad | 22 | 882 | 20 | 49.9 / 44.9 | 1.4478 | 1.4478 |
| Broad | 21 | 762 | 20 | 44.5 / 42.9 | 1.6060 | 1.6060 |
| Broad | 20 | 642 | 20 | 51.3 / 48.9 | 0.9115 | 0.9115 |
| Expanded | 1 | 0 | 100 | 64.1 / 139.6 | 0.5514 | 0.8608 |
| Expanded | 7 | 6600 | 100 | 43.8 / 43.5 | 0.8442 | 1.1347 |
| Expanded | 6 | 5500 | 100 | 48.5 / 42.6 | 0.6745 | 0.9107 |
| Expanded | 5 | 4400 | 100 | 45.6 / 44.1 | 0.9386 | 0.9584 |
| Expanded | 4 | 3300 | 100 | 56.0 / 47.9 | 0.8670 | 0.8329 |

When broad Chat followed other cases, its first four calls had a lower candidate median in all four runs. Yet three of those runs exceeded the p95 allowance. The candidate calls at rank 95 started eighth, ninth and 64th in those three runs. In the expanded case, even the first 100 measured calls had lower candidate p95 in every run. Warmup, history, request markers and timing can vary together. These observations cannot isolate the effect of any one factor.

## Replay and accounting

Across the 8 new archives, 360 Gateway processes served 36,000 measured calls and 7,200 warmups. Expected cost, logged cost and ledger debits each totaled 3.24000000 USD. Holds, missing known charges and indeterminate spend were zero. Original counts stay in the earlier study.

Replay checked the ZIP digests, source trees, harness bindings, published files, process order, measurements, controls and settlement. These are host-published Linux x64 results. Allocation, other architectures and production rollout remain separate. No waiver was applied.

Use Python 3.11 or newer with a clean LF checkout of the [qualification revision](https://github.com/nickna/Conduit/commit/f3eee9eb03a6377c9f2b6773a6225232ea618504). Save the [index](dotnet11-provider-chat-threshold.json) and one or more new ZIPs in the working directory. The command replays the measurement and accounting decisions. The timing analysis uses the request and counter fields described above. For the original archives use the [original index](dotnet11-provider-short.json).

~~~sh
python scripts/qualification/replay_stream.py --index dotnet11-provider-chat-threshold.json PATH_TO_ZIP
~~~
