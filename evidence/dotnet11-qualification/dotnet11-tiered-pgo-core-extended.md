# Native Responses with 18 pairs per block

**All seven Responses JSON metrics met their limits on both targets in the 18-pair study.** The largest p95 ratio between reference copies was 1.0294 on x64 and 1.0116 on ARM64. Candidate p95 was 4.6–9.6% lower on x64 and 6.1–9.3% lower on ARM64. The workflow succeeded. Independent checks included every secondary metric.

The [earlier six-pair study](dotnet11-tiered-pgo-core.md) left Responses p95 undecided on both targets because identical references disagreed. Those decisions stand. This study uses independent hosts and three complete six-run cycles per block. All 18 pairs contribute to each decision. No earlier samples are pooled or replaced.

The [extended run](https://github.com/nickna/Conduit/actions/runs/47534687352) used [the longer protocol](https://github.com/nickna/Conduit/commit/3564c6aff646ab89f66c8851a2adf516853b60ff) to compare [the unchanged trial source](https://github.com/nickna/Conduit/commit/a846e7697daf7ccc55ee5fc5ddd8b283de279fbc) with [the same Responses-corrected .NET 10 reference](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) and its byte-identical local copy. Only workflow and harness files changed from [the earlier trial](https://github.com/nickna/Conduit/commit/a846e7697daf7ccc55ee5fc5ddd8b283de279fbc). The host-published Release Gateway uses SDK 11.0.100 and runtime 11.0.0. References use SDK 10.0.404 and runtime 10.0.15. The archived runtime configurations match the earlier study. Only the candidate Gateway sets `System.Runtime.TieredPGO=false`. The harness does not probe the effective setting in process.

## Measurement and decisions

Each block starts 18 fresh processes per build. Four clients use the same loopback provider workload, with 100 warmups followed by 1,000 measured requests per process. Logical request IDs gain a digit at run 10 and match across builds in each pair. Each six-run cycle balances all execution positions. The second cycle reverses the first sequence. Comparisons rotate the third cycle by three positions.

For each metric separately, the median ratio between reference copies must stay at or below 1.05 in both directions in both dedicated controls and both comparison blocks. Compare the trial against both copies in each comparison block. Require rate of at least 0.95, CPU per validated request at most 1.05 and sampled peak working set at most 1.10. Completion allows the larger of 5% or 2 ms, readiness the larger of 10% or 50 ms. Apply time allowances per pair before taking the median. Use unrounded values. Four valid successes count as within, four valid misses as a repeated miss. Mixed results and failed controls remain unresolved.

Ranges cover four paired medians. Differences subtract each reference from the trial. CPU measures process time across the measurement window.

### x64

| Metric | Original six pairs | Extended ratio | Extended difference | Worst extended control | Extended decision |
| --- | --- | --- | --- | ---: | --- |
| Rate | Within | 1.1683 to 1.1998 | +24 to +27.6 requests/s | 1.0048 | Within |
| CPU | Within | 0.7451 to 0.7778 | -4.79 to -3.17 ms/request | 1.0043 | Within |
| Peak | Within | 1.0112 to 1.0227 | +3.7 to +7.41 MiB | 1.0058 | Within |
| p50 | Within | 0.8043 to 0.8372 | -5.8 to -3.78 ms | 1.0093 | Within |
| p95 | Control failed | 0.9044 to 0.9543 | -4.66 to -1.69 ms | 1.0294 | Within |
| p99 | Within | 0.8235 to 0.8531 | -12.2 to -9.84 ms | 1.0428 | Within |
| Ready | Within | 0.9499 to 0.9656 | -96.5 to -88.9 ms | 1.0038 | Within |

| Archive | CPU model | Worst p95 control in cycles 1, 2 and 3 | Worst p95 control across all 18 |
| --- | --- | --- | ---: |
| [control 1](https://github.com/nickna/Conduit/actions/runs/47534687352/artifacts/15939631680) | Intel(R) Xeon(R) 6975P-C | 1.0035, 1.0077, 1.0432 | 1.0154 |
| [control 2](https://github.com/nickna/Conduit/actions/runs/47534687352/artifacts/15940170103) | Intel(R) Xeon(R) 6975P-C | 1.0558, 1.0201, 1.0283 | 1.0237 |
| [comparison 1](https://github.com/nickna/Conduit/actions/runs/47534687352/artifacts/15941087626) | INTEL(R) XEON(R) PLATINUM 8573C | 1.0025, 1.0090, 1.0135 | 1.0002 |
| [comparison 2](https://github.com/nickna/Conduit/actions/runs/47534687352/artifacts/15941226838) | Intel(R) Xeon(R) 6975P-C | 1.0294, 1.0560, 1.0023 | 1.0294 |

### ARM64

| Metric | Original six pairs | Extended ratio | Extended difference | Worst extended control | Extended decision |
| --- | --- | --- | --- | ---: | --- |
| Rate | Within | 1.1445 to 1.1583 | +17.3 to +21.4 requests/s | 1.0038 | Within |
| CPU | Within | 0.7634 to 0.7820 | -4.29 to -4.12 ms/request | 1.0053 | Within |
| Peak | Within | 1.0116 to 1.0212 | +3.95 to +7.08 MiB | 1.0062 | Within |
| p50 | Within | 0.8454 to 0.8480 | -4.74 to -4.32 ms | 1.0053 | Within |
| p95 | Control failed | 0.9066 to 0.9393 | -3.78 to -2.57 ms | 1.0116 | Within |
| p99 | Within | 0.8066 to 0.8833 | -14.6 to -9.02 ms | 1.0324 | Within |
| Ready | Within | 0.9684 to 0.9772 | -87.9 to -61.3 ms | 1.0021 | Within |

| Archive | CPU model | Worst p95 control in cycles 1, 2 and 3 | Worst p95 control across all 18 |
| --- | --- | --- | ---: |
| [control 1](https://github.com/nickna/Conduit/actions/runs/47534687352/artifacts/15939398280) | Neoverse-N2 | 1.0182, 1.0096, 1.0044 | 1.0105 |
| [control 2](https://github.com/nickna/Conduit/actions/runs/47534687352/artifacts/15939583692) | Neoverse-V3 | 1.0099, 1.0093, 1.0043 | 1.0016 |
| [comparison 1](https://github.com/nickna/Conduit/actions/runs/47534687352/artifacts/15941252474) | Neoverse-N2 | 1.0015, 1.0238, 1.0417 | 1.0078 |
| [comparison 2](https://github.com/nickna/Conduit/actions/runs/47534687352/artifacts/15940767891) | Neoverse-N2 | 1.0368, 1.0110, 1.0045 | 1.0116 |

The cycle columns show the larger of the two directional control medians within each six-run segment. They describe variation inside a block. The final column recomputes both medians over all 18 pairs before selecting the larger one.

## Scope and replay

Replay checked 8 original ZIP digests, source trees, harness bindings, published files, process order, client measurements and financial receipts. Across 360 fresh Gateway processes, 360,000 measured requests and 36,000 warmups settled. Expected cost, logged cost and ledger debits each totaled $29.70000000. Holds, missing known charges and indeterminate spend were zero.

Two individual six-pair segments exceeded 1.05 for p95, both on x64. Control 2 reached 1.0558 in its first cycle and comparison 2 reached 1.0560 in its second. Both remain visible above. No segment was excluded.

Every reference Gateway entry assembly had the same hash across these eight jobs. All four candidate entry assemblies also shared a single hash. That candidate hash matched three of the four earlier Responses comparison jobs. The earlier x64 comparison 2 used the other build described in the six-pair report. Original archive digests and file bindings govern replay.

These results apply to this native Linux Responses workload. They grant no allocation waiver, production rollout or general performance approval.

Use Python 3.11 or newer with a clean LF checkout of the extended revision. Save the [index](dotnet11-tiered-pgo-core-extended.json) and an original archive in the working directory.

~~~sh
python scripts/qualification/replay_stream.py --index dotnet11-tiered-pgo-core-extended.json PATH_TO_ZIP
~~~
