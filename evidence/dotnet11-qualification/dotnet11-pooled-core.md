# Responses JSON and streamed tools with pooled spend reads

**Both architectures met every isolated Responses JSON and streamed tool limit.** Against the two copies of the corrected reference, JSON throughput rose 36.7–42.4% and CPU per validated call fell 37.8–42.0%. Tool throughput rose 21.4–24.5% and CPU fell 33.6–38.9%. Each process completed 1,000 measured requests, enough to check both p95 and p99.

The ARM64 JSON comparisons covered one Neoverse-V3 and one N2 host. Both ARM64 tool comparisons ran on N2. These results do not establish tool performance on V3 or Responses streaming performance under mixed traffic.

The [candidate](https://github.com/nickna/Conduit/commit/ba8640fa226633c96ec85fadac4de7d45111f520) reuses managed Gateway EF contexts for detached spend snapshots. Each reservation, invocation and settlement still reads current data. Only the original host factory can opt in. The Admin settings pool uses the shared registration helper. Other reads and writes keep the ordinary factory. Managed Release Gateway and Admin disable dynamic PGO. This study measures Gateway only.

Both copies use the [Responses-corrected .NET 10 reference](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097). Earlier ratios come from the integrated [core](dotnet11-integrated-core.md) studies against that same reference. The earlier [build](https://github.com/nickna/Conduit/commit/d5a5852bea5ca3b6428d71ad0c912c580ca655f1) ran on separate hosts. Comparing ratios across studies cannot isolate the effect of context reuse.

The 28 decisions include 28 within limits. Failed controls, mixed results and missing comparisons remain undecided. No waiver applies.

## How to read the comparisons

Two control hosts run the reference and an identical published copy. Both must pass the rate control for the comparison jobs to start. Each comparison host runs both copies and the candidate. Each block uses 18 fresh Gateway processes per build in three balanced launch cycles. All pairs count. The synthetic provider runs on loopback. The driver scrapes metrics before and after each measured window.

For each metric, the median paired ratio between copies must stay at or below 1.05 in both directions in all four blocks. Candidate rate divided by reference rate must reach 0.95. CPU per validated call must stay at or below 1.05 and sampled peak working set at or below 1.10. Completion allows the larger of 5% or 2 ms. Readiness allows the larger of 10% or 50 ms. Apply those allowances per pair before taking the median. Decisions use unrounded values. With valid controls, four passes count as within limits and four misses count as a repeated miss.

Ranges span both references on both comparison hosts. Differences subtract the reference. For the primary metric, read each host row from left to right as copy over fixed, fixed over copy, candidate over fixed and candidate over copy. Worst control covers both directions on every available host. The index also retains all per-process values and paired decisions.

## x64 responses-json

The [workflow](https://github.com/nickna/Conduit/actions/runs/47586242256) recorded 1,000 measured calls and 100 warmups per process at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | --- | --- |
| Rate | 1.2731 to 1.3405 | Within | 1.3872 to 1.4235 | +47.4 to +69.9 requests/s | 1.0085 | Within |
| CPU | 0.6635 to 0.6782 | Within | 0.5804 to 0.6220 | -7.94 to -5.3 ms/request | 1.0085 | Within |
| Peak | 1.0303 to 1.0382 | Within | 1.0242 to 1.0400 | +7.96 to +13.1 MiB | 1.0094 | Within |
| p50 | 0.7231 to 0.7629 | Within | 0.6720 to 0.6844 | -9.94 to -6.99 ms | 1.0128 | Within |
| p95 | 0.8315 to 0.8704 | Within | 0.7594 to 0.8394 | -9.09 to -7.58 ms | 1.0280 | Within |
| p99 | 0.8208 to 0.8405 | Within | 0.8178 to 0.8809 | -12.5 to -9.85 ms | 1.0240 | Within |
| Ready | 1.0054 to 1.0078 | Within | 1.0007 to 1.0194 | +1.4 to +54 ms | 1.0047 | Within |

| Block | Processor | Primary copy ratios | Candidate ratios | Failed copy controls | Archive |
| --- | --- | --- | --- | --- | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47586242256/job/145881830483) | AMD EPYC 9V45 96-Core Processor | 0.9996 / 1.0005 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586242256/artifacts/15961824549) |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47586242256/job/145881830510) | AMD EPYC 9V74 80-Core Processor | 1.0085 / 0.9916 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586242256/artifacts/15961934296) |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47586242256/job/145895880095) | AMD EPYC 9V74 80-Core Processor | 0.9945 / 1.0056 | 1.3872 / 1.3884 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586242256/artifacts/15964230685) |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47586242256/job/145895880023) | Intel(R) Xeon(R) 6975P-C | 1.0045 / 0.9955 | 1.4232 / 1.4235 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586242256/artifacts/15964156512) |

