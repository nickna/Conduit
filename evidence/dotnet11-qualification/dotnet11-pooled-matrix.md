# Gateway and Admin matrix with pooled spend reads

All eight archives verified. The expanded requests gained throughput
and used less CPU on both targets. **Audio still shows lower rates in
short transfers, and two ARM64 p99 measurements exceeded the allowance.**
Known spend reconciled within the documented cancellation limits. The
matrix does not grant release or performance acceptance.

The [pooled candidate](https://github.com/nickna/Conduit/commit/ba8640fa226633c96ec85fadac4de7d45111f520)
uses a bounded EF context pool for detached Gateway spend reads. The
[previous integrated matrix](dotnet11-integrated-matrix.md) predates that
change. Both builds disable dynamic PGO for the managed Release Gateway.
The new candidate also disables it for managed Release Admin.

See the [mixed study](dotnet11-pooled-mixed.md) and the
[release decision](managed-release.md). This matrix exercises the existing
online request catalog. It cannot qualify batch operations or rollback.

## What was published

The [eight jobs](https://github.com/nickna/Conduit/actions/runs/47586138786)
used the pooled checkout for both the candidate and harness. Of 92 bound
runtime configurations, 90 matched the preceding matrix byte for byte.
Only the two candidate Admin configurations changed. They now set
`System.Runtime.TieredPGO` to false, as do the six candidate Gateway
publications. No bound file sets a tier promotion threshold. The index
records source and publication changes.

All 342 candidate scrapes after measurement reported five connected
event sources. Before measurement, 330 reported five and 12 reported
four. Every scrape contained managed memory and processor count. Runtime
CPU, GC heap and HTTP started samples appeared in 243 before and 266
after. Counts alone cannot identify an individual source.

## What the numbers compare

Both matrices use Responses-corrected .NET 10 (`911d7b6bb`, SDK 10.0.404,
runtime 10.0.15) as reference. Each matrix tests one .NET 11 build (SDK
11.0.100, runtime 11.0.0) with synthetic loopback clients. The previous
matrix ran on separate hosts. Neither matrix includes an independent pair
of identical references. Changes between them cannot isolate the effect
of pooling from host differences.

Each ratio is the median of five candidate/reference pairs on the same
host. Each difference is the median of five corresponding differences.
Each final value gives the current difference and ratio in parentheses.
Rate is validated requests/s, CPU is
process ms per validated request, peak is sampled working set in MiB and
times are ms. Keep architectures, CPUs and workload windows separate.

## Streaming and slow readers

These cases stayed inside the working limits. CPU per request fell in
every row. The x64 standard paced transfer came closest to the rate
floor (0.9635). The ARM64 pressure jobs used V3, while the main jobs
used N2. This matrix cannot resolve the earlier mixed V3 CPU concern.

Each metric cell gives the previous integrated ratio, then the pooled
paired difference and ratio.

| Target | Case | CPU model in each study | CPU | Rate |
| --- | --- | --- | --- | --- |
| x64 | standard-slow | Xeon 6973P-C → Xeon 6975P-C | 0.4578 → −110 (0.5582) | 1.0142 → −0.0116 (0.9778) |
| x64 | standard-1000 | Xeon 6973P-C → Xeon 6975P-C | 0.5345 → −23.9 (0.6225) | 1.2286 → +9.78 (1.3730) |
| x64 | standard-10000 | Xeon 6973P-C → Xeon 6975P-C | 0.4046 → −379 (0.4234) | 1.8625 → +2.55 (1.7922) |
| x64 | standard-bursts | Xeon 6973P-C → Xeon 6975P-C | 0.5750 → −9.43 (0.6680) | 1.0797 → +5.18 (1.0921) |
| x64 | pressure-standard-paced | Xeon 6975P-C → Xeon 6975P-C | 0.6822 → −1,629 (0.7250) | 1.0218 → −0.00139 (0.9635) |
| x64 | pressure-enhanced-paced | Xeon 6975P-C → Xeon 6975P-C | 0.5488 → −1,539 (0.5667) | 1.0171 → +0.000349 (1.0094) |
| ARM64 | standard-slow | Neoverse-N2 → Neoverse-N2 | 0.5081 → −172 (0.4891) | 0.9982 → −0.000172 (0.9997) |
| ARM64 | standard-1000 | Neoverse-N2 → Neoverse-N2 | 0.3564 → −52.5 (0.4985) | 1.4366 → +9.52 (1.4352) |
| ARM64 | standard-10000 | Neoverse-N2 → Neoverse-N2 | 0.4236 → −536 (0.2953) | 2.0147 → +3.81 (2.3490) |
| ARM64 | standard-bursts | Neoverse-N2 → Neoverse-N2 | 0.4577 → −14.8 (0.4761) | 1.0813 → +4.5 (1.0868) |
| ARM64 | pressure-standard-paced | Neoverse-V3 → Neoverse-V3 | 0.7787 → −998 (0.7465) | 0.9974 → −0.000046 (0.9988) |
| ARM64 | pressure-enhanced-paced | Neoverse-V3 → Neoverse-V3 | 0.6043 → −1,098 (0.5910) | 0.9999 → +0.000064 (1.0017) |

The mixed catalog rotates cases within a process. The two-client slow case
has ten measured requests per process. The 10,000-chunk case has two. Each
paced pressure case uses one large transfer per process, with a requested
64 KiB receive buffer. The [two-client controls](slow-pair.md) and
[longer streaming runs](dotnet11-projection-streaming.md) cover other
builds. They cannot provide copy controls for these jobs.

## Expanded requests

Each process serves seven cases in rotating order, with 1,000 measured
requests per case. Read the cells in the same order as the streaming
table.

| Target | Case | Rate | CPU | p50 | p95 | p99 |
| --- | --- | --- | --- | --- | --- | --- |
| x64 | chat-json | 1.0854 → +33.3 (1.1247) | 0.9690 → −0.905 (0.8518) | 0.9333 → −1.95 (0.8597) | 0.9147 → −1.24 (0.9394) | 1.0923 → +0.835 (1.0279) |
| x64 | responses-json | 1.0959 → +52.3 (1.1874) | 0.9074 → −1.28 (0.7963) | 0.8845 → −2.37 (0.8217) | 0.8671 → −4.3 (0.7927) | 1.0681 → −0.0525 (0.9983) |
| x64 | responses-sse | 1.0267 → +7.76 (1.0685) | 0.9758 → −0.938 (0.8961) | 0.9799 → −2.2 (0.9361) | 0.9592 → −2.72 (0.9302) | 0.9405 → −1.65 (0.9688) |
| x64 | standard-tools | 1.0128 → +9.84 (1.0875) | 0.8526 → −1.79 (0.8246) | 0.9876 → −2.57 (0.9253) | 0.9252 → −5.25 (0.8770) | 0.9663 → −2.37 (0.9558) |
| x64 | enhanced-tools | 1.0106 → +12.3 (1.1056) | 0.9295 → −2.35 (0.7861) | 0.9896 → −2.72 (0.9170) | 0.9873 → −7.39 (0.8245) | 0.9967 → −5.02 (0.9117) |
| ARM64 | chat-json | 1.0684 → +17.2 (1.0836) | 0.8837 → −1.3 (0.8430) | 0.9203 → −1.56 (0.9164) | 0.9335 → −2.45 (0.9052) | 1.0955 → +1.06 (1.0274) |
| ARM64 | responses-json | 1.1006 → +22.5 (1.1042) | 0.8631 → −1.54 (0.8114) | 0.8961 → −1.89 (0.8925) | 0.9146 → −3.68 (0.8552) | 1.0014 → +3.66 (1.0908) |
| ARM64 | responses-sse | 1.0485 → +5.93 (1.0572) | 0.8837 → −1.53 (0.8699) | 0.9531 → −2.01 (0.9467) | 0.9673 → −2.84 (0.9341) | 1.0304 → +0.714 (1.0130) |
| ARM64 | standard-tools | 1.0812 → +4.73 (1.0460) | 0.8195 → −1.84 (0.8509) | 0.9304 → −1.81 (0.9524) | 0.8755 → −2.36 (0.9461) | 0.9944 → +0.346 (1.0057) |
| ARM64 | enhanced-tools | 1.1129 → +6.94 (1.0675) | 0.7983 → −1.56 (0.8738) | 0.9032 → −2.39 (0.9369) | 0.9023 → −3.83 (0.9133) | 0.9894 → −2.3 (0.9616) |

The ten rows gained 4.6–18.7% in throughput. Two ARM64 p99 results
exceeded the allowance. Standard short rose 2.86 ms and Responses JSON
rose 3.66 ms. The preceding matrix flagged different tails. Each window
provides just enough observations to report p99 under this protocol.

## Admin and pricing

Authenticated setting reads gained throughput and used less CPU. Both
readiness medians now fell within the allowance, the larger of 10% or
50 ms per pair. Both had missed in the preceding study. Compare the
[controlled Admin trials](dotnet11-admin-runtime.md), which separately
examined the change to dynamic PGO on earlier builds.

Cells show paired differences and ratios against corrected .NET 10.

| Target | Reads/s | CPU | Peak | Readiness |
| --- | ---: | ---: | ---: | ---: |
| x64 | +638 (1.3786) | −0.493 (0.6843) | −7.75 (0.9675) | −8 (0.9957) |
| ARM64 | +530 (1.1971) | −0.299 (0.7048) | −2.13 (0.9910) | +4.35 (1.0029) |

The first candidate launches took 2.36 s against 1.87 s on x64 and
2.59 s against 1.54 s on ARM64. The remaining four launches had paired
median differences of −9.0 ms and +3.7 ms. Keep all five launches for the
decision and budget separately for fresh starts. The harness seeds the
store, includes observer startup in readiness and polls at 100 ms intervals.

All pricing p50 medians rose again. The largest increases were 196 µs
for an x64 Redis hit and 212 µs for an ARM64 cold fill. The table gives
differences in µs. This cache probe lacks independent timing controls.

| Target | Cold fill | Local hit | Redis hit |
| --- | ---: | ---: | ---: |
| x64 | +177 (1.3312) | +4.1 (1.1310) | +196 (1.5147) |
| ARM64 | +212 (1.4960) | +11.6 (1.7250) | +64.5 (1.2072) |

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

All six transfers completed. The
[earlier filtered study with default tiering](dotnet11-scrape-matrix.md)
also records a corrected x64 timeout. With only one transfer per build
and target here, the chance of another constrained reader stall is unknown.

| Target | Legacy | Corrected | Experiment |
| --- | ---: | ---: | ---: |
| x64 | 2.21 | 2.41 | 1.59 |
| ARM64 | 1.08 | 0.97 | 1.05 |

## Remaining signals

**ARM64 four-client 8 MiB audio rate missed in three successive matrices.**
The paired medians were 0.9255 in the
[filtered study](dotnet11-filtered-matrix.md), 0.9305 in the integrated
study and 0.9233 here. Four of five current pairs fell below 0.95,
with ratios spanning 0.8311–1.0090. The p50 rose 10.9 ms. CPU fell in
every pair. These runs serve just ten measured requests per process.
At 1 MiB the earlier ARM64 four-client misses did not recur. With one
client, ARM64 CPU exceeded its limit in three pairs (+2.81 ms per
request at the median).

On x64 both 1 MiB rates missed in the last three of five pairs.
With four clients the paired ratios ranged from 0.8182 to 1.0367
(9.4% sample coefficient of variation). With one client the range was
0.9086–1.0011 (4.8%). The four-client miss also appeared in the earlier
filtered study. Keep these short-window results separate from longer,
independently controlled transfers. The index preserves every audio
pair, elapsed times and the slowest three requests per window.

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
| x64 | audio-1MiB-c1 | rate −3.96 (0.9312) |
| x64 | audio-1MiB-c4 | rate −6.24 (0.9402), p50 +4.35 (1.1653) |
| ARM64 | audio-1MiB-c1 | CPU +2.81 (1.0853) |
| ARM64 | audio-8MiB-c4 | rate −1.34 (0.9233), p50 +10.9 (1.0597) |
| ARM64 | core standard-short | p99 +2.86 (1.0523) |
| ARM64 | core responses-json | p99 +3.66 (1.0908) |

</details>

## Verification

The [index](dotnet11-pooled-matrix.json) records the jobs and archive
digests, per-case outcomes, allocations where available, accounting and
published configuration checks. We verified each ZIP digest, source
archive and bound file. Replaying the archived summaries and financial
checks matched after normalizing local paths and platform metadata. The
8 KiB cases use request validation only. Keep the raw archives beyond CI
retention. See the [analysis procedure](../../scripts/qualification/README-analysis.md)
and [Admin protocol](../../scripts/qualification/AdminCache/README.txt).
