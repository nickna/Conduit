# Gateway and Admin matrix with a private key for the read pool

All eight archives verified. The expanded requests gained throughput
and used less process CPU on both targets. **Chat tails and short x64
audio transfers need attention.** Known spend reconciled within the
documented cancellation limits. The legacy ARM64 constrained reader
again reached its deadline. This matrix grants no release exception.

The [candidate](https://github.com/nickna/Conduit/commit/4f333a6d6886411af1243c46863d04d9b4b26c32)
registers its bounded EF context pool under a private key. An embedding
host can register an unkeyed pool without redirecting reads. The
[preceding pooled matrix](dotnet11-pooled-matrix.md) predates this change.
Both builds disable dynamic PGO for managed Release Gateway and Admin.

See the [mixed study](dotnet11-isolated-mixed.md) and the
[release decision](managed-release.md). The existing online request
catalog cannot qualify batch operations or rollback.

## What was published

The [eight jobs](https://github.com/nickna/Conduit/actions/runs/47598512481)
used the candidate checkout for both product and harness. All 92 bound
runtime configurations matched the preceding matrix byte for byte.
The six candidate Gateway publications and the two candidate Admin
publications set `System.Runtime.TieredPGO` to false. No bound file sets
a tier promotion threshold. The index records source and publication
changes.

All 342 candidate scrapes after measurement reported five connected
event sources. Before measurement, 330 reported five and 12 reported
four. Every scrape contained managed memory and processor count.
Runtime CPU, GC heap and HTTP started samples appeared in 254 before
and 281 after. Counts alone cannot identify an individual source.

## What the numbers compare

Both matrices use Responses-corrected .NET 10 (`911d7b6bb`, SDK 10.0.404,
runtime 10.0.15) as reference. Each matrix tests one .NET 11 build (SDK
11.0.100, runtime 11.0.0) with synthetic loopback clients. The previous
matrix ran on separate hosts. Neither matrix includes an independent pair
of identical references. Changes between them cannot isolate the effect
of the registration change from host differences.

Each ratio is the median of five candidate/reference pairs on the same
host. Each difference is the median of five corresponding differences.
Each final value gives the current difference and ratio in parentheses.
Rate is validated requests/s, CPU is
process ms per validated request, peak is sampled working set in MiB and
times are ms. Keep architectures, CPUs and workload windows separate.

## Streaming and slow readers

These cases stayed inside the working limits. CPU fell in every row.
On ARM64 both main and pressure ran on N2. See the
[separate V3 comparisons](dotnet11-isolated-mixed-v3.md) for mixed
workloads on that processor.

Each metric cell gives the previous pooled ratio, then the new
paired difference and ratio.

| Target | Case | CPU model in each study | CPU | Rate |
| --- | --- | --- | --- | --- |
| x64 | standard-slow | Xeon 6975P-C → EPYC 7763 | 0.5582 → −344 (0.3446) | 0.9778 → −0.0118 (0.9772) |
| x64 | standard-1000 | Xeon 6975P-C → EPYC 7763 | 0.6225 → −57.8 (0.4645) | 1.3730 → +7.27 (1.3817) |
| x64 | standard-10000 | Xeon 6975P-C → EPYC 7763 | 0.4234 → −1,076 (0.2792) | 1.7922 → +2.59 (2.5227) |
| x64 | standard-bursts | Xeon 6975P-C → EPYC 7763 | 0.6680 → −16.1 (0.5722) | 1.0921 → +5.05 (1.1011) |
| x64 | pressure-standard-paced | Xeon 6975P-C → EPYC 9V45 | 0.7250 → −1,250 (0.6690) | 0.9635 → −0.000308 (0.9918) |
| x64 | pressure-enhanced-paced | Xeon 6975P-C → EPYC 9V45 | 0.5667 → −2,037 (0.5498) | 1.0094 → +0.000053 (1.0014) |
| ARM64 | standard-slow | Neoverse-N2 → Neoverse-N2 | 0.4891 → −106 (0.6535) | 0.9997 → −0.014 (0.9731) |
| ARM64 | standard-1000 | Neoverse-N2 → Neoverse-N2 | 0.4985 → −58 (0.3786) | 1.4352 → +10.6 (1.5845) |
| ARM64 | standard-10000 | Neoverse-N2 → Neoverse-N2 | 0.2953 → −432 (0.3566) | 2.3490 → +2.94 (1.9534) |
| ARM64 | standard-bursts | Neoverse-N2 → Neoverse-N2 | 0.4761 → −17 (0.5037) | 1.0868 → +3.9 (1.0805) |
| ARM64 | pressure-standard-paced | Neoverse-V3 → Neoverse-N2 | 0.7465 → −1,782 (0.7340) | 0.9988 → +0.000164 (1.0043) |
| ARM64 | pressure-enhanced-paced | Neoverse-V3 → Neoverse-N2 | 0.5910 → −1,704 (0.5785) | 1.0017 → +0.000330 (1.0088) |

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
| x64 | chat-json | 1.1247 → +23.1 (1.1176) | 0.8518 → −1.56 (0.8054) | 0.8597 → −2.49 (0.8684) | 0.9394 → −4.13 (0.8616) | 1.0279 → +3.5 (1.0709) |
| x64 | responses-json | 1.1874 → +45 (1.2367) | 0.7963 → −2.83 (0.6922) | 0.8217 → −3.98 (0.7948) | 0.7927 → −7.92 (0.7722) | 0.9983 → −0.789 (0.9860) |
| x64 | responses-sse | 1.0685 → +7.61 (1.0726) | 0.8961 → −2.89 (0.7637) | 0.9361 → −2.76 (0.9243) | 0.9302 → −3.83 (0.9158) | 0.9688 → −1.26 (0.9814) |
| x64 | standard-tools | 1.0875 → +8.57 (1.0878) | 0.8246 → −6.07 (0.6049) | 0.9253 → −2.79 (0.9270) | 0.8770 → −7.35 (0.8562) | 0.9558 → −2.66 (0.9638) |
| x64 | enhanced-tools | 1.1056 → +8.19 (1.0810) | 0.7861 → −5.78 (0.6113) | 0.9170 → −2.48 (0.9341) | 0.8245 → −5.44 (0.8875) | 0.9117 → −2.71 (0.9618) |
| ARM64 | chat-json | 1.0836 → +14.9 (1.0792) | 0.8430 → −1.18 (0.8667) | 0.9164 → −1.05 (0.9465) | 0.9052 → −4.63 (0.8505) | 1.0274 → +2.36 (1.0546) |
| ARM64 | responses-json | 1.1042 → +22 (1.1299) | 0.8114 → −1.57 (0.8298) | 0.8925 → −2.76 (0.8780) | 0.8552 → −4.63 (0.8327) | 1.0908 → −1.67 (0.9607) |
| ARM64 | responses-sse | 1.0572 → +6.22 (1.0680) | 0.8699 → −1.74 (0.8805) | 0.9467 → −2.28 (0.9419) | 0.9341 → −2.28 (0.9498) | 1.0130 → +1 (1.0169) |
| ARM64 | standard-tools | 1.0460 → +3.99 (1.0441) | 0.8509 → −2.39 (0.8449) | 0.9524 → −1.73 (0.9597) | 0.9461 → −2.34 (0.9530) | 1.0057 → −5.01 (0.9293) |
| ARM64 | enhanced-tools | 1.0675 → +6.85 (1.0734) | 0.8738 → −2.36 (0.8501) | 0.9369 → −2.4 (0.9421) | 0.9133 → −6.53 (0.8783) | 0.9616 → −2.53 (0.9614) |

The ten rows gained 4.4–23.7% in throughput. Chat p99 rose 3.50 ms
on x64 and 2.36 ms on ARM64, exceeding the allowances. Each process
provides just enough observations to report p99. The preceding ARM64
standard short and Responses JSON p99 misses did not recur.

## Admin and pricing

Authenticated setting reads gained throughput and used less process CPU.
Both readiness medians stayed inside the allowance, the larger of 10%
or 50 ms per pair. Cells show paired differences and ratios against
corrected .NET 10.

| Target | Reads/s | CPU | Peak | Readiness |
| --- | ---: | ---: | ---: | ---: |
| x64 | +336 (1.2999) | −0.455 (0.7642) | −1.93 (0.9919) | −9.62 (0.9965) |
| ARM64 | +575 (1.2123) | −0.332 (0.6880) | −1.84 (0.9923) | +106 (1.0746) |

**Budget separately for the first launch.** The first x64 launch took
5.00 s against 2.76 s. On Neoverse-V3 it took 3.25 s against 1.43 s.
The remaining four launches had descriptive median differences of
−14.7 ms and +63.4 ms respectively. Keep all five pairs for the decision.
The harness seeds the store, includes observer startup and polls for
readiness at 100 ms intervals.

All pricing p50 medians rose. The largest increases were 337 µs for
an x64 Redis hit and 196 µs for an ARM64 cold fill. The table gives
differences in µs. This cache probe lacks independent timing controls.

| Target | Cold fill | Local hit | Redis hit |
| --- | ---: | ---: | ---: |
| x64 | +115 (1.1493) | +6.9 (1.2197) | +337 (1.7523) |
| ARM64 | +196 (1.4479) | +10.6 (1.6199) | +53.6 (1.1718) |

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

**The legacy ARM64 transfer again missed the deadline.** On Neoverse-N2
it stopped after 120.030 s with 8,414 chunks, 10,264,311 bytes and no
usage event. Both corrected and candidate transfers completed on each
target. Keep constrained readers in staging checks. Other studies
include a [corrected x64 timeout](dotnet11-scrape-matrix.md), and one
transfer per build and target cannot estimate the probability of a stall.

| Target | Legacy | Corrected | Experiment |
| --- | ---: | ---: | ---: |
| x64 | 1.80 | 1.84 | 1.25 |
| ARM64 | deadline | 2.59 | 2.22 |

## Remaining signals

**Short Chat on x64 exceeded the p95 allowance in four of five pairs.**
This case serves 100 measured requests per process. Candidate p95 rose
7.32 ms at the paired median. Both builds had their highest p95 in the
first pair (96.95 ms against 91.33 ms). The largest difference came in
the third pair (53.16 ms against 29.74 ms). Keep this window separate
from the 1,000-request expanded case. The index records the individual
values for both matrices.

At 1 MiB with one audio client on x64, rate missed in three of five
pairs and CPU missed in four. Rate ratios span 0.8819–1.0593. CPU
ratios span 0.7885–1.2185. The preceding study also flagged rate,
on a different x64 model. Earlier four-client misses did not recur.
In particular, ARM64 8 MiB rate reached 1.0533 after missing in
three successive matrices. Keep the historical results. These brief
transfers have no independent timing controls in the broad jobs.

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
| x64 | chat-json | p95 +7.32 (1.2546) |
| x64 | audio-1MiB-c1 | rate −3.06 (0.9284), CPU +5.28 (1.1509) |
| x64 | core chat-json | p99 +3.5 (1.0709) |
| ARM64 | core chat-json | p99 +2.36 (1.0546) |

</details>

## Verification

The [index](dotnet11-isolated-matrix.json) records the jobs and archive
digests, per-case outcomes, allocations where available, accounting and
published configuration checks. We verified each ZIP digest, source
archive and bound file. Replaying the archived summaries and financial
checks matched after normalizing local paths and platform metadata. The
8 KiB cases use request validation only. Keep the raw archives beyond CI
retention. See the [analysis procedure](../../scripts/qualification/README-analysis.md)
and [Admin protocol](../../scripts/qualification/AdminCache/README.txt).
