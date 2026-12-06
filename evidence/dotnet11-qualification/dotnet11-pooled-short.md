# Chat, audio and fast streaming with pooled spend reads

**Chat passed all six checks. Audio throughput met the limits in isolation. The fast ARM64 transfer and two audio cases still have undecided metrics.** Keep the [broader matrix](dotnet11-pooled-matrix.md) alongside these results. Each isolated case starts with a fresh process and retains its original warmup and request count.

* On x64, the 1 MiB four-client audio rate rose 2.1–7.8% in isolation. The broader matrix recorded a 6.0% loss. Completion p50 split here. On the AMD comparison host, 10 of 18 pairs exceeded the time allowance against the fixed reference. The paired median divided by its allowance was 1.0194. The other copy and both Intel comparisons passed. An independent CPU copy check on AMD reached 1.0631, so CPU remains undecided despite lower observed values.
* On ARM64, all five 1 MiB metrics passed. The 8 MiB rate rose 4.1–12.8% in isolation after the broader matrix recorded a 7.7% loss. All four observed p50 ratios were within the allowance, but a copy ratio of 1.0726 leaves p50 undecided.
* Both unrestricted fast transfer comparisons landed on Neoverse-V3. The first missed rate and p50 against both references. The second met both limits. Both delivered first content earlier and spent longer reading the rest. The interval from the final body read through validation was 0.7–13.0 ms shorter by paired median. The slowdown therefore occurred during delivery. These timings alone cannot isolate transport, scheduling or application work.

The combined 1 MiB four-client audio workflow ended in failure because of the x64 CPU control. All four comparison jobs supplied complete evidence. The report retains that failure and checks every other metric independently.

The [candidate](https://github.com/nickna/Conduit/commit/ba8640fa226633c96ec85fadac4de7d45111f520) reuses managed Gateway EF contexts for detached spend snapshots. Each reservation, invocation and settlement still reads current data. Only the original host factory can opt in. The Admin settings pool uses the shared registration helper. Other reads and writes keep the ordinary factory. Managed Release Gateway and Admin disable dynamic PGO. This study measures Gateway only.

Both copies use the [Responses-corrected .NET 10 reference](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097). Earlier ratios come from the integrated [short](dotnet11-integrated-short.md) and [audio](dotnet11-integrated-audio.md) studies against that same reference. The earlier [build](https://github.com/nickna/Conduit/commit/d5a5852bea5ca3b6428d71ad0c912c580ca655f1) ran on separate hosts. Comparing ratios across studies cannot isolate the effect of context reuse.

The 26 decisions include 21 within limits, 2 with a failed control, 3 mixed. Failed controls, mixed results and missing comparisons remain undecided. No waiver applies.

The [single-client audio study](dotnet11-pooled-audio.md) covers both targets. The [processor-specific study](dotnet11-pooled-v3.md) reports the separate fast transfer on Neoverse-V3.

## How to read the comparisons

Two control hosts run the reference and an identical published copy. Both must pass the CPU control for the comparison jobs to start. Each comparison host runs both copies and the candidate. Each block uses 18 fresh Gateway processes per build in three balanced launch cycles. All pairs count. The synthetic provider runs on loopback. The driver scrapes metrics before and after each measured window.

For each metric, the median paired ratio between copies must stay at or below 1.05 in both directions in all four blocks. Candidate rate divided by reference rate must reach 0.95. CPU per validated call must stay at or below 1.05 and sampled peak working set at or below 1.10. Completion allows the larger of 5% or 2 ms. Readiness allows the larger of 10% or 50 ms. Apply those allowances per pair before taking the median. Decisions use unrounded values. With valid controls, four passes count as within limits and four misses count as a repeated miss.

Ranges span both references on both comparison hosts. Differences subtract the reference. For the primary metric, read each host row from left to right as copy over fixed, fixed over copy, candidate over fixed and candidate over copy. Worst control covers both directions on every available host. The index also retains all per-process values and paired decisions.

Completion p95 requires 100 measured calls per process and p99 requires 1,000. Smaller tail samples stay descriptive. First-content timing is separate from completion.

## x64 chat-json

The [workflow](https://github.com/nickna/Conduit/actions/runs/47586247222) recorded 100 measured calls and 20 warmups per process at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | --- | --- |
| Rate | 1.1743 to 1.2175 | Within | 1.2413 to 1.2734 | +23.8 to +26 requests/s | 1.0070 | Within |
| CPU | 0.7621 to 0.7735 | Within | 0.7380 to 0.7566 | -6.01 to -5.53 ms/request | 1.0055 | Within |
| Peak | 0.9929 to 0.9984 | Within | 0.9880 to 0.9951 | -3.72 to -1.51 MiB | 1.0087 | Within |
| p50 | 0.7557 to 0.8021 | Within | 0.6738 to 0.7106 | -10.7 to -9.04 ms | 1.0343 | Within |
| p95 | 0.8261 to 0.9029 | Control failed | 0.7826 to 0.8705 | -17.2 to -9.52 ms | 1.0264 | Within |
| Ready | 0.9942 to 1.0165 | Within | 1.0018 to 1.0068 | +3.5 to +13 ms | 1.0031 | Within |

| Block | Processor | Primary copy ratios | Candidate ratios | Failed copy controls | Archive |
| --- | --- | --- | --- | --- | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47586247222/job/145881845703) | Intel(R) Xeon(R) 6975P-C | 1.0002 / 0.9998 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586247222/artifacts/15962392017) |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47586247222/job/145881845332) | Intel(R) Xeon(R) 6975P-C | 1.0037 / 0.9964 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586247222/artifacts/15962810895) |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47586247222/job/145895903392) | Intel(R) Xeon(R) 6975P-C | 1.0055 / 0.9946 | 0.7566 / 0.7407 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586247222/artifacts/15964039157) |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47586247222/job/145895903338) | Intel(R) Xeon(R) 6975P-C | 0.9980 / 1.0020 | 0.7380 / 0.7409 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586247222/artifacts/15964391187) |

