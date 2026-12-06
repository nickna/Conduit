# Chat and audio with a private pool registration

**Short x64 Chat p95 remains undecided.** The broader matrix showed a 7.32 ms increase. In isolation, all four candidate comparisons were faster by paired medians of 9.96 to 12.42 ms. Only three of the 72 candidate comparisons by launch and reference exceeded the latency allowance. Both comparison hosts were Intel Xeon 6975P-C machines. Time to the provider observation fell in all four paired medians, but these timings cannot identify the cause. The worst reference control ratio was 1.050054, just above the 1.05 limit before rounding. Rate and CPU passed.

Three audio decisions remain open because byte-identical reference copies disagreed. The [broader matrix](dotnet11-isolated-matrix.md) remains relevant to short windows.

* **x64, 1 MiB, one client.** The broader matrix showed 7.2% lower rate and 15.1% higher CPU. In isolation, CPU fell 16.3–21.2% with reliable controls. The candidate rate rose 5.0–12.5%, but the AMD comparison host had a copy ratio of 1.0752. Its copy outpaced the fixed reference in 11 of 18 pairs.
* **x64, 1 MiB, four clients.** CPU now met the limit after an earlier failed control. Completion p50 remains undecided. The earlier candidate results split and the current Intel comparison host failed the p50 copy check at 1.0667. The fixed reference took 4.36 ms longer than its copy by paired median.
* **ARM64, 8 MiB, four clients.** Rate and CPU met the limits. The earlier and current p50 results both lack a reliable control. On the first current control host, a Neoverse-V3, the copy took longer in 12 of 18 pairs. Its paired median difference was +16.39 ms. All four candidate p50 ratios were below one.

The short Chat study has 100 measured calls per process. The separate 1,000-call Chat p99 findings in the broader matrix require their own assessment.

