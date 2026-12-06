# Gateway measurements with the metrics filter and dynamic PGO disabled

**Disabling dynamic PGO recovered long-stream performance on both
targets in this matrix.** Every expanded request case stayed within
the measurable limits. Three measurements still exceeded their limits,
all in short four-client audio uploads. Check those uploads separately.
The cancellation cases also retain unresolved holds.

The [candidate](https://github.com/nickna/Conduit/commit/a56a48b4791345b059dd6b633bcd3e1fdd3738c0)
keeps the combined provider read and the Prometheus filter for the
async profiler event source. Relative to the [preceding matrix](dotnet11-scrape-matrix.md),
the only source change disables dynamic PGO in the managed Release Gateway.

See the [controlled mixed study](dotnet11-filtered-mixed.md) and
[release decision](managed-release.md). The measurements grant no
deployment approval or exception.

## What was published

The [eight jobs](https://github.com/nickna/Conduit/actions/runs/47559374798)
use the same harness checkout as the preceding trial. Of 92 bound
runtime configuration files, six changed. Each is a candidate Gateway
publication. Removing `System.Runtime.TieredPGO=false` gives the same
parsed configuration as the previous publication. No file sets a tier
promotion threshold.

The harness scrapes Gateway metrics before and after each measured case.
All 342 candidate responses after measurement reported five connected
event sources, matching the preceding filtered build. All 684 candidate
responses included memory and processor count samples. Periodic CPU,
heap and HTTP counters appeared in 268 of 342 responses after measurement.
The index records counts and digests. Source totals alone cannot verify
the identity of every subscription.

## What the numbers compare

Both matrices use Responses-corrected .NET 10 (`911d7b6bb`, SDK 10.0.404,
runtime 10.0.15) as reference. Each matrix tests one .NET 11 build (SDK
11.0.100, runtime 11.0.0) with synthetic loopback clients. The previous
matrix ran on separate hosts. Neither matrix includes an independent pair
of identical references. Changes between them cannot isolate the effect
of the runtime setting from host differences.

Each ratio is the median of five candidate/reference pairs on the same
host. Each difference is the median of five corresponding differences.
Each final value gives the current difference and ratio in parentheses.
Rate is validated requests/s, CPU is
process ms per validated request, peak is sampled working set in MiB and
times are ms. Keep architectures, CPUs and workload windows separate.

## Streaming and slow readers

With two slow clients, CPU per request was lower than corrected .NET 10
in all five pairs on each target. Median savings were 150 ms on x64 and
190 ms on ARM64. Delivery rates stayed within 1% of the reference.
For 10,000 chunks, throughput reached 1.88 times the reference on x64
and 2.33 times on ARM64. The previous filtered build missed CPU limits
in both cases on both targets, using the same CPU models in separate
jobs. In the 64 KiB jobs both paced transfers also needed less CPU per
request on both targets.

Read each cell from left to right. The [earlier provider matrix](dotnet11-provider-matrix.md)
disabled dynamic PGO before the filter and a contract type forwarder.
The next matrix used the filter and runtime defaults. The last value
in each sequence shows this build with the filter and dynamic PGO
disabled. Each study uses its own .NET 10 reference measurements.

| Target | Case | CPU model in each study | CPU | Rate |
| --- | --- | --- | --- | --- |
| x64 | standard-slow | EPYC 9V45 → Xeon 6975P-C → Xeon 6975P-C | 0.4924 → 1.3297 → −150 (0.4551) | 0.9888 → 1.0101 → −0.00187 (0.9964) |
| x64 | standard-1000 | EPYC 9V45 → Xeon 6975P-C → Xeon 6975P-C | 0.6581 → 1.0292 → −40.4 (0.3419) | 1.1024 → 1.0431 → +11.2 (1.4038) |
| x64 | standard-10000 | EPYC 9V45 → Xeon 6975P-C → Xeon 6975P-C | 0.4052 → 1.0513 → −384 (0.4240) | 1.6255 → 0.9564 → +2.77 (1.8800) |
| x64 | standard-bursts | EPYC 9V45 → Xeon 6975P-C → Xeon 6975P-C | 0.6560 → 0.8367 → −11.2 (0.6165) | 1.0355 → 1.0312 → +5.09 (1.0902) |
| x64 | pressure-standard-paced | Xeon 6975P-C → EPYC 9V74 → EPYC 7763 | 0.7326 → 0.9375 → −2,309 (0.6528) | 1.0196 → 1.0020 → −0.000238 (0.9936) |
| x64 | pressure-enhanced-paced | Xeon 6975P-C → EPYC 9V74 → EPYC 7763 | 0.5556 → 0.6031 → −3,016 (0.4963) | 1.0173 → 0.9972 → +0.000181 (1.0048) |
| ARM64 | standard-slow | Neoverse-N2 → Neoverse-N2 → Neoverse-N2 | 0.5988 → 1.1816 → −190 (0.4895) | 0.9967 → 1.0041 → +0.00161 (1.0031) |
| ARM64 | standard-1000 | Neoverse-N2 → Neoverse-N2 → Neoverse-N2 | 0.4762 → 1.1071 → −56.3 (0.4326) | 1.2791 → 1.0185 → +9.32 (1.3595) |
| ARM64 | standard-10000 | Neoverse-N2 → Neoverse-N2 → Neoverse-N2 | 0.3902 → 1.3168 → −500 (0.3265) | 1.7902 → 0.7322 → +3.41 (2.3257) |
| ARM64 | standard-bursts | Neoverse-N2 → Neoverse-N2 → Neoverse-N2 | 0.4955 → 0.9487 → −15.6 (0.4806) | 1.0791 → 1.0135 → +4.18 (1.0818) |
| ARM64 | pressure-standard-paced | Neoverse-V3 → Neoverse-V3 → Neoverse-V3 | 0.7773 → 1.0324 → −860 (0.7603) | 0.9943 → 0.9983 → −0.000124 (0.9968) |
| ARM64 | pressure-enhanced-paced | Neoverse-V3 → Neoverse-V3 → Neoverse-V3 | 0.6337 → 0.8067 → −905 (0.6098) | 0.9992 → 1.0041 → +0.000553 (1.0146) |

The mixed catalog rotates cases within a process. The two-client slow case
has ten measured requests per process. The 10,000-chunk case has two. Each
paced pressure case uses one large transfer per process, with a requested
64 KiB receive buffer. The [two-client controls](slow-pair.md) and
[longer streaming runs](dotnet11-projection-streaming.md) cover other
builds. They cannot provide copy controls for these jobs.

## Expanded requests

Each process serves seven cases in rotating order, with 1,000 measured
requests per case. The table compares only the two builds with the filter.
Each cell shows the previous ratio with runtime defaults, followed by
the current difference and ratio with dynamic PGO disabled.

| Target | Case | Rate | CPU | p50 | p95 | p99 |
| --- | --- | --- | --- | --- | --- | --- |
| x64 | chat-json | 1.1660 → +27.6 (1.1066) | 0.8431 → −0.557 (0.9093) | 0.8371 → −1.32 (0.9003) | 0.8427 → −1.47 (0.9235) | 0.9567 → −1.05 (0.9666) |
| x64 | responses-json | 1.1695 → +33.8 (1.1179) | 0.8385 → −0.641 (0.8981) | 0.8388 → −1.71 (0.8701) | 0.9034 → −2.27 (0.8847) | 0.9526 → −0.298 (0.9899) |
| x64 | responses-sse | 1.0823 → +2.97 (1.0233) | 0.8507 → −0.474 (0.9468) | 0.9284 → −0.56 (0.9816) | 0.9226 → −1.24 (0.9651) | 0.9671 → +0.233 (1.0050) |
| x64 | standard-tools | 1.0239 → +3.63 (1.0288) | 0.9249 → −1.23 (0.8779) | 0.9678 → −0.922 (0.9701) | 1.0004 → −1.95 (0.9584) | 0.9692 → −0.848 (0.9825) |
| x64 | enhanced-tools | 1.0570 → +8.76 (1.0719) | 0.8731 → −2.64 (0.7708) | 0.9349 → −1.42 (0.9552) | 0.9581 → −5.49 (0.8907) | 0.9648 → −14.7 (0.8163) |
| ARM64 | chat-json | 1.1265 → +20.2 (1.1055) | 0.8268 → −1.06 (0.8793) | 0.8792 → −2.04 (0.8976) | 0.9122 → −2 (0.9229) | 0.9582 → +1.67 (1.0407) |
| ARM64 | responses-json | 1.0749 → +28.1 (1.1446) | 0.8563 → −1.59 (0.8242) | 0.9254 → −2.78 (0.8586) | 0.9074 → −3.3 (0.8794) | 0.9814 → +0.172 (1.0041) |
| ARM64 | responses-sse | 1.0502 → +3.77 (1.0382) | 0.8775 → −1.62 (0.8689) | 0.9537 → −1.45 (0.9634) | 0.9580 → −2.82 (0.9383) | 0.9654 → −0.206 (0.9967) |
| ARM64 | standard-tools | 1.0535 → +5.86 (1.0608) | 0.8615 → −1.95 (0.8537) | 0.9475 → −2.53 (0.9376) | 0.9536 → −2.91 (0.9385) | 0.9522 → −0.169 (0.9971) |
| ARM64 | enhanced-tools | 1.0391 → +5.79 (1.0595) | 0.8488 → −2.19 (0.8355) | 0.9582 → −2.37 (0.9410) | 0.9592 → −3.35 (0.9272) | 0.9595 → −1.99 (0.9678) |

All seven expanded cases met their measurable limits on both targets.
Chat gained about 11% in rate against corrected .NET 10 on each target.
The gain was smaller than in the preceding matrix. Use the mixed
comparison for decisions that require identical-copy controls.

## Admin and pricing

The short authenticated Admin read met all measurable limits on both
targets. Throughput rose, CPU fell and readiness took 103–135 ms longer.
Each cell shows the difference and ratio against corrected .NET 10.
Keep allocation undecided.

| Target | Reads/s | CPU | Peak | Readiness |
| --- | ---: | ---: | ---: | ---: |
| x64 | +230 (1.1774) | −0.568 (0.7118) | −1.86 (0.9922) | +135 (1.0492) |
| ARM64 | +541 (1.2451) | −0.356 (0.6877) | −7.2 (0.9705) | +103 (1.0729) |

Pricing p50 differences are in µs. All six medians rose. An x64 Redis
hit added 276 µs here, compared with 245 µs using runtime defaults.
These probes test cache behavior without an identical-copy timing
control. Check the pricing path at the intended hit rate and load.

| Target | Cold fill | Local hit | Redis hit |
| --- | ---: | ---: | ---: |
| x64 | +128 (1.1587) | +12.6 (1.4947) | +276 (1.6086) |
| ARM64 | +192 (1.4074) | +9.8 (1.5220) | +99.6 (1.3137) |

## Accounting and diagnostics

The accounting and validated counts match the preceding matrix. Per
main job, the corrected and candidate builds each had 44,110 client
observations including warmups. Expected recorded cost, logs and ledger
debit each totaled 3.76443750. Known persisted spend drained and the
financial invariants held. **Full reconciliation remains false.** Each
build retained 2.2768000 in holds and 0.004125 in known indeterminate
cost. There were 55 cancellations before usage and 55 after usage.

The legacy build again had five Responses failures and 0.00037500 in
missing known provider charges. Separately, each 64 KiB pressure arm
settled all 20 charges for 0.00150000.

The separate 8 KiB fast-reader diagnostic runs once per build and target.
Linux reported 16 KiB. Times below are seconds against the 120-second
deadline. The diagnostic omits spend drain and financial qualification.
Retain the [earlier deadline failures](dotnet11-phase2-native-pressure8-v2.json)
and the [later ARM64 legacy timeout](https://github.com/nickna/Conduit/actions/runs/47512676225/job/145651272340).

All six transfers completed in this run. The [preceding matrix](dotnet11-scrape-matrix.md)
recorded another deadline failure on corrected x64, and the
[provider matrix](dotnet11-provider-matrix.md) recorded one on legacy
ARM64. Retain those failures. One observation per target and build
cannot estimate the probability of a stall.

| Target | Legacy | Corrected | Experiment |
| --- | ---: | ---: | ---: |
| x64 | 1.44 | 1.09 | 0.97 |
| ARM64 | 2.58 | 2.50 | 2.34 |

## Four-client audio uploads

The x64 case used two warmups and 20 measured requests of 1 MiB each.
The ARM64 case used one warmup and ten measured requests of 8 MiB each.
These cases appeared in positions 18–22 and 19–23 respectively as the
catalog rotated through fresh Gateways. Preserve that process history
when checking the short windows. The table gives all five paired rate
ratios in order. Variation is sample standard deviation divided by the
mean, calculated separately for reference rates, candidate rates and
paired ratios.

| Target | Rate ratios | Variation, reference / candidate / ratio | Measured batch duration | Paired median change |
| --- | --- | --- | ---: | ---: |
| x64 | 0.9838, 1.2493, 0.9028, 0.9213, 0.9272 | 8.0% / 10.5% / 14.5% | 172–217 ms | +15.4 ms |
| ARM64 | 0.9255, 1.0689, 0.9443, 0.8668, 0.8628 | 6.5% / 4.6% / 9.0% | 534–632 ms | +45.9 ms |

On x64 three pairs fell below the rate floor. Paired p50 fell by 2.64 ms,
CPU by 1.25 ms per request and peak by 29.2 MiB. A few slower requests
can extend a whole batch. In each of the last two pairs the three slowest
candidate requests took 72–78 ms, compared with 49–56 ms after rounding
for the reference. There are too few requests to qualify tail percentiles.

On ARM64 four pairs fell below the rate floor and three exceeded the p50
allowance. CPU fell by 16.7 ms per request and peak by 17.5 MiB. Check
this case first if capacity depends on concurrent uploads.

The two filtered trials used matching CPU models for the main jobs but
different hosts. On ARM64 the separate reference rate medians were 15.83
and 18.24 requests/s in the preceding and current trials. Candidate medians
were 15.63 and 16.22. On x64 the corresponding candidate medians were
101.51 and 102.29. The paired misses remain open. These separate medians
cannot attribute the misses to the tiering change. Repeat with identical
reference copies and longer samples to distinguish timing variation from
a reproducible capacity loss.

<details>
<summary>All experimental results outside the working limits</summary>

Require rate at least 0.95, CPU at most 1.05 and sampled peak at most 1.10.
Allow the larger of 5% or 2 ms for completion and 10% or 50 ms for readiness,
within each pair. Require 100 samples per process for p95 and 1,000 for p99.
Bounds use unrounded values. First content is descriptive. The .NET 10
Server GC total can omit retired heaps, so service allocation remains
unqualified. Core rows refer to the expanded cases. Each entry is a paired
difference followed by its ratio.

| Target | Case | Metric and difference (ratio) |
| --- | --- | --- |
| x64 | audio-1MiB-c4 | rate −7.23 (0.9272) |
| ARM64 | audio-8MiB-c4 | rate −1.31 (0.9255), p50 +11.4 (1.0606) |

</details>

## Verification

The [index](dotnet11-filtered-matrix.json) records the jobs and archive
digests, per-case outcomes, allocations where available, accounting and
published configuration checks. We verified each ZIP digest, source
archive and bound file. Replaying the archived summaries and financial
checks matched after normalizing local paths and platform metadata. The
8 KiB cases use request validation only. Keep the raw archives beyond CI
retention. See the [analysis procedure](../../scripts/qualification/README-analysis.md)
and [Admin protocol](../../scripts/qualification/AdminCache/README.txt).
