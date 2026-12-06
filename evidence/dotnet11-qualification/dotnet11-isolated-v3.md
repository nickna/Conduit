# Fast streaming on Neoverse-V3 with a private pool registration

**Rate and p50 remain undecided on Neoverse-V3.** All copy controls passed. On the first comparison host the candidate met both limits against the fixed reference and missed both against its identical copy. Rate was 0.9610 and 0.9317 respectively. The p50 ratios were 1.0414 and 1.0744. The second host met both limits against both references. CPU, sampled peak and readiness met every limit. Keep this split alongside the [earlier all-V3 pass](dotnet11-pooled-v3.md) and the [earlier unrestricted split](dotnet11-pooled-short.md).

Both hosts show the same timing pattern. The candidate used less Gateway CPU and reached first content sooner in every pair against each reference. Paired medians saved 186–244 CPU ms per transfer and 26–38 elapsed ms to first content. Reading from first content to the final body read took 54–94 ms longer. Validation after the final read took 1–14 ms less. That puts the extra elapsed time in delivery. It does not identify which component caused the delay.

Launch order did not explain the split consistently. On host 1 the candidate trailed most when launched first and led when launched last. Host 2 showed the opposite ordering. On host 1, five candidate launches finished the remainder in 259–289 ms and thirteen took 408–482 ms. On host 2, four took 272–298 ms and fourteen took 406–475 ms. The table below shows the order and cycle breakdown. No launch was excluded.

Across eight workflow attempts, eleven Neoverse-N2 assignments stopped before measurement. All four V3 assignments contributed a complete block. This case measures one fast standard Chat SSE stream per fresh process. Mixed Responses traffic requires separate evidence.

The [candidate](https://github.com/nickna/Conduit/commit/4f333a6d6886411af1243c46863d04d9b4b26c32) reuses managed Gateway EF contexts for detached spend snapshots. Each reservation, invocation and settlement still reads current data. Only the original host factory can opt in. A private dependency injection key keeps unrelated pools from replacing the host pool or receiving its reads. The Admin settings pool uses the shared registration helper. Other reads and writes keep the ordinary factory. Managed Release Gateway and Admin disable dynamic PGO. This study measures Gateway only.

Both copies use the [Responses-corrected .NET 10 reference](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097). Earlier ratios come from the preceding pooled [v3](dotnet11-pooled-v3.md) study against that same reference. The earlier [build](https://github.com/nickna/Conduit/commit/ba8640fa226633c96ec85fadac4de7d45111f520) ran on separate hosts. Comparing ratios across studies cannot isolate the effect of the private registration.

The 5 decisions include 2 mixed, 3 within limits. Failed controls, mixed results and missing comparisons remain undecided. No waiver applies.

## Processor assignments

Before measurement, each job checks for Linux ARM64 with Neoverse-V3 as its sole reported processor model. A mismatch stops before measuring. Each row links the job and its assignment receipt. The index retains processor topology and archive digests. Successful earlier blocks remain part of the same study when a later attempt fills a missing block. GitHub copies completed job records into later attempts under new IDs. The table counts each original assignment once, matching the processor receipt to its original attempt and checking repeated records by job name, timestamps, runner and conclusion. The earlier V3 study also required that processor. The [unrestricted ARM64 study](dotnet11-pooled-short.md) remains separate.

| Attempt | Block | Processor | Measurement | Receipt |
| --- | --- | --- | --- | --- |
| 1 | [control 1](https://github.com/nickna/Conduit/actions/runs/47598503424/job/145921088223) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598503424/artifacts/15965861822) |
| 1 | [control 2](https://github.com/nickna/Conduit/actions/runs/47598503424/job/145921088353) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598503424/artifacts/15966247263) |
| 2 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47598503424/job/145929543085) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598503424/artifacts/15967213154) |
| 2 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47598503424/job/145929543103) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598503424/artifacts/15966763890) |
| 2 | [control 1](https://github.com/nickna/Conduit/actions/runs/47598503424/job/145921903748) | Neoverse-V3 | success | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598503424/artifacts/15966149079) |
| 2 | [control 2](https://github.com/nickna/Conduit/actions/runs/47598503424/job/145921903932) | Neoverse-V3 | success | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598503424/artifacts/15967006676) |
| 3 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47598503424/job/145930859551) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598503424/artifacts/15967496493) |
| 3 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47598503424/job/145930859833) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598503424/artifacts/15966573625) |
| 4 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47598503424/job/145931617717) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598503424/artifacts/15967059316) |
| 4 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47598503424/job/145931617747) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598503424/artifacts/15966668431) |
| 5 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47598503424/job/145931797007) | Neoverse-V3 | success | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598503424/artifacts/15967432047) |
| 5 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47598503424/job/145931796836) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598503424/artifacts/15967332341) |
| 6 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47598503424/job/145935503750) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598503424/artifacts/15967956647) |
| 7 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47598503424/job/145935672068) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598503424/artifacts/15968381094) |
| 8 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47598503424/job/145935844251) | Neoverse-V3 | success | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598503424/artifacts/15968520317) |

