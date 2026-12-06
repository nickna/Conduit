# Gateway matrix after the batch integration

All eight archives verified. The integrated Gateway used less process CPU in
the streaming comparisons below. **ARM64 audio throughput, expanded
p99 on both targets and Admin readiness still need attention.** Known
spend reconciled within the documented cancellation limits. The matrix
does not grant release or performance acceptance.

The [integrated candidate](https://github.com/nickna/Conduit/commit/d5a5852bea5ca3b6428d71ad0c912c580ca655f1)
includes batch routing, persistence, billing changes and four additional
database migrations. The [preceding filtered matrix](dotnet11-filtered-matrix.md)
predates that integration. Both candidates use the narrower Prometheus
event counter subscription and disable dynamic PGO in the managed
Release Gateway.

See the [controlled mixed study](dotnet11-integrated-mixed.md) and the
[release decision](managed-release.md). This matrix exercises the existing
online request catalog. It cannot qualify batch submission, execution,
accounting or rollback through the changed schema.

## What was published

The [eight jobs](https://github.com/nickna/Conduit/actions/runs/47572104692)
used the integrated checkout for both the candidate and harness. All
92 bound runtime configuration files matched the preceding matrix byte
for byte. Six candidate Gateway publications set `System.Runtime.TieredPGO`
to false. No bound file sets a tier promotion threshold. The index records
source and publication changes.

The 342 candidate scrapes after measurement each reported five connected
event sources. Before measurement, 330 reported five and 12 reported
four. All 684 scrapes contained managed memory and processor count
samples. Runtime CPU, GC heap and HTTP started counters appeared in
244 before and 267 after, close to 243 and 268 in the preceding study.
Counts alone cannot identify a particular source or establish that every
counter is ready at the first scrape.

## What the numbers compare

Both matrices use Responses-corrected .NET 10 (`911d7b6bb`, SDK 10.0.404,
runtime 10.0.15) as reference. Each matrix tests one .NET 11 build (SDK
11.0.100, runtime 11.0.0) with synthetic loopback clients. The previous
matrix ran on separate hosts. Neither matrix includes an independent pair
of identical references. Changes between them cannot isolate the effect
of the integration from host differences.

Each ratio is the median of five candidate/reference pairs on the same
host. Each difference is the median of five corresponding differences.
Each final value gives the current difference and ratio in parentheses.
Rate is validated requests/s, CPU is
process ms per validated request, peak is sampled working set in MiB and
times are ms. Keep architectures, CPUs and workload windows separate.

## Streaming and slow readers

These cases stayed inside the working limits on both targets. The large
CPU reductions for paced pressure came with little change in rate. Each
client deliberately reads slowly, which limits how much faster the
transfer can finish. Keep pressure separate from the unpaced cases.

Each metric cell gives the previous filtered ratio, then the integrated
paired difference and ratio.

| Target | Case | CPU model in each study | CPU | Rate |
| --- | --- | --- | --- | --- |
| x64 | standard-slow | Xeon 6975P-C → Xeon 6973P-C | 0.4551 → −139 (0.4578) | 0.9964 → +0.0074 (1.0142) |
| x64 | standard-1000 | Xeon 6975P-C → Xeon 6973P-C | 0.3419 → −22.9 (0.5345) | 1.4038 → +7.94 (1.2286) |
| x64 | standard-10000 | Xeon 6975P-C → Xeon 6973P-C | 0.4240 → −322 (0.4046) | 1.8800 → +2.95 (1.8625) |
| x64 | standard-bursts | Xeon 6975P-C → Xeon 6973P-C | 0.6165 → −11.7 (0.5750) | 1.0902 → +4.6 (1.0797) |
| x64 | pressure-standard-paced | EPYC 7763 → Xeon 6975P-C | 0.6528 → −1,913 (0.6822) | 0.9936 → +0.000811 (1.0218) |
| x64 | pressure-enhanced-paced | EPYC 7763 → Xeon 6975P-C | 0.4963 → −1,487 (0.5488) | 1.0048 → +0.000630 (1.0171) |
| ARM64 | standard-slow | Neoverse-N2 → Neoverse-N2 | 0.4895 → −186 (0.5081) | 1.0031 → −0.000950 (0.9982) |
| ARM64 | standard-1000 | Neoverse-N2 → Neoverse-N2 | 0.4326 → −57.5 (0.3564) | 1.3595 → +10.7 (1.4366) |
| ARM64 | standard-10000 | Neoverse-N2 → Neoverse-N2 | 0.3265 → −426 (0.4236) | 2.3257 → +2.85 (2.0147) |
| ARM64 | standard-bursts | Neoverse-N2 → Neoverse-N2 | 0.4806 → −17.3 (0.4577) | 1.0818 → +4.12 (1.0813) |
| ARM64 | pressure-standard-paced | Neoverse-V3 → Neoverse-V3 | 0.7603 → −975 (0.7787) | 0.9968 → −0.000097 (0.9974) |
| ARM64 | pressure-enhanced-paced | Neoverse-V3 → Neoverse-V3 | 0.6098 → −866 (0.6043) | 1.0146 → −0.000005 (0.9999) |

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
| x64 | chat-json | 1.1066 → +24.3 (1.0854) | 0.9093 → −0.176 (0.9690) | 0.9003 → −0.874 (0.9333) | 0.9235 → −1.64 (0.9147) | 0.9666 → +2.54 (1.0923) |
| x64 | responses-json | 1.1179 → +27.7 (1.0959) | 0.8981 → −0.546 (0.9074) | 0.8701 → −1.51 (0.8845) | 0.8847 → −2.56 (0.8671) | 0.9899 → +2.76 (1.0681) |
| x64 | responses-sse | 1.0233 → +3.38 (1.0267) | 0.9468 → −0.217 (0.9758) | 0.9816 → −0.613 (0.9799) | 0.9651 → −1.45 (0.9592) | 1.0050 → −2.9 (0.9405) |
| x64 | standard-tools | 1.0288 → +1.6 (1.0128) | 0.8779 → −1.5 (0.8526) | 0.9701 → −0.381 (0.9876) | 0.9584 → −2.77 (0.9252) | 0.9825 → −1.63 (0.9663) |
| x64 | enhanced-tools | 1.0719 → +1.32 (1.0106) | 0.7708 → −0.693 (0.9295) | 0.9552 → −0.324 (0.9896) | 0.8907 → −0.466 (0.9873) | 0.8163 → −0.145 (0.9967) |
| ARM64 | chat-json | 1.1055 → +12.9 (1.0684) | 0.8793 → −1.04 (0.8837) | 0.8976 → −1.61 (0.9203) | 0.9229 → −1.78 (0.9335) | 1.0407 → +3.83 (1.0955) |
| ARM64 | responses-json | 1.1446 → +20.1 (1.1006) | 0.8242 → −1.2 (0.8631) | 0.8586 → −1.96 (0.8961) | 0.8794 → −2.21 (0.9146) | 1.0041 → +0.0579 (1.0014) |
| ARM64 | responses-sse | 1.0382 → +5.06 (1.0485) | 0.8689 → −1.44 (0.8837) | 0.9634 → −1.76 (0.9531) | 0.9383 → −1.43 (0.9673) | 0.9967 → +1.7 (1.0304) |
| ARM64 | standard-tools | 1.0608 → +7.73 (1.0812) | 0.8537 → −2.58 (0.8195) | 0.9376 → −2.83 (0.9304) | 0.9385 → −6.12 (0.8755) | 0.9971 → −0.348 (0.9944) |
| ARM64 | enhanced-tools | 1.0595 → +10.4 (1.1129) | 0.8355 → −2.99 (0.7983) | 0.9410 → −3.93 (0.9032) | 0.9272 → −4.84 (0.9023) | 0.9678 → −0.645 (0.9894) |

The ten rows all gained throughput and used less CPU. Three completion
tails exceeded their allowances. Chat p99 rose 2.54 ms on x64 and
3.83 ms on ARM64. Responses JSON p99 rose 2.76 ms on x64. Each process
provides just enough observations for the protocol to report p99.
The mixed study adds identical reference controls and more rotations.

## Admin and pricing

Authenticated setting reads gained throughput and used less CPU.
**Readiness exceeded the allowance on both targets.** The harness starts
a fresh Admin against a seeded store and polls at 100 ms intervals.
The allowance is the larger of 10% or 50 ms per pair. The x64 median
was 0.17% above that allowance and the ARM64 median 0.91% above it.
Cells show paired differences and ratios against corrected .NET 10.

| Target | Reads/s | CPU | Peak | Readiness |
| --- | ---: | ---: | ---: | ---: |
| x64 | +346 (1.2198) | −0.432 (0.7120) | +2.18 (1.0091) | +213 (1.1019) |
| ARM64 | +131 (1.1066) | −0.527 (0.7608) | −1.05 (0.9958) | +292 (1.1100) |

First launches took 3.32 s against 2.19 s on x64 and 4.54 s against
2.86 s on ARM64. For the remaining four launches the descriptive paired
medians were +159 ms (1.0751) and +254 ms (1.0942). Keep all five
pairs for the decision. The small excess over the allowance and the
polling interval make independent startup measurements useful. These
timings include observer startup and health polling. They cannot isolate
migration work. See the [controlled Admin study](dotnet11-integrated-admin.md)
for independent startup measurements.

Pricing p50 differences are in µs. All medians rose again. The largest
absolute increases were 146 µs for an x64 Redis hit and 213 µs for an
ARM64 cold fill. This cache probe lacks an independent timing control.

| Target | Cold fill | Local hit | Redis hit |
| --- | ---: | ---: | ---: |
| x64 | +122 (1.1962) | +4.7 (1.1958) | +146 (1.3270) |
| ARM64 | +213 (1.2805) | +9.7 (1.3896) | +115 (1.2433) |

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

All six transfers completed in this matrix. The
[earlier filtered study with default tiering](dotnet11-scrape-matrix.md)
also records a corrected x64 timeout. One transfer per build and target
cannot estimate how often a constrained reader may stall.

| Target | Legacy | Corrected | Experiment |
| --- | ---: | ---: | ---: |
| x64 | 1.64 | 1.76 | 1.15 |
| ARM64 | 2.51 | 2.56 | 2.25 |

## Remaining signals

**Four-client audio on ARM64 needs a separate check.** At 8 MiB the
rate median missed in both studies (0.9255 previously, 0.9305 here).
Four of five earlier pairs and three of five current pairs fell below
0.95. The current ratios ranged from 0.8514 to 1.1255, with a sample
coefficient of variation of 12.5%. Each process served just ten measured
requests in 0.53–0.73 s on the candidate. The previous p50 miss did
not recur. At 1 MiB three of five current rate pairs missed, with ratios
from 0.9220 to 1.0077 and a coefficient of variation of 3.7%. The p50
also rose 3.84 ms. Process CPU per request fell at both sizes (0.8468
and 0.9633 respectively). These short windows cannot establish whether
the lower rates persist. See the [controlled short workloads](dotnet11-integrated-short.md).

The x64 1 MiB rate miss did not repeat (0.9272 previously, 1.0414
here). Its paired rate variation fell from 14.5% to 4.9%. The x64 main
CPU model changed. For both targets the index preserves all five pairs,
including elapsed times and the slowest three requests in each window.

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
| x64 | core chat-json | p99 +2.54 (1.0923) |
| x64 | core responses-json | p99 +2.76 (1.0681) |
| x64 | admin-cache measure | ready +213 (1.1019) |
| ARM64 | audio-1MiB-c4 | rate −4.87 (0.9385), p50 +3.84 (1.1073) |
| ARM64 | audio-8MiB-c4 | rate −1.15 (0.9305) |
| ARM64 | core chat-json | p99 +3.83 (1.0955) |
| ARM64 | admin-cache measure | ready +292 (1.1100) |

</details>

## Verification

The [index](dotnet11-integrated-matrix.json) records the jobs and archive
digests, per-case outcomes, allocations where available, accounting and
published configuration checks. We verified each ZIP digest, source
archive and bound file. Replaying the archived summaries and financial
checks matched after normalizing local paths and platform metadata. The
8 KiB cases use request validation only. Keep the raw archives beyond CI
retention. See the [analysis procedure](../../scripts/qualification/README-analysis.md)
and [Admin protocol](../../scripts/qualification/AdminCache/README.txt).
