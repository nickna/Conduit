# Fast streaming on Neoverse-V3 with pooled spend reads

**All five metrics met the limits on the four verified Neoverse-V3 hosts.** CPU fell 16.8–17.3% per validated transfer. The rate ratios spanned 0.9579–1.1055 and p50 ratios spanned 0.9028–1.0451. Keep the independent [unrestricted study](dotnet11-pooled-short.md) alongside this result. Its comparison jobs also ran on V3, and one of those two hosts missed rate and p50 against both references.

Across 15 workflow attempts, 14 Neoverse-N2 assignments stopped before measurement. The four V3 jobs each contributed one full block. This test covers a single fast standard Chat SSE transfer per fresh process. It cannot establish mixed Responses throughput or CPU.

The [candidate](https://github.com/nickna/Conduit/commit/ba8640fa226633c96ec85fadac4de7d45111f520) reuses managed Gateway EF contexts for detached spend snapshots. Each reservation, invocation and settlement still reads current data. Only the original host factory can opt in. The Admin settings pool uses the shared registration helper. Other reads and writes keep the ordinary factory. Managed Release Gateway and Admin disable dynamic PGO. This study measures Gateway only.

Both copies use the [Responses-corrected .NET 10 reference](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097). Earlier ratios come from the integrated [short](dotnet11-integrated-short.md) studies against that same reference. The earlier [build](https://github.com/nickna/Conduit/commit/d5a5852bea5ca3b6428d71ad0c912c580ca655f1) ran on separate hosts. Comparing ratios across studies cannot isolate the effect of context reuse.

The 5 decisions include 5 within limits. Failed controls, mixed results and missing comparisons remain undecided. No waiver applies.

## Processor assignments

Before measurement, each job checks for Linux ARM64 with Neoverse-V3 as its sole reported processor model. A mismatch stops before measuring. Each row links the job and its assignment receipt. The index retains processor topology and archive digests. Successful earlier blocks remain part of the same study when a later attempt fills a missing block. GitHub copies completed job records into later attempts under new IDs. The table counts each original assignment once, matching the processor receipt to its original attempt and checking repeated records by job name, timestamps, runner and conclusion. The [ordinary ARM64 run](dotnet11-pooled-short.md) and the earlier ARM64 comparison used unrestricted host assignment and remain separate.

| Attempt | Block | Processor | Measurement | Receipt |
| --- | --- | --- | --- | --- |
| 1 | [control 1](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145881484425) | Neoverse-V3 | success | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15961150253) |
| 1 | [control 2](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145881484759) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15959958801) |
| 2 | [control 2](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145884151379) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15961738104) |
| 3 | [control 2](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145891383554) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15961904428) |
| 4 | [control 2](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145896186052) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15963157118) |
| 5 | [control 2](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145900885364) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15964255102) |
| 6 | [control 2](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145906468822) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15964450044) |
| 7 | [control 2](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145907232975) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15963868359) |
| 8 | [control 2](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145907401204) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15964112246) |
| 9 | [control 2](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145907585331) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15964445834) |
| 10 | [control 2](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145907762695) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15963534215) |
| 11 | [control 2](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145907941749) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15963719301) |
| 12 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145910471347) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15963594190) |
| 12 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145910471346) | Neoverse-V3 | success | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15964666123) |
| 12 | [control 2](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145908115165) | Neoverse-V3 | success | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15964595378) |
| 13 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145914146069) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15965360310) |
| 14 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145914940140) | Neoverse-N2 | skipped | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15964538500) |
| 15 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145915193106) | Neoverse-V3 | success | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15965068192) |

## How to read the comparisons

Two control hosts run the reference and an identical published copy. Both must pass the CPU control for the comparison jobs to start. Each comparison host runs both copies and the candidate. Each block uses 18 fresh Gateway processes per build in three balanced launch cycles. All pairs count. The synthetic provider runs on loopback. The driver scrapes metrics before and after each measured window.