The [candidate](https://github.com/nickna/Conduit/commit/4f333a6d6886411af1243c46863d04d9b4b26c32) reuses managed Gateway EF contexts for detached spend snapshots. Each reservation, invocation and settlement still reads current data. Only the original host factory can opt in. A private dependency injection key keeps unrelated pools from replacing the host pool or receiving its reads. The Admin settings pool uses the shared registration helper. Other reads and writes keep the ordinary factory. Managed Release Gateway and Admin disable dynamic PGO. This study measures Gateway only.

Both copies use the [Responses-corrected .NET 10 reference](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097). Earlier ratios come from the preceding pooled [short](dotnet11-pooled-short.md) and [audio](dotnet11-pooled-audio.md) studies against that same reference. The earlier [build](https://github.com/nickna/Conduit/commit/ba8640fa226633c96ec85fadac4de7d45111f520) ran on separate hosts. Comparing ratios across studies cannot isolate the effect of the private registration.

The 21 decisions include 17 within limits, 4 with a failed control. Failed controls, mixed results and missing comparisons remain undecided. No waiver applies.

## How to read the comparisons

Two control hosts run the reference and an identical published copy. Both must pass the CPU control for the comparison jobs to start. Each comparison host runs both copies and the candidate. Each block uses 18 fresh Gateway processes per build in three balanced launch cycles. All pairs count. The synthetic provider runs on loopback. The driver scrapes metrics before and after each measured window.

For each metric, the median paired ratio between copies must stay at or below 1.05 in both directions in all four blocks. Candidate rate divided by reference rate must reach 0.95. CPU per validated call must stay at or below 1.05 and sampled peak working set at or below 1.10. Completion allows the larger of 5% or 2 ms. Readiness allows the larger of 10% or 50 ms. Apply those allowances per pair before taking the median. Decisions use unrounded values. With valid controls, four passes count as within limits and four misses count as a repeated miss.

Ranges span both references on both comparison hosts. Differences subtract the reference. For the primary metric, read each host row from left to right as copy over fixed, fixed over copy, candidate over fixed and candidate over copy. Worst control covers both directions on every available host. The index also retains all per-process values and paired decisions.

Completion p95 requires 100 measured calls per process and p99 requires 1,000. Smaller tail samples stay descriptive. First-content timing is separate from completion.

## x64 chat-json

The [workflow](https://github.com/nickna/Conduit/actions/runs/47603697776) recorded 100 measured calls and 20 warmups per process at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | --- | --- |
| Rate | 1.2413 to 1.2734 | Within | 1.2332 to 1.2512 | +23.5 to +24.7 requests/s | 1.0154 | Within |
| CPU | 0.7380 to 0.7566 | Within | 0.7302 to 0.7509 | -6.13 to -5.58 ms/request | 1.0254 | Within |
| Peak | 0.9880 to 0.9951 | Within | 0.9869 to 0.9932 | -4.05 to -2.11 MiB | 1.0061 | Within |
| p50 | 0.6738 to 0.7106 | Within | 0.6714 to 0.6937 | -10.3 to -9.55 ms | 1.0168 | Within |
| p95 | 0.7826 to 0.8705 | Within | 0.8331 to 0.8674 | -12.4 to -9.96 ms | 1.0501 | Control failed |
| Ready | 1.0018 to 1.0068 | Within | 1.0032 to 1.0122 | +6.05 to +23.6 ms | 1.0021 | Within |

| Block | Processor | Primary copy ratios | Candidate ratios | Failed copy controls | Archive |
| --- | --- | --- | --- | --- | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47603697776/job/145937435877) | Intel(R) Xeon(R) 6975P-C | 0.9752 / 1.0254 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47603697776/artifacts/15968841560) |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47603697776/job/145937436131) | Intel(R) Xeon(R) 6975P-C | 0.9938 / 1.0063 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47603697776/artifacts/15969455675) |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47603697776/job/145942996962) | Intel(R) Xeon(R) 6975P-C | 1.0061 / 0.9939 | 0.7445 / 0.7302 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47603697776/artifacts/15970306147) |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47603697776/job/145942996966) | Intel(R) Xeon(R) 6975P-C | 0.9909 / 1.0092 | 0.7385 / 0.7509 | p95 | [ZIP](https://github.com/nickna/Conduit/actions/runs/47603697776/artifacts/15969926745) |

## x64 audio-1MiB-c1

The [workflow](https://github.com/nickna/Conduit/actions/runs/47598768074) recorded 20 measured calls and 2 warmups per process at concurrency 1.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | --- | --- |
| Rate | 1.0674 to 1.1233 | Within | 1.0498 to 1.1248 | +1.17 to +3.39 requests/s | 1.0752 | Control failed |
| CPU | 0.8455 to 0.9123 | Within | 0.7876 to 0.8366 | -12.5 to -8.86 ms/request | 1.0463 | Within |
| Peak | 1.0064 to 1.0105 | Within | 1.0117 to 1.0125 | +3.08 to +3.28 MiB | 1.0034 | Within |
| p50 | 0.9132 to 0.9474 | Within | 0.9275 to 0.9549 | -2.08 to -1.27 ms | 1.0218 | Within |
| Ready | 1.0065 to 1.0095 | Within | 1.0243 to 1.0394 | +55.1 to +111 ms | 1.0017 | Within |

| Block | Processor | Primary copy ratios | Candidate ratios | Failed copy controls | Archive |
| --- | --- | --- | --- | --- | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47598768074/job/145921895329) | Intel(R) Xeon(R) 6975P-C | 1.0105 / 0.9896 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598768074/artifacts/15967650054) |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47598768074/job/145921895578) | AMD EPYC 9V74 80-Core Processor | 1.0018 / 0.9982 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598768074/artifacts/15966659164) |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47598768074/job/145933085567) | AMD EPYC 9V74 80-Core Processor | 0.9558 / 1.0463 | 0.7876 / 0.8366 | Rate | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598768074/artifacts/15968686886) |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47598768074/job/145933085564) | AMD EPYC 7763 64-Core Processor | 0.9933 / 1.0068 | 0.8031 / 0.8109 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598768074/artifacts/15969230703) |

## ARM64 audio-8MiB-c4