## How to read the comparisons

Two control hosts run the reference and an identical published copy. Both must pass the CPU control for the comparison jobs to start. Each comparison host runs both copies and the candidate. Each block uses 18 fresh Gateway processes per build in three balanced launch cycles. All pairs count. The synthetic provider runs on loopback. The driver scrapes metrics before and after each measured window.

For each metric, the median paired ratio between copies must stay at or below 1.05 in both directions in all four blocks. Candidate rate divided by reference rate must reach 0.95. CPU per validated call must stay at or below 1.05 and sampled peak working set at or below 1.10. Completion allows the larger of 5% or 2 ms. Readiness allows the larger of 10% or 50 ms. Apply those allowances per pair before taking the median. Decisions use unrounded values. With valid controls, four passes count as within limits and four misses count as a repeated miss.

Ranges span both references on both comparison hosts. Differences subtract the reference. For the primary metric, read each host row from left to right as copy over fixed, fixed over copy, candidate over fixed and candidate over copy. Worst control covers both directions on every available host. The index also retains all per-process values and paired decisions.

Completion p95 requires 100 measured calls per process and p99 requires 1,000. Smaller tail samples stay descriptive. First-content timing is separate from completion.

## ARM64 pressure-standard-fast

The [workflow](https://github.com/nickna/Conduit/actions/runs/47598503424) recorded 1 measured call and 0 warmups per process at concurrency 1.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | --- | --- |
| Rate | 0.9579 to 1.1055 | Within | 0.9317 to 0.9902 | -0.0828 to -0.0101 requests/s | 1.0138 | Mixed |
| CPU | 0.8274 to 0.8316 | Within | 0.8004 to 0.8316 | -244 to -186 ms/request | 1.0241 | Within |
| Peak | 0.9971 to 1.0023 | Within | 0.9991 to 1.0032 | -0.287 to +1.04 MiB | 1.0048 | Within |
| p50 | 0.9028 to 1.0451 | Within | 1.0100 to 1.0744 | +9.63 to +60.3 ms | 1.0139 | Mixed |
| Ready | 1.0096 to 1.0202 | Within | 1.0053 to 1.0270 | +7.81 to +40 ms | 1.0009 | Within |

| Block | Processor | Primary copy ratios | Candidate ratios | Failed copy controls | Archive |
| --- | --- | --- | --- | --- | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47598503424/job/145921903748) | Neoverse-V3 | 1.0022 / 0.9978 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598503424/artifacts/15967112185) |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47598503424/job/145921903932) | Neoverse-V3 | 0.9765 / 1.0241 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598503424/artifacts/15967510972) |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47598503424/job/145931797007) | Neoverse-V3 | 0.9932 / 1.0069 | 0.8316 / 0.8299 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598503424/artifacts/15967747171) |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47598503424/job/145935844251) | Neoverse-V3 | 0.9820 / 1.0184 | 0.8004 / 0.8111 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47598503424/artifacts/15968537799) |

Each process handles one stream of 10,000 chunks. Rate and p50 therefore describe the same transfer. The table gives paired median changes against each reference, in milliseconds. First content ends when the client reads the last byte of the request marker. The remaining interval includes validation. Separate medians need not add to the total.

| Comparison | Processor | Full duration | Start to provider | Start to first content | After first content |
| --- | --- | --- | --- | --- | --- |
| 1 | Neoverse-V3 | +33.6 to +60.3 | -33.5 to -28.8 | -32.5 to -26.1 | +73.3 to +85 |
| 2 | Neoverse-V3 | +9.63 to +20.6 | -38.7 to -30.1 | -38.2 to -29.3 | +49.7 to +50.9 |

## Launch order and CPU

Each cycle uses every order once. The candidate runs first, second and third six times each. The full decision uses all 18 pairs against each reference. The groups below are descriptive. Each range spans the two reference comparisons. A negative difference means less candidate time or CPU. The counts give individual pairs over the p50 allowance, which is applied before taking the median.

