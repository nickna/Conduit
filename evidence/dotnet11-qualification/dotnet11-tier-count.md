# Gateway with dynamic PGO and a 300-call promotion threshold

**The 300-call trial met all five limits in both early streaming workloads on x64 and ARM64.** Both workflows succeeded. Independent replay found no failed reference controls or candidate limit misses among the 20 decisions. Against the corrected .NET 10 references, CPU per stream fell 22.4–31.5% with two slow readers and 20.9–39.6% with four paced clients.

The earlier default build repeatedly exceeded the two-reader CPU limit and had mixed paced CPU on x64. Disabling dynamic PGO also met these CPU limits where previously measured, but [mixed JSON traffic](dotnet11-tiered-pgo-matrix.md) exposed a later throughput cost. Check mixed traffic separately before drawing a conclusion about the higher threshold under sustained load.

The [candidate](https://github.com/nickna/Conduit/commit/786e051191d774ab1e4442780c110bb8dff6fa65) requests a higher method call count before promotion. The published managed Release Gateway runtime configuration contains the JSON number 300 for `System.Runtime.TieredCompilation.CallCountThreshold`. No other published runtime configuration sets that option. All leave the switches that enable tiered compilation and dynamic PGO at their defaults. In the [.NET 11 release source](https://github.com/dotnet/runtime/blob/v11.0.0/src/coreclr/inc/clrconfigvalues.h#L472-L531) the default threshold is 30 and dynamic PGO is enabled. The [runtime reads the threshold](https://github.com/dotnet/runtime/blob/v11.0.0/src/coreclr/vm/eeconfig.cpp#L701-L720) for method promotion. The count applies to method calls. The harness checks published settings. It does not probe effective process values or exclude every [environment override](https://github.com/dotnet/runtime/blob/v11.0.0/src/coreclr/utilcode/configuration.cpp#L52-L68).

The [slow-reader run](https://github.com/nickna/Conduit/actions/runs/47538402641) uses one warmup and ten measured streams per fresh Gateway, two concurrent clients, 1,000 chunks of 256 characters and a 2 ms delay per 256-byte read. The [paced run](https://github.com/nickna/Conduit/actions/runs/47538405589) uses 32 warmups and 48 measured streams, four clients and 1,000 chunks of 32 characters paced 2 ms apart. Both use host-published Release builds on native Linux with isolated stores and a loopback provider.

## How to read the results

Each study compares SDK 11.0.100 and runtime 11.0.0 to [Responses-corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) using SDK 10.0.404 and runtime 10.0.15. Each block runs two byte-identical local reference copies. Comparison blocks add the candidate. Each build starts six fresh processes in balanced order. For each metric require both directional median ratios between references at or below 1.05 on two dedicated control hosts and both comparison hosts.

CPU per validated stream is primary. Require CPU at most 1.05, validated rate at least 0.95 and sampled peak working set at most 1.10. Allow the larger of 5% or 2 ms for median completion and 10% or 50 ms for readiness. Apply these time allowances within each pair before taking medians. These stream counts leave p95, p99 and first content descriptive. Decisions use unrounded values. Each range spans four candidate-to-reference paired medians. Differences subtract each reference from the candidate. Four successes with valid controls count as within. Four misses with valid controls count as a repeated miss. Mixed results and failed controls remain open.

Compare [default settings](https://github.com/nickna/Conduit/commit/bd5ae502ac47358e69bb68513de308d18553b084) in the [slow-reader](slow-pair.md) and [paced](dotnet11-projection-streaming.md) studies with [dynamic PGO disabled](https://github.com/nickna/Conduit/commit/a846e7697daf7ccc55ee5fc5ddd8b283de279fbc) in the [previous trial](dotnet11-tiered-pgo-streaming.md). These used separate hosts. Ratios compare each build to its own references. Changes between studies cannot isolate the effect of the threshold. The earlier tables below focus on CPU. The separate x64 follow-up with dynamic PGO disabled also had an unresolved readiness result because its reference copies disagreed.

### Two slow readers on x64

| Metric | 300-call ratio | Difference | Worst control | Decision |
| --- | --- | --- | ---: | --- |
| CPU | 0.6852 to 0.7749 | -223 to -102 ms/stream | 1.0121 | Within |
| Rate | 0.9780 to 0.9919 | -0.0114 to -0.00413 streams/s | 1.0177 | Within |
| Peak | 0.9748 to 0.9854 | -8.55 to -4.85 MiB | 1.0022 | Within |
| p50 | 1.0021 to 1.0224 | +8.14 to +85.4 ms | 1.0171 | Within |
| Ready | 1.0315 to 1.0430 | +58.3 to +112 ms | 1.0063 | Within |

Paired differences in warmup duration were +0.0313 to +0.0903 seconds. JIT elapsed time differed by -176 to -116 ms per validated stream and method compilations by -1,804.0 to -1,224.5 per window.

| Earlier study | CPU ratio | CPU difference (ms/stream) | Worst CPU control | CPU decision |
| --- | --- | --- | ---: | --- |
| [Default](https://github.com/nickna/Conduit/actions/runs/47518936412) | 1.1321 to 1.1712 | +64.2 to +81.5 | 1.0417 | Repeated miss |
| [PGO off](https://github.com/nickna/Conduit/actions/runs/47531837186) | 0.5405 to 0.5630 | -336 to -242 | 1.0279 | Within |
| [PGO off, follow-up](https://github.com/nickna/Conduit/actions/runs/47534443075) | 0.5667 to 0.5829 | -246 to -203 | 1.0446 | Within |

Archives on AMD EPYC 9V74 80-Core Processor include [control 1](https://github.com/nickna/Conduit/actions/runs/47538402641/artifacts/15940342827).

Archives on Intel(R) Xeon(R) 6975P-C include [control 2](https://github.com/nickna/Conduit/actions/runs/47538402641/artifacts/15940612813), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47538402641/artifacts/15940714286).

Archives on AMD EPYC 7763 64-Core Processor include [comparison 1](https://github.com/nickna/Conduit/actions/runs/47538402641/artifacts/15941069156).

### Two slow readers on ARM64

| Metric | 300-call ratio | Difference | Worst control | Decision |
| --- | --- | --- | ---: | --- |
| CPU | 0.7512 to 0.7763 | -150 to -139 ms/stream | 1.0141 | Within |
| Rate | 0.9894 to 0.9931 | -0.00544 to -0.00357 streams/s | 1.0025 | Within |
| Peak | 0.9838 to 0.9905 | -5.68 to -3.32 MiB | 1.0086 | Within |
| p50 | 1.0061 to 1.0110 | +23.6 to +42.9 ms | 1.0067 | Within |
| Ready | 1.0176 to 1.0697 | +45.8 to +192 ms | 1.0392 | Within |

Paired differences in warmup duration were -0.0105 to +0.0897 seconds. JIT elapsed time differed by -147 to -141 ms per validated stream and method compilations by -1,764.5 to -1,548.5 per window.

| Earlier study | CPU ratio | CPU difference (ms/stream) | Worst CPU control | CPU decision |
| --- | --- | --- | ---: | --- |
| [Default](https://github.com/nickna/Conduit/actions/runs/47518936412) | 1.0906 to 1.1494 | +49 to +52.1 | 1.0102 | Repeated miss |
| [PGO off](https://github.com/nickna/Conduit/actions/runs/47531837186) | 0.5794 to 0.6697 | -245 to -111 | 1.0208 | Within |

Archives on Neoverse-N2 include [control 1](https://github.com/nickna/Conduit/actions/runs/47538402641/artifacts/15940662129), [comparison 1](https://github.com/nickna/Conduit/actions/runs/47538402641/artifacts/15941741634), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47538402641/artifacts/15940814281).

Archives on Neoverse-V3 include [control 2](https://github.com/nickna/Conduit/actions/runs/47538402641/artifacts/15941150494).

### Four paced clients on x64

| Metric | 300-call ratio | Difference | Worst control | Decision |
| --- | --- | --- | ---: | --- |
| CPU | 0.6038 to 0.6087 | -143 to -111 ms/stream | 1.0167 | Within |
| Rate | 0.9897 to 1.0154 | -0.019 to +0.028 streams/s | 1.0314 | Within |
| Peak | 0.9806 to 0.9866 | -6.89 to -4.78 MiB | 1.0031 | Within |
| p50 | 0.9840 to 1.0062 | -35.2 to +13.1 ms | 1.0360 | Within |
| Ready | 1.0244 to 1.0474 | +54.8 to +132 ms | 1.0048 | Within |

Paired differences in warmup duration were -0.195 to +0.223 seconds. JIT elapsed time differed by -51.4 to -33.9 ms per validated stream and method compilations by +88.5 to +386.5 per window.

| Earlier study | CPU ratio | CPU difference (ms/stream) | Worst CPU control | CPU decision |
| --- | --- | --- | ---: | --- |
| [Default](https://github.com/nickna/Conduit/actions/runs/47506518073) | 0.8757 to 1.0629 | -29.6 to +12.8 | 1.0071 | Mixed |
| [PGO off](https://github.com/nickna/Conduit/actions/runs/47532225651) | 0.6124 to 0.7880 | -145 to -43.9 | 1.0100 | Within |

Archives on Intel(R) Xeon(R) 6975P-C include [control 1](https://github.com/nickna/Conduit/actions/runs/47538405589/artifacts/15940149641), [control 2](https://github.com/nickna/Conduit/actions/runs/47538405589/artifacts/15941306178).

Archives on AMD EPYC 9V74 80-Core Processor include [comparison 1](https://github.com/nickna/Conduit/actions/runs/47538405589/artifacts/15942226799).

Archives on AMD EPYC 7763 64-Core Processor include [comparison 2](https://github.com/nickna/Conduit/actions/runs/47538405589/artifacts/15941588725).

### Four paced clients on ARM64

| Metric | 300-call ratio | Difference | Worst control | Decision |
| --- | --- | --- | ---: | --- |
| CPU | 0.7508 to 0.7910 | -90.9 to -79.5 ms/stream | 1.0140 | Within |
| Rate | 0.9777 to 0.9820 | -0.0406 to -0.0328 streams/s | 1.0042 | Within |
| Peak | 0.9417 to 0.9797 | -21.5 to -7.45 MiB | 1.0027 | Within |
| p50 | 1.0126 to 1.0216 | +27.6 to +47.2 ms | 1.0031 | Within |
| Ready | 1.0408 to 1.0778 | +116 to +208 ms | 1.0288 | Within |

Paired differences in warmup duration were +0.476 to +0.62 seconds. JIT elapsed time differed by -33 to -32.4 ms per validated stream and method compilations by +326.5 to +425.0 per window.

Neither earlier trial has a matched native set for this workload and target.

Archives on Neoverse-N2 include [control 1](https://github.com/nickna/Conduit/actions/runs/47538405589/artifacts/15940946730), [control 2](https://github.com/nickna/Conduit/actions/runs/47538405589/artifacts/15940408719), [comparison 1](https://github.com/nickna/Conduit/actions/runs/47538405589/artifacts/15941862407), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47538405589/artifacts/15941822450).

## Scope and replay

The ARM64 paced warmup took 0.48–0.62 seconds longer even though measured CPU fell. Both paced targets recorded more method compilations and less compilation time during measurement. Warmup duration comes from the separate warmup client. For the descriptive JIT figures, subtract the before scrape from the after scrape for `system_runtime_dotnet_jit_compilation_time` and `system_runtime_dotnet_jit_compiled_methods`. Convert seconds to milliseconds per validated stream and keep compilation counts per window. These scrapes span a slightly wider interval than the CPU observer. Compilation time can overlap across threads. It cannot establish CPU attribution.

Replay checked 16 trial archives and 28 earlier archives. For the trial, checks covered source trees, published files, runtime settings, launch order, measured results and financial records. Across 240 trial Gateway processes, 6,960 measured streams and 3,960 warmups settled. Expected cost, logged cost and ledger debits each totaled $0.81900000. Holds, missing known charges and indeterminate spend were zero.

The runs cover these two early streaming workloads. They cannot establish late mixed JSON performance, allocation limits, image performance or production readiness. No waiver or rollout is authorized.

Use a clean LF checkout of the trial with Python 3.11 or newer. Save the [index](dotnet11-tier-count.json) and one original trial ZIP in your working directory. The replay recomputes primary and secondary results. The index retains the earlier archive digests, all five earlier metric decisions and the source indexes for separate replay.

~~~sh
python scripts/qualification/replay_stream.py --index dotnet11-tier-count.json PATH_TO_ZIP
~~~

## Why try 300 calls

The [local screening experiment](dotnet11-tier-count-local.json) compared
three successive ten-request windows after one warmup in the two-reader
case. Increasing the threshold can spare infrequently used methods an
extra compilation while keeping feedback for hot code. It can also delay
optimization and move work into later windows. In the forward order, 300
calls reduced process CPU relative to corrected .NET 10 in all three
windows. The 1,000-call variant used more CPU in the third. We started the
native trial before the reverse order finished. There is no claim that
300 is optimal.

The [pinned runtime](https://github.com/dotnet/runtime/blob/v11.0.0/src/coreclr/vm/eeconfig.cpp#L701-L798)
reads the numeric runtime configuration property
`System.Runtime.TieredCompilation.CallCountThreshold`. Its release
[default](https://github.com/dotnet/runtime/blob/v11.0.0/src/coreclr/inc/clrconfigvalues.h#L472-L494)
is 30. Treat this setting as specific to the tested runtime. Recheck the
implementation, process environment and measured costs on upgrade.

Use the [local setup](dotnet11-tiered-pgo-local.md) with the same earlier
Gateway DLL in every .NET 11 arm. In a fresh copy for each variant, start
from the default runtime configuration. Set only the indicated numeric
threshold, disable quick JIT for loops (`loops`), or disable dynamic PGO
(`off`). The index labels corrected .NET 10 as `fixed` and default .NET 11
as `candidate`. Run `slowPair` with three plain windows on cores 16–19 in
the listed order and its reverse. We used total process ticks. Compiler
threads can exit between samples, which interrupted the first analysis.
We rechecked all 16 completed processes without thread attribution.
All 496 requests validated and settled exactly. The machine was shared,
including overlapping tests on other cores. These local orders have no
independent identical-copy controls.