The [workflow](https://github.com/nickna/Conduit/actions/runs/47598771216) recorded 10 measured calls and 1 warmup per process at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | --- | --- |
| Rate | 1.0408 to 1.1279 | Within | 1.1146 to 1.1678 | +1.04 to +1.48 requests/s | 1.0312 | Within |
| CPU | 0.8640 to 0.8727 | Within | 0.8517 to 0.8849 | -32 to -23.5 ms/request | 1.0377 | Within |
| Peak | 0.9373 to 1.0097 | Within | 0.9161 to 0.9705 | -32.9 to -11.8 MiB | 1.0290 | Within |
| p50 | 0.9908 to 1.0281 | Control failed | 0.9001 to 0.9277 | -29.3 to -24 ms | 1.0840 | Control failed |
| Ready | 1.0038 to 1.0456 | Within | 1.0150 to 1.0466 | +41.6 to +124 ms | 1.0043 | Within |

| Block | Processor | Primary copy ratios | Candidate ratios | Failed copy controls | Archive |
| --- | --- | --- | --- | --- | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47598771216/job/145921905230) | Neoverse-V3 | 1.0158 / 0.9844 | — | p50 | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598771216/artifacts/15966678804) |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47598771216/job/145921905483) | Neoverse-N2 | 1.0090 / 0.9910 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598771216/artifacts/15967442777) |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47598771216/job/145933864504) | Neoverse-N2 | 1.0065 / 0.9936 | 0.8849 / 0.8517 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598771216/artifacts/15968614897) |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47598771216/job/145933864526) | Neoverse-N2 | 1.0377 / 0.9637 | 0.8812 / 0.8531 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598771216/artifacts/15968657825) |

## x64 audio-1MiB-c4

The [workflow](https://github.com/nickna/Conduit/actions/runs/47598547840) recorded 20 measured calls and 2 warmups per process at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | --- | --- |
| Rate | 1.0207 to 1.0782 | Within | 1.0360 to 1.0625 | +1.49 to +4.01 requests/s | 1.0224 | Within |
| CPU | 0.8759 to 0.8933 | Control failed | 0.8909 to 0.9294 | -4.88 to -2.05 ms/request | 1.0228 | Within |
| Peak | 1.0101 to 1.0145 | Within | 1.0126 to 1.0163 | +3.46 to +4.46 MiB | 1.0110 | Within |
| p50 | 0.9404 to 1.0704 | Mixed | 0.9330 to 0.9931 | -5.27 to -0.269 ms | 1.0667 | Control failed |
| Ready | 1.0163 to 1.0241 | Within | 1.0113 to 1.0153 | +22 to +34.8 ms | 1.0100 | Within |

| Block | Processor | Primary copy ratios | Candidate ratios | Failed copy controls | Archive |
| --- | --- | --- | --- | --- | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47598547840/job/145921218521) | Intel(R) Xeon(R) 6975P-C | 0.9888 / 1.0114 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598547840/artifacts/15966896248) |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47598547840/job/145921218754) | Intel(R) Xeon(R) 6975P-C | 1.0228 / 0.9777 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598547840/artifacts/15967275701) |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47598547840/job/145926926861) | INTEL(R) XEON(R) PLATINUM 8573C | 0.9928 / 1.0072 | 0.8969 / 0.9294 | p50 | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598547840/artifacts/15968083090) |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47598547840/job/145926926917) | Intel(R) Xeon(R) 6975P-C | 1.0163 / 0.9840 | 0.9227 / 0.8909 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598547840/artifacts/15967687339) |

## Reading the request timing samples

Each audio process contributes one nearest-rank p50. That is the fifth validated duration out of ten for 8 MiB, or the tenth out of twenty for 1 MiB, sorted by elapsed time. For Chat the index uses the 95th duration of 100 for p95. The index records the request at the relevant rank, its start order and three elapsed intervals on the shared host clock. The synthetic provider records its observation after reading the multipart form or parsing the Chat request body. The first interval therefore includes admission, upload and form parsing. The others run from that observation to the first response write, then through client validation. Medians of separate intervals need not add to the median total. These timings describe variability and do not change the controls or limits.

## Verification and replay

Replay checked 16 measurement ZIPs against GitHub digests, source trees, harness and publication bindings, runtime configurations, balanced order, client observations, per-metric controls and settlement. Across 720 Gateway processes, 27,000 measured calls and 4,500 warmups settled. Expected cost, logged cost and ledger debits each totaled 13.99500000 USD in the fixture. Holds, missing known charges and indeterminate spend were zero.

Audio costs 0.00125 USD per call and Chat costs 0.000075 USD. First-content timing was present for 27,000 measured calls.

These measurements use host-published binaries. Allocation limits, packaged images and production rollout require separate evidence. To replay a measurement archive, use Python 3.11 or newer in a clean LF checkout of the [qualification source](https://github.com/nickna/Conduit/commit/4f333a6d6886411af1243c46863d04d9b4b26c32). Save the [index](dotnet11-isolated-audio.json) and the original ZIP in that directory.

~~~sh
python scripts/qualification/replay_stream.py --index dotnet11-isolated-audio.json PATH_TO_MEASUREMENT_ZIP
~~~