For each metric, the median paired ratio between copies must stay at or below 1.05 in both directions in all four blocks. Candidate rate divided by reference rate must reach 0.95. CPU per validated call must stay at or below 1.05 and sampled peak working set at or below 1.10. Completion allows the larger of 5% or 2 ms. Readiness allows the larger of 10% or 50 ms. Apply those allowances per pair before taking the median. Decisions use unrounded values. With valid controls, four passes count as within limits and four misses count as a repeated miss.

Ranges span both references on both comparison hosts. Differences subtract the reference. For the primary metric, read each host row from left to right as copy over fixed, fixed over copy, candidate over fixed and candidate over copy. Worst control covers both directions on every available host. The index also retains all per-process values and paired decisions.

Completion p95 requires 100 measured calls per process and p99 requires 1,000. Smaller tail samples stay descriptive. First-content timing is separate from completion.

## ARM64 pressure-standard-fast

The [workflow](https://github.com/nickna/Conduit/actions/runs/47586136249) recorded 1 measured call and 0 warmups per process at concurrency 1.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | --- | --- |
| Rate | 1.1314 to 1.1710 | Within | 0.9579 to 1.1055 | -0.0497 to +0.104 requests/s | 1.0313 | Within |
| CPU | 0.7980 to 0.8192 | Within | 0.8274 to 0.8316 | -203 to -196 ms/request | 1.0181 | Within |
| Peak | 0.9983 to 1.0002 | Within | 0.9971 to 1.0023 | -0.939 to +0.742 MiB | 1.0057 | Within |
| p50 | 0.8527 to 0.8826 | Within | 0.9028 to 1.0451 | -89.7 to +37.5 ms | 1.0311 | Within |
| Ready | 1.0268 to 1.0397 | Within | 1.0096 to 1.0202 | +14.2 to +29.9 ms | 1.0017 | Within |

| Block | Processor | Primary copy ratios | Candidate ratios | Failed copy controls | Archive |
| --- | --- | --- | --- | --- | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145881484425) | Neoverse-V3 | 0.9823 / 1.0181 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15960937443) |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145908115165) | Neoverse-V3 | 0.9924 / 1.0076 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15964536415) |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145915193106) | Neoverse-V3 | 0.9868 / 1.0134 | 0.8286 / 0.8316 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15965781590) |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47586136249/job/145910471346) | Neoverse-V3 | 0.9860 / 1.0143 | 0.8282 / 0.8274 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586136249/artifacts/15964258625) |

Each process handles one stream of 10,000 chunks. Rate and p50 therefore describe the same transfer. The table gives paired median changes against each reference, in milliseconds. First content ends when the client reads the last byte of the request marker. The remaining interval includes validation. Separate medians need not add to the total.

| Comparison | Processor | Full duration | Start to provider | Start to first content | After first content |
| --- | --- | --- | --- | --- | --- |
| 1 | Neoverse-V3 | -66.1 to +37.5 | -37.2 to -29.1 | -35.4 to -28.2 | -30.7 to +74.4 |
| 2 | Neoverse-V3 | -89.7 to +1.69 | -40.9 to -33 | -36.6 to -28.2 | -51 to +27.6 |

## Verification and replay

Replay checked 4 measurement ZIPs against GitHub digests, source trees, harness and publication bindings, runtime configurations, balanced order, client observations, per-metric controls and settlement. Across 180 Gateway processes, 180 measured calls and 0 warmups settled. Expected cost, logged cost and ledger debits each totaled 0.01350000 USD in the fixture. Holds, missing known charges and indeterminate spend were zero.

Each stream costs 0.000075 USD in the fixture. First-content timing was present for 180 measured calls.

These measurements use host-published binaries. Allocation limits, packaged images and production rollout require separate evidence. To replay a measurement archive, use Python 3.11 or newer in a clean LF checkout of the [qualification source](https://github.com/nickna/Conduit/commit/ba8640fa226633c96ec85fadac4de7d45111f520). Save the [index](dotnet11-pooled-v3.json) and the original ZIP in that directory.

~~~sh
python scripts/qualification/replay_stream.py --index dotnet11-pooled-v3.json PATH_TO_MEASUREMENT_ZIP
~~~