| Host | Launches | CPU difference (ms) | First content difference (ms) | Remainder difference (ms) | Full duration difference (ms) | Rate ratio | p50 over allowance by reference |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | All | -192 to -186 | -32.5 to -26.1 | +73.3 to +85 | +33.6 to +60.3 | 0.9317 to 0.9610 | 9 of 18 / 12 of 18 |
| 1 | Position 1 | -196 to -171 | -31 to -28.1 | +95.7 to +99.7 | +63.7 to +68.1 | 0.9239 to 0.9278 | 4 of 6 / 4 of 6 |
| 1 | Cycle 1 | -219 to -195 | -35 to -29.2 | +18 to +87.7 | -17.3 to +50 | 0.9484 to 1.0272 | 3 of 6 / 4 of 6 |
| 1 | Position 2 | -257 to -192 | -32.8 to -23.3 | +72.8 to +91.7 | -9.79 to +70.2 | 0.9212 to 1.0101 | 3 of 6 / 5 of 6 |
| 1 | Cycle 2 | -189 to -181 | -30.4 to -28.1 | +91.1 to +97.7 | +57.8 to +65.7 | 0.9255 to 0.9345 | 4 of 6 / 4 of 6 |
| 1 | Position 3 | -192 to -178 | -31.6 to -27 | -55.8 to -2.91 | -92.9 to -36.4 | 1.0665 to 1.1194 | 2 of 6 / 3 of 6 |
| 1 | Cycle 3 | -234 to -194 | -32.5 to -22.8 | +59.1 to +83.1 | -19.3 to +60.3 | 0.9317 to 1.0208 | 2 of 6 / 4 of 6 |
| 2 | All | -244 to -220 | -38.2 to -29.3 | +49.7 to +50.9 | +9.63 to +20.6 | 0.9771 to 0.9902 | 4 of 18 / 6 of 18 |
| 2 | Position 1 | -245 to -232 | -40 to -33.3 | -7.68 to -1.89 | -53.2 to -32 | 1.0449 to 1.0673 | 2 of 6 / 1 of 6 |
| 2 | Cycle 1 | -274 to -238 | -44.4 to -35.9 | +46.8 to +50.1 | -4.21 to +16.4 | 0.9830 to 1.0042 | 1 of 6 / 2 of 6 |
| 2 | Position 2 | -257 to -220 | -35.3 to -27.6 | +35.9 to +53.6 | -34.8 to +26 | 0.9711 to 1.0354 | 0 of 6 / 2 of 6 |
| 2 | Cycle 2 | -249 to -228 | -37.1 to -31.6 | +36.3 to +50.9 | -4.33 to +11.7 | 0.9869 to 1.0043 | 1 of 6 / 1 of 6 |
| 2 | Position 3 | -239 to -200 | -38.4 to -23.4 | +61.9 to +69.6 | +19.4 to +37.9 | 0.9638 to 0.9792 | 2 of 6 / 3 of 6 |
| 2 | Cycle 3 | -214 to -207 | -36.5 to -24.2 | +42.7 to +67.5 | -26.3 to +47.1 | 0.9484 to 1.0263 | 2 of 6 / 3 of 6 |

The index retains each order, launch position, observation and pair grouping. CPU covers the whole measured Gateway process window and can span multiple threads. Client duration covers the request through validation. Body read counts describe how often the client read data. They do not count packets or server flushes. Compilation counts and elapsed time come from differences between scrapes bracketing the window. Compilation work can overlap across threads. These observations cannot establish a runtime, network or scheduling cause.

## Verification and replay

Replay checked 4 measurement ZIPs against GitHub digests, source trees, harness and publication bindings, runtime configurations, balanced order, client observations, per-metric controls and settlement. Across 180 Gateway processes, 180 measured calls and 0 warmups settled. Expected cost, logged cost and ledger debits each totaled 0.01350000 USD in the fixture. Holds, missing known charges and indeterminate spend were zero.

Each stream costs 0.000075 USD in the fixture. First-content timing was present for 180 measured calls.

These measurements use host-published binaries. Allocation limits, packaged images and production rollout require separate evidence. To replay a measurement archive, use Python 3.11 or newer in a clean LF checkout of the [qualification source](https://github.com/nickna/Conduit/commit/4f333a6d6886411af1243c46863d04d9b4b26c32). Save the [index](dotnet11-isolated-v3.json) and the original ZIP in that directory.

~~~sh
python scripts/qualification/replay_stream.py --index dotnet11-isolated-v3.json PATH_TO_MEASUREMENT_ZIP
~~~