## x64 audio-1MiB-c4

The [workflow](https://github.com/nickna/Conduit/actions/runs/47586249615) recorded 20 measured calls and 2 warmups per process at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | --- | --- |
| Rate | 1.0530 to 1.1237 | Within | 1.0207 to 1.0782 | +1.24 to +5.05 requests/s | 1.0162 | Within |
| CPU | 0.8627 to 0.8811 | Within | 0.8759 to 0.8933 | -3.58 to -3.08 ms/request | 1.0631 | Control failed |
| Peak | 1.0161 to 1.0196 | Within | 1.0101 to 1.0145 | +2.72 to +3.92 MiB | 1.0013 | Within |
| p50 | 0.8659 to 1.0034 | Control failed | 0.9404 to 1.0704 | -2.59 to +3.19 ms | 1.0185 | Mixed |
| Ready | 0.9862 to 1.0128 | Within | 1.0163 to 1.0241 | +32.4 to +54.2 ms | 1.0059 | Within |

| Block | Processor | Primary copy ratios | Candidate ratios | Failed copy controls | Archive |
| --- | --- | --- | --- | --- | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47586249615/job/145881853628) | Intel(R) Xeon(R) 6975P-C | 1.0233 / 0.9773 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586249615/artifacts/15961408953) |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47586249615/job/145881853673) | INTEL(R) XEON(R) PLATINUM 8573C | 1.0247 / 0.9759 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586249615/artifacts/15962371198) |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47586249615/job/145894077375) | Intel(R) Xeon(R) 6975P-C | 0.9860 / 1.0142 | 0.8759 / 0.8834 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586249615/artifacts/15963920219) |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47586249615/job/145894077434) | AMD EPYC 9V74 80-Core Processor | 1.0631 / 0.9407 | 0.8933 / 0.8843 | CPU | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586249615/artifacts/15963068647) |

## ARM64 audio-1MiB-c4

The [workflow](https://github.com/nickna/Conduit/actions/runs/47586249615) recorded 20 measured calls and 2 warmups per process at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | --- | --- |
| Rate | 1.0160 to 1.1278 | Within | 1.0815 to 1.1229 | +3.31 to +5 requests/s | 1.0291 | Within |
| CPU | 0.8457 to 0.9470 | Within | 0.8709 to 0.8893 | -6.38 to -5.16 ms/request | 1.0216 | Within |
| Peak | 1.0131 to 1.0173 | Within | 1.0146 to 1.0194 | +4.05 to +5.53 MiB | 1.0059 | Within |
| p50 | 0.9018 to 0.9928 | Control failed | 0.9205 to 0.9360 | -5.52 to -4.11 ms | 1.0303 | Within |
| Ready | 1.0211 to 1.0426 | Within | 1.0150 to 1.0409 | +38.3 to +109 ms | 1.0034 | Within |

| Block | Processor | Primary copy ratios | Candidate ratios | Failed copy controls | Archive |
| --- | --- | --- | --- | --- | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47586249615/job/145881853428) | Neoverse-N2 | 0.9876 / 1.0125 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586249615/artifacts/15961629539) |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47586249615/job/145881853646) | Neoverse-N2 | 1.0073 / 0.9928 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586249615/artifacts/15962841583) |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47586249615/job/145897059315) | Neoverse-N2 | 1.0101 / 0.9901 | 0.8837 / 0.8753 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586249615/artifacts/15964827163) |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47586249615/job/145897059382) | Neoverse-N2 | 0.9789 / 1.0216 | 0.8709 / 0.8893 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586249615/artifacts/15964547787) |

## ARM64 audio-8MiB-c4

