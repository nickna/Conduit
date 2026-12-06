# Native Responses and tool calls with Gateway dynamic PGO disabled

**Standard tool calls met all seven limits on x64 and ARM64. Responses JSON met six on each. Responses p95 remains undecided in this six-pair study on both targets.** The reference copies disagreed by more than 5% on p95. The candidate completed those requests faster in all four comparisons on each target, but the controls prevent acceptance for that metric. Overall, 26 of 28 decisions were within limits. None showed a repeatable miss.

Across these workloads the trial served 9.5–30.6% more requests per second and used 18.4–32.4% less CPU per validated request than the .NET 10 references. The previous study left x64 tool p95 and p99 and ARM64 tool rate, p50 and p99 unresolved. All five met their limits here. Responses p95 had valid controls in the previous study. Those controls apply only to that study.

The [trial](https://github.com/nickna/Conduit/commit/a846e7697daf7ccc55ee5fc5ddd8b283de279fbc) sets `System.Runtime.TieredPGO=false` only in the managed Release Gateway. The [preceding spend projection](https://github.com/nickna/Conduit/commit/bd5ae502ac47358e69bb68513de308d18553b084) used the runtime default. Both studies compare with [Responses-corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) and a byte-identical copy. They ran on separate hosts. Differences between studies cannot isolate the effect of the setting.

The [Responses](https://github.com/nickna/Conduit/actions/runs/47531865449) and [tool](https://github.com/nickna/Conduit/actions/runs/47531868037) studies used native Linux hosts, published JIT builds, isolated stores and a loopback provider. The candidate used SDK 11.0.100 and runtime 11.0.0. Both references used SDK 10.0.404 and runtime 10.0.15. Each build in each block ran six fresh processes in balanced order. Each process served four concurrent clients, with 100 warmups and 1,000 measured requests.

Both workflows succeeded. They check collection and the primary rate controls. Performance acceptance requires reviewing the remaining metrics independently.

## Independent decisions

Check each metric separately. Both directions between identical references must stay at or below 1.05 in each of two dedicated controls and both comparison blocks. Require throughput of at least 0.95, CPU at most 1.05 and sampled peak working set at most 1.10. Completion latency allows the larger of 5% or 2 ms. Readiness allows the larger of 10% or 50 ms. For these time limits compare each paired observation against its allowance before taking the median. Decisions use unrounded values.

Each range spans the four candidate-to-reference paired medians. Four valid successes count as within, four valid misses as a repeated miss. Mixed results and failed controls remain unresolved. Differences are candidate minus reference. A limit miss with a failed control remains descriptive. CPU measures Gateway process time per validated request across the measurement window. Peak is sampled working set. Ready measures startup. First content is descriptive.

### Responses JSON on x64

| Metric | Previous ratios and decision | Trial ratios | Trial difference | Worst trial control | Trial decision |
| --- | --- | --- | --- | ---: | --- |
| Rate | 1.0053 to 1.0278, within | 1.2110 to 1.3063 | +25.1 to +31.5 requests/s | 1.0138 | Within |
| CPU | 0.9273 to 0.9591, within | 0.6828 to 0.7113 | -7.29 to -5.62 ms/request | 1.0176 | Within |
| Peak | 1.0195 to 1.0231, within | 1.0055 to 1.0203 | +1.86 to +6.69 MiB | 1.0137 | Within |
| p50 | 0.9561 to 0.9833, within | 0.7449 to 0.8092 | -9.36 to -5.91 ms | 1.0210 | Within |
| p95 | 0.9480 to 1.0147, within | 0.8212 to 0.8795 | -10.2 to -6.51 ms | 1.0724 | Control failed |
| p99 | 0.9398 to 1.0174, within | 0.8044 to 0.8542 | -18.5 to -13.2 ms | 1.0326 | Within |
| Ready | 1.0046 to 1.0296, within | 0.9418 to 0.9921 | -187 to -21.4 ms | 1.0442 | Within |

p95 controls exceeded 1.05 in [comparison 1](https://github.com/nickna/Conduit/actions/runs/47531865449/job/145713465821) copy/fixed 1.0724, [comparison 2](https://github.com/nickna/Conduit/actions/runs/47531865449/job/145713465784) fixed/copy 1.0540.

Archives on AMD EPYC 7763 64-Core Processor include [control 1](https://github.com/nickna/Conduit/actions/runs/47531865449/artifacts/15937208929), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47531865449/artifacts/15938083901).

Archives on Intel(R) Xeon(R) 6975P-C include [control 2](https://github.com/nickna/Conduit/actions/runs/47531865449/artifacts/15937443091).

Archives on Intel(R) Xeon(R) Platinum 8370C CPU @ 2.80GHz include [comparison 1](https://github.com/nickna/Conduit/actions/runs/47531865449/artifacts/15937674756).

### Responses JSON on ARM64

| Metric | Previous ratios and decision | Trial ratios | Trial difference | Worst trial control | Trial decision |
| --- | --- | --- | --- | ---: | --- |
| Rate | 0.9704 to 0.9774, within | 1.1096 to 1.1906 | +20.4 to +26.4 requests/s | 1.0424 | Within |
| CPU | 0.9923 to 1.0008, within | 0.7490 to 0.8159 | -5.23 to -1.86 ms/request | 1.0485 | Within |
| Peak | 1.0047 to 1.0297, within | 0.9970 to 1.0166 | -1.01 to +5.6 MiB | 1.0160 | Within |
| p50 | 1.0083 to 1.0279, within | 0.8207 to 0.8870 | -6 to -1.91 ms | 1.0400 | Within |
| p95 | 1.0037 to 1.0409, within | 0.8927 to 0.9828 | -4.98 to -0.43 ms | 1.0971 | Control failed |
| p99 | 0.9818 to 1.0440, within | 0.8180 to 0.9583 | -14.4 to -1.79 ms | 1.0438 | Within |
| Ready | 1.0364 to 1.0600, within | 0.9400 to 1.0001 | -117 to +0.264 ms | 1.0224 | Within |

p95 controls exceeded 1.05 in [control 1](https://github.com/nickna/Conduit/actions/runs/47531865449/job/145710637435) copy/fixed 1.0971.

Archives on Neoverse-N2 include [control 1](https://github.com/nickna/Conduit/actions/runs/47531865449/artifacts/15938297007), [control 2](https://github.com/nickna/Conduit/actions/runs/47531865449/artifacts/15938147831), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47531865449/artifacts/15938935987).

Archives on Neoverse-V3 include [comparison 1](https://github.com/nickna/Conduit/actions/runs/47531865449/artifacts/15937664270).

### Standard tool calls on x64

| Metric | Previous ratios and decision | Trial ratios | Trial difference | Worst trial control | Trial decision |
| --- | --- | --- | --- | ---: | --- |
| Rate | 0.9924 to 1.0043, within | 1.1117 to 1.1610 | +10.5 to +11.5 requests/s | 1.0206 | Within |
| CPU | 0.9789 to 0.9896, within | 0.6758 to 0.7985 | -9.06 to -3.92 ms/request | 1.0265 | Within |
| Peak | 1.0313 to 1.0399, within | 1.0189 to 1.0320 | +6.31 to +10.5 MiB | 1.0202 | Within |
| p50 | 0.9918 to 1.0033, within | 0.8415 to 0.8799 | -8.48 to -4.89 ms | 1.0280 | Within |
| p95 | 0.9567 to 1.0149, control failed | 0.9080 to 0.9554 | -6.68 to -2.37 ms | 1.0443 | Within |
| p99 | 0.9984 to 1.0582, mixed | 0.8154 to 0.8361 | -18.5 to -14.9 ms | 1.0245 | Within |
| Ready | 1.0065 to 1.0133, within | 0.9602 to 0.9717 | -93.9 to -60.1 ms | 1.0279 | Within |

Archives on Intel(R) Xeon(R) 6975P-C include [control 1](https://github.com/nickna/Conduit/actions/runs/47531868037/artifacts/15937294155), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47531868037/artifacts/15939015522).

Archives on AMD EPYC 7763 64-Core Processor include [control 2](https://github.com/nickna/Conduit/actions/runs/47531868037/artifacts/15938242508), [comparison 1](https://github.com/nickna/Conduit/actions/runs/47531868037/artifacts/15939275154).

### Standard tool calls on ARM64

| Metric | Previous ratios and decision | Trial ratios | Trial difference | Worst trial control | Trial decision |
| --- | --- | --- | --- | ---: | --- |
| Rate | 0.9494 to 0.9658, mixed | 1.0947 to 1.1121 | +7.31 to +8.2 requests/s | 1.0134 | Within |
| CPU | 0.9928 to 1.0104, within | 0.7863 to 0.8016 | -5.83 to -5.13 ms/request | 1.0255 | Within |
| Peak | 1.0259 to 1.0374, within | 0.9953 to 1.0331 | -1.64 to +11.3 MiB | 1.0100 | Within |
| p50 | 1.0275 to 1.0506, mixed | 0.8825 to 0.8980 | -6.26 to -5.13 ms | 1.0091 | Within |
| p95 | 0.9864 to 1.0193, within | 0.9126 to 0.9463 | -5.73 to -3.26 ms | 1.0319 | Within |
| p99 | 1.0241 to 1.0822, control failed | 0.8132 to 0.8536 | -18.7 to -13.8 ms | 1.0367 | Within |
| Ready | 1.0306 to 1.0531, within | 0.9739 to 1.0014 | -72.4 to +3.64 ms | 1.0209 | Within |

Archives on Neoverse-N2 include [control 1](https://github.com/nickna/Conduit/actions/runs/47531868037/artifacts/15938302005), [comparison 1](https://github.com/nickna/Conduit/actions/runs/47531868037/artifacts/15938308163), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47531868037/artifacts/15938790771).

Archives on Neoverse-V3 include [control 2](https://github.com/nickna/Conduit/actions/runs/47531868037/artifacts/15938037727).

## Why Responses p95 stays open

The two x64 comparison blocks disagreed in opposite directions. The ARM64 dedicated control had four of six copy-to-reference p95 ratios above 1.05. All blocks balanced execution positions. The two x64 blocks used the same sequence of six permutations.

The slowest calls clustered early. In the three affected blocks, rank the 1,000 measured calls in each reference process by validated completion time and keep the slowest 50. Of those 1,800 calls, 1,339 (74.4%) started among the first 400 measured requests per process. The harness uses a separate client process for the 100 warmups. Across the six groups formed by reference copy and block, median time from client start to provider acceptance for those slow calls ranged from 41 to 52 ms. The corresponding provider acceptance to final flush medians were under 0.06 ms. The first interval includes client, Gateway and scheduling time. The measurements do not isolate a cause. No calls or runs were dropped from the decisions.

## Scope and replay

Replay checked 16 trial archives and all 16 matching archives from the previous study. Checks covered original ZIP digests, source trees, harness inputs, published files, run order, measured client results and financial receipts. The following totals cover the trial only. Across 240 Gateway processes, 240,000 measured calls and 24,000 warmups settled. Expected cost, logged cost and ledger debits each totaled $19.80000000. Holds, missing known charges and indeterminate spend were zero.

Each .NET 10 reference matched its local copy byte for byte. The two ARM64 tool comparisons used the same two reference Gateway DLL hashes as the previous study, in reverse block order. Only the candidate Gateway runtime configuration changed among runtime configuration files. Removing its single new TieredPGO entry reproduced the previous JSON settings. Rebuilt candidate and harness assemblies and symbols have different hashes across studies. Replay uses the original bytes. The harness C# and project files matched.

As an additional comparison, mask the embedded revision, COFF timestamp, module GUID, CodeView timestamp and PDB identity and checksum. All candidate and harness DLLs then matched their previous counterparts except the x64 Responses comparison 2 Gateway. Its metadata numbers the two compiler-generated anonymous delegates in the opposite order from comparison 1. The archived candidate source and runtime settings match across both jobs. Retain both binary hashes and both results.

Published runtime configuration establishes the requested setting. The harness does not probe its effective value inside the process. These results cover host-published Gateway workloads. Managed allocations, packaged image performance and production capacity remain separate. No waiver or rollout is authorized.

Compare the [previous study](dotnet11-billing-trial.md). To replay a trial archive, use a clean LF checkout of the trial with Python 3.11 or newer. Save the [JSON index](dotnet11-tiered-pgo-core.json) and one original ZIP alongside it in your working directory.

~~~sh
python scripts/qualification/replay_stream.py --index dotnet11-tiered-pgo-core.json PATH_TO_ZIP
~~~