## ARM64 responses-json

The [workflow](https://github.com/nickna/Conduit/actions/runs/47586242256) recorded 1,000 measured calls and 100 warmups per process at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | --- | --- |
| Rate | 1.3303 to 1.3563 | Within | 1.3667 to 1.3962 | +44.3 to +79.1 requests/s | 1.0148 | Within |
| CPU | 0.6365 to 0.6583 | Within | 0.6081 to 0.6224 | -7.99 to -3.92 ms/request | 1.0075 | Within |
| Peak | 1.0253 to 1.0393 | Within | 1.0335 to 1.0380 | +11.2 to +12.6 MiB | 1.0057 | Within |
| p50 | 0.7188 to 0.7458 | Within | 0.7057 to 0.7194 | -10.1 to -5.09 ms | 1.0157 | Within |
| p95 | 0.8068 to 0.8293 | Within | 0.7859 to 0.8159 | -9.96 to -4.87 ms | 1.0305 | Within |
| p99 | 0.7977 to 0.8208 | Within | 0.7864 to 0.8604 | -16.6 to -6.16 ms | 1.0185 | Within |
| Ready | 1.0186 to 1.0383 | Within | 1.0197 to 1.0455 | +29.2 to +129 ms | 1.0034 | Within |

| Block | Processor | Primary copy ratios | Candidate ratios | Failed copy controls | Archive |
| --- | --- | --- | --- | --- | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47586242256/job/145881830430) | Neoverse-N2 | 0.9919 / 1.0081 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586242256/artifacts/15962193583) |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47586242256/job/145881830144) | Neoverse-N2 | 1.0052 / 0.9948 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586242256/artifacts/15962731065) |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47586242256/job/145895801571) | Neoverse-V3 | 1.0005 / 0.9995 | 1.3745 / 1.3667 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586242256/artifacts/15964325809) |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47586242256/job/145895801554) | Neoverse-N2 | 0.9854 / 1.0148 | 1.3764 / 1.3962 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586242256/artifacts/15964405540) |

## x64 standard-tools

The [workflow](https://github.com/nickna/Conduit/actions/runs/47586244772) recorded 1,000 measured calls and 100 warmups per process at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | --- | --- |
| Rate | 1.1900 to 1.1989 | Within | 1.2155 to 1.2452 | +17.3 to +20.7 requests/s | 1.0075 | Within |
| CPU | 0.6332 to 0.7015 | Within | 0.6107 to 0.6641 | -10.7 to -6.57 ms/request | 1.0088 | Within |
| Peak | 1.0283 to 1.0379 | Within | 1.0356 to 1.0435 | +12 to +14.4 MiB | 1.0094 | Within |
| p50 | 0.8237 to 0.8324 | Within | 0.7893 to 0.8073 | -11.3 to -7.91 ms | 1.0055 | Within |
| p95 | 0.8715 to 0.9077 | Within | 0.8529 to 0.8818 | -9.28 to -6.38 ms | 1.0253 | Within |
| p99 | 0.8302 to 0.8661 | Within | 0.7998 to 0.8116 | -22.2 to -14.3 ms | 1.0398 | Within |
| Ready | 1.0138 to 1.0283 | Within | 1.0120 to 1.0418 | +23.1 to +122 ms | 1.0063 | Within |

| Block | Processor | Primary copy ratios | Candidate ratios | Failed copy controls | Archive |
| --- | --- | --- | --- | --- | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47586244772/job/145881837057) | AMD EPYC 9V74 80-Core Processor | 0.9982 / 1.0018 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586244772/artifacts/15962910614) |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47586244772/job/145881836868) | INTEL(R) XEON(R) PLATINUM 8573C | 1.0002 / 0.9998 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586244772/artifacts/15962238544) |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47586244772/job/145896018193) | AMD EPYC 9V74 80-Core Processor | 1.0004 / 0.9996 | 1.2426 / 1.2452 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586244772/artifacts/15964437129) |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47586244772/job/145896018187) | Intel(R) Xeon(R) 6975P-C | 1.0075 / 0.9925 | 1.2263 / 1.2155 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586244772/artifacts/15964800890) |