The [workflow](https://github.com/nickna/Conduit/actions/runs/47586251878) recorded 10 measured calls and 1 warmup per process at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | --- | --- |
| Rate | 1.0879 to 1.0941 | Within | 1.0408 to 1.1279 | +0.649 to +1.16 requests/s | 1.0271 | Within |
| CPU | 0.8380 to 0.8566 | Within | 0.8640 to 0.8727 | -26.9 to -10.9 ms/request | 1.0284 | Within |
| Peak | 0.9418 to 0.9831 | Within | 0.9373 to 1.0097 | -26.1 to +3.37 MiB | 1.0214 | Within |
| p50 | 0.8865 to 0.9480 | Control failed | 0.9908 to 1.0281 | -3.5 to +6.27 ms | 1.0726 | Control failed |
| Ready | 1.0197 to 1.0474 | Within | 1.0038 to 1.0456 | +5.95 to +117 ms | 1.0041 | Within |

| Block | Processor | Primary copy ratios | Candidate ratios | Failed copy controls | Archive |
| --- | --- | --- | --- | --- | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47586251878/job/145881861578) | Neoverse-N2 | 0.9724 / 1.0284 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586251878/artifacts/15962432326) |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47586251878/job/145881861867) | Neoverse-N2 | 0.9734 / 1.0273 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586251878/artifacts/15962980547) |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47586251878/job/145897114681) | Neoverse-N2 | 1.0079 / 0.9922 | 0.8679 / 0.8691 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586251878/artifacts/15964707721) |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47586251878/job/145897114591) | Neoverse-V3 | 1.0145 / 0.9858 | 0.8727 / 0.8640 | p50 | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586251878/artifacts/15964281664) |

## ARM64 pressure-standard-fast

The [workflow](https://github.com/nickna/Conduit/actions/runs/47586254099) recorded 1 measured call and 0 warmups per process at concurrency 1.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | --- | --- |
| Rate | 1.1314 to 1.1710 | Within | 0.9268 to 0.9925 | -0.082 to -0.00736 requests/s | 1.0229 | Mixed |
| CPU | 0.7980 to 0.8192 | Within | 0.8167 to 0.8483 | -230 to -171 ms/request | 1.0199 | Within |
| Peak | 0.9983 to 1.0002 | Within | 0.9989 to 1.0069 | -0.338 to +2.21 MiB | 1.0034 | Within |
| p50 | 0.8527 to 0.8826 | Within | 1.0079 to 1.0809 | +8.24 to +67.2 ms | 1.0232 | Mixed |
| Ready | 1.0268 to 1.0397 | Within | 1.0028 to 1.0166 | +4.06 to +26.3 ms | 1.0058 | Within |

| Block | Processor | Primary copy ratios | Candidate ratios | Failed copy controls | Archive |
| --- | --- | --- | --- | --- | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47586254099/job/145881868467) | Neoverse-N2 | 1.0042 / 0.9959 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586254099/artifacts/15962891570) |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47586254099/job/145881868947) | Neoverse-N2 | 1.0199 / 0.9805 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586254099/artifacts/15962088585) |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47586254099/job/145897394488) | Neoverse-V3 | 0.9981 / 1.0020 | 0.8329 / 0.8483 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586254099/artifacts/15964052557) |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47586254099/job/145897394458) | Neoverse-V3 | 0.9939 / 1.0061 | 0.8167 / 0.8184 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586254099/artifacts/15963832972) |

Each process handles one stream of 10,000 chunks. Rate and p50 therefore describe the same transfer. The table gives paired median changes against each reference, in milliseconds. First content ends when the client reads the last byte of the request marker. The remaining interval includes validation. Separate medians need not add to the total.

| Comparison | Processor | Full duration | Start to provider | Start to first content | After first content |
| --- | --- | --- | --- | --- | --- |
| 1 | Neoverse-V3 | +50.2 to +67.2 | -33.4 to -31.6 | -31 to -26.6 | +92.2 to +99.2 |
| 2 | Neoverse-V3 | +8.24 to +27.3 | -39.8 to -38.4 | -38.2 to -35.3 | +48.6 to +50.6 |

## Verification and replay

Replay checked 20 measurement ZIPs against GitHub digests, source trees, harness and publication bindings, runtime configurations, balanced order, client observations, per-metric controls and settlement. Across 900 Gateway processes, 27,180 measured calls and 4,500 warmups settled. Expected cost, logged cost and ledger debits each totaled 14.00850000 USD in the fixture. Holds, missing known charges and indeterminate spend were zero.

Audio costs 0.00125 USD per call. Text costs 0.000075 USD. First-content timing was present for 27,180 measured calls.

These measurements use host-published binaries. Allocation limits, packaged images and production rollout require separate evidence. To replay a measurement archive, use Python 3.11 or newer in a clean LF checkout of the [qualification source](https://github.com/nickna/Conduit/commit/ba8640fa226633c96ec85fadac4de7d45111f520). Save the [index](dotnet11-pooled-short.json) and the original ZIP in that directory.

~~~sh
python scripts/qualification/replay_stream.py --index dotnet11-pooled-short.json PATH_TO_MEASUREMENT_ZIP
~~~
