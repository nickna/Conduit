# Single-client audio with pooled spend reads

**All ten decisions met the limits for 1 MiB audio with one client.** The [broader matrix](dotnet11-pooled-matrix.md) had reported 6.9% lower x64 throughput and 8.5% higher ARM64 CPU. In the isolated comparisons, x64 throughput rose 6.7–12.3% and ARM64 CPU fell 14.2–16.1%. Both x64 comparisons ran on Intel Xeon 6975P-C hosts and both ARM64 comparisons ran on Neoverse-N2. These results leave the broader observations intact and do not cover V3 comparison hosts.

The [candidate](https://github.com/nickna/Conduit/commit/ba8640fa226633c96ec85fadac4de7d45111f520) reuses managed Gateway EF contexts for detached spend snapshots. Each reservation, invocation and settlement still reads current data. Only the original host factory can opt in. The Admin settings pool uses the shared registration helper. Other reads and writes keep the ordinary factory. Managed Release Gateway and Admin disable dynamic PGO. This study measures Gateway only.

Both copies use the [Responses-corrected .NET 10 reference](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097). The earlier integrated audio studies used four clients for the corresponding cases. The [four-client comparisons](dotnet11-pooled-short.md) use independent hosts and remain separate.

The 10 decisions include 10 within limits. Failed controls, mixed results and missing comparisons remain undecided. No waiver applies.

## How to read the comparisons

Two control hosts run the reference and an identical published copy. Both must pass the CPU control for the comparison jobs to start. Each comparison host runs both copies and the candidate. Each block uses 18 fresh Gateway processes per build in three balanced launch cycles. All pairs count. The synthetic provider runs on loopback. The driver scrapes metrics before and after each measured window.

For each metric, the median paired ratio between copies must stay at or below 1.05 in both directions in all four blocks. Candidate rate divided by reference rate must reach 0.95. CPU per validated call must stay at or below 1.05 and sampled peak working set at or below 1.10. Completion allows the larger of 5% or 2 ms. Readiness allows the larger of 10% or 50 ms. Apply those allowances per pair before taking the median. Decisions use unrounded values. With valid controls, four passes count as within limits and four misses count as a repeated miss.

Ranges span both references on both comparison hosts. Differences subtract the reference. For the primary metric, read each host row from left to right as copy over fixed, fixed over copy, candidate over fixed and candidate over copy. Worst control covers both directions on every available host. The index also retains all per-process values and paired decisions.

Each process has 20 measured calls. Neither p95 nor p99 qualifies for a decision. First-content timing is separate from completion.

## x64 audio-1MiB-c1

The [workflow](https://github.com/nickna/Conduit/actions/runs/47591485426) recorded 20 measured calls and 2 warmups per process at concurrency 1.

| Metric | Candidate ratio | Difference | Worst control | Decision |
| --- | --- | --- | --- | --- |
| Rate | 1.0674 to 1.1233 | +2.73 to +4.87 requests/s | 1.0381 | Within |
| CPU | 0.8455 to 0.9123 | -4.77 to -2.73 ms/request | 1.0209 | Within |
| Peak | 1.0064 to 1.0105 | +1.68 to +2.72 MiB | 1.0050 | Within |
| p50 | 0.9132 to 0.9474 | -1.67 to -1.04 ms | 1.0259 | Within |
| Ready | 1.0065 to 1.0095 | +12.5 to +18.3 ms | 1.0016 | Within |

| Block | Processor | Primary copy ratios | Candidate ratios | Failed copy controls | Archive |
| --- | --- | --- | --- | --- | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47591485426/job/145898666466) | Intel(R) Xeon(R) 6975P-C | 1.0209 / 0.9797 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47591485426/artifacts/15963339714) |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47591485426/job/145898666209) | AMD EPYC 7763 64-Core Processor | 1.0186 / 0.9817 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47591485426/artifacts/15964047297) |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47591485426/job/145908391681) | Intel(R) Xeon(R) 6975P-C | 0.9817 / 1.0187 | 0.8455 / 0.9079 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47591485426/artifacts/15964462826) |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47591485426/job/145908391690) | Intel(R) Xeon(R) 6975P-C | 0.9891 / 1.0111 | 0.8559 / 0.9123 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47591485426/artifacts/15964748314) |

## ARM64 audio-1MiB-c1

The [workflow](https://github.com/nickna/Conduit/actions/runs/47592024593) recorded 20 measured calls and 2 warmups per process at concurrency 1.

| Metric | Candidate ratio | Difference | Worst control | Decision |
| --- | --- | --- | --- | --- |
| Rate | 1.0993 to 1.1346 | +2.24 to +3.15 requests/s | 1.0337 | Within |
| CPU | 0.8387 to 0.8582 | -9.93 to -8.53 ms/request | 1.0131 | Within |
| Peak | 1.0129 to 1.0167 | +3.47 to +4.49 MiB | 1.0017 | Within |
| p50 | 0.8953 to 0.9326 | -3.83 to -2.47 ms | 1.0339 | Within |
| Ready | 1.0171 to 1.0409 | +44.3 to +106 ms | 1.0061 | Within |

| Block | Processor | Primary copy ratios | Candidate ratios | Failed copy controls | Archive |
| --- | --- | --- | --- | --- | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47592024593/job/145900374371) | Neoverse-V3 | 1.0020 / 0.9983 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47592024593/artifacts/15964103329) |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47592024593/job/145900374661) | Neoverse-N2 | 1.0110 / 0.9891 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47592024593/artifacts/15964018891) |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47592024593/job/145912223311) | Neoverse-N2 | 0.9871 / 1.0131 | 0.8387 / 0.8582 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47592024593/artifacts/15966322195) |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47592024593/job/145912223416) | Neoverse-N2 | 0.9908 / 1.0093 | 0.8476 / 0.8511 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47592024593/artifacts/15965229344) |

## Verification and replay

Replay checked 8 measurement ZIPs against GitHub digests, source trees, harness and publication bindings, runtime configurations, balanced order, client observations, per-metric controls and settlement. Across 360 Gateway processes, 7,200 measured calls and 720 warmups settled. Expected cost, logged cost and ledger debits each totaled 9.90000000 USD in the fixture. Holds, missing known charges and indeterminate spend were zero.

Audio costs 0.00125 USD per call. First-content timing was present for 7,200 measured calls.

These measurements use host-published binaries. Allocation limits, packaged images and production rollout require separate evidence. To replay a measurement archive, use Python 3.11 or newer in a clean LF checkout of the [qualification source](https://github.com/nickna/Conduit/commit/ba8640fa226633c96ec85fadac4de7d45111f520). Save the [index](dotnet11-pooled-audio.json) and the original ZIP in that directory.

~~~sh
python scripts/qualification/replay_stream.py --index dotnet11-pooled-audio.json PATH_TO_MEASUREMENT_ZIP
~~~