## ARM64 standard-tools

The [workflow](https://github.com/nickna/Conduit/actions/runs/47586244772) recorded 1,000 measured calls and 100 warmups per process at concurrency 4.

| Metric | Earlier ratio | Earlier decision | Current ratio | Difference | Worst control | Current decision |
| --- | --- | --- | --- | --- | --- | --- |
| Rate | 1.1899 to 1.2026 | Within | 1.2136 to 1.2214 | +16.7 to +18.2 requests/s | 1.0012 | Within |
| CPU | 0.6720 to 0.6886 | Within | 0.6514 to 0.6559 | -8.79 to -8.17 ms/request | 1.0050 | Within |
| Peak | 1.0093 to 1.0181 | Within | 1.0207 to 1.0417 | +7.24 to +14.3 MiB | 1.0064 | Within |
| p50 | 0.8245 to 0.8337 | Within | 0.8104 to 0.8148 | -9.31 to -8.68 ms | 1.0067 | Within |
| p95 | 0.8466 to 0.8669 | Within | 0.8450 to 0.8564 | -9.56 to -8.72 ms | 1.0178 | Within |
| p99 | 0.7774 to 0.8279 | Within | 0.7680 to 0.7810 | -21 to -20.5 ms | 1.0248 | Within |
| Ready | 1.0314 to 1.0419 | Within | 1.0311 to 1.0482 | +79.5 to +130 ms | 1.0036 | Within |

| Block | Processor | Primary copy ratios | Candidate ratios | Failed copy controls | Archive |
| --- | --- | --- | --- | --- | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47586244772/job/145881837091) | Neoverse-N2 | 1.0012 / 0.9988 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586244772/artifacts/15962064079) |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47586244772/job/145881837051) | Neoverse-N2 | 1.0008 / 0.9992 | — | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586244772/artifacts/15962551678) |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47586244772/job/145896245475) | Neoverse-N2 | 1.0002 / 0.9998 | 1.2214 / 1.2203 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586244772/artifacts/15964576368) |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47586244772/job/145896245498) | Neoverse-N2 | 1.0003 / 0.9997 | 1.2136 / 1.2175 | None | [ZIP](https://github.com/nickna/Conduit/actions/runs/47586244772/artifacts/15964621895) |

## Verification and replay

Replay checked 16 measurement ZIPs against GitHub digests, source trees, harness and publication bindings, runtime configurations, balanced order, client observations, per-metric controls and settlement. Across 720 Gateway processes, 720,000 measured calls and 72,000 warmups settled. Expected cost, logged cost and ledger debits each totaled 59.40000000 USD in the fixture. Holds, missing known charges and indeterminate spend were zero.

These measurements use host-published binaries. Allocation limits, packaged images and production rollout require separate evidence. To replay a measurement archive, use Python 3.11 or newer in a clean LF checkout of the [qualification source](https://github.com/nickna/Conduit/commit/ba8640fa226633c96ec85fadac4de7d45111f520). Save the [index](dotnet11-pooled-core.json) and the original ZIP in that directory.

~~~sh
python scripts/qualification/replay_stream.py --index dotnet11-pooled-core.json PATH_TO_MEASUREMENT_ZIP
~~~
