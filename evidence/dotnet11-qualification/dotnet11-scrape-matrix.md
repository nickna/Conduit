# Gateway measurements after narrowing the metrics subscription

**Expanded requests met every measurable limit, but long streams and
audio still need attention.** On ARM64 the 10,000-chunk stream lost
27% of its rate against corrected .NET 10. Slow clients needed more
server CPU on both targets. Keep the 17 measurements outside their
limits visible when choosing the Gateway tiering settings.

The [candidate](https://github.com/nickna/Conduit/commit/e6f0ba205750b620195840225b13a104eae9316a)
keeps the combined provider read, restores the runtime defaults for tier
promotion and dynamic PGO, and [filters the async profiler event source](../../Shared/ConduitLLM.Core/Extensions/PrometheusMetricsEndpointExtensions.cs)
out of the Prometheus event counter subscription. An explicit tracing
session can still request that source.

See the [controlled mixed study](dotnet11-scrape-mixed.md) and the
[release decision](managed-release.md). These host measurements grant
no deployment approval or exception.

## What was published

The [eight jobs](https://github.com/nickna/Conduit/actions/runs/47553768910)
are compared with the [provider matrix](dotnet11-provider-matrix.md).
Of 92 bound runtime configuration files, six changed. Each is a candidate
Gateway publication. Removing `System.Runtime.TieredPGO=false` from the
previous file gives the same parsed configuration as this publication.
No file sets a tier promotion threshold. The product diff also includes
a contract type forwarder. The qualification harness changed between runs.

The harness scrapes Gateway metrics after any warmups, before opening
the measured window, then again after measurement. In all 342 candidate
responses after measurement, the event counter adapter reported five
connected sources, down from six in the previous matrix. This matches
the corrected .NET 10 count. All 684 candidate responses contained
memory and processor count samples. Periodic CPU, heap and HTTP request
counters appeared in 280 of 342 responses after measurement, compared
with 274 previously. Totals alone cannot identify a source or prove
complete metric coverage. The index records counts and response digests.

## What the numbers compare

Both matrices use Responses-corrected .NET 10 (`911d7b6bb`, SDK 10.0.404,
runtime 10.0.15) as reference. Each matrix tests one .NET 11 build (SDK
11.0.100, runtime 11.0.0) with synthetic loopback clients. The previous
matrix ran on separate hosts. Neither matrix includes an independent pair
of identical references. Changes between them cannot isolate the effect
of the filter or the runtime settings.

Each ratio is the median of five candidate/reference pairs on the same
host. Each difference is the median of five corresponding differences.
In the next two tables, each metric cell shows **previous ratio → experimental
difference (experimental ratio)**. Rate is validated requests/s, CPU is
process ms per validated request, peak is sampled working set in MiB and
times are ms. Keep architectures, CPUs and workload windows separate.

## Streaming and slow readers

Slow clients kept similar delivery rates while CPU per request rose
by 102 ms on x64 and 61 ms on ARM64. The ARM64 increase appeared in
all five pairs. On x64 it depended on process history. With 687–927
preceding requests the CPU ratio ranged from 1.330 to 1.936. With
447–567 it ranged from 0.927 to 0.978. Each position has one observation
per build in a fresh process. The index preserves every pair.

For the ARM64 10,000-chunk stream, p50 rose by 93.5 ms and CPU by
209 ms per request. CPU also rose in the shorter 1,000-chunk case.
Check longer streams with matched history and identical references.

All measurable limits held in the separate 64 KiB pressure jobs. On
ARM64 the fast standard transfer improved by 0.574 requests/s and
26.7 ms at p50. The paced standard transfer used 143 ms more CPU
per request and came within two percentage points of the CPU limit.
Both ARM64 pressure jobs used V3. Both main jobs used N2.

| Target | Case | Previous → current CPU model | CPU | Rate |
| --- | --- | --- | --- | --- |
| x64 | standard-slow | EPYC 9V45 → Xeon 6975P-C | 0.4924 → +102 (1.3297) | 0.9888 → +0.00523 (1.0101) |
| x64 | standard-1000 | EPYC 9V45 → Xeon 6975P-C | 0.6581 → +2.02 (1.0292) | 1.1024 → +1.13 (1.0431) |
| x64 | standard-10000 | EPYC 9V45 → Xeon 6975P-C | 0.4052 → +28.4 (1.0513) | 1.6255 → −0.179 (0.9564) |
| x64 | standard-bursts | EPYC 9V45 → Xeon 6975P-C | 0.6560 → −4.49 (0.8367) | 1.0355 → +1.74 (1.0312) |
| x64 | pressure-standard-paced | Xeon 6975P-C → EPYC 9V74 | 0.7326 → −421 (0.9375) | 1.0196 → +0.000073 (1.0020) |
| x64 | pressure-enhanced-paced | Xeon 6975P-C → EPYC 9V74 | 0.5556 → −1,644 (0.6031) | 1.0173 → −0.000101 (0.9972) |
| ARM64 | standard-slow | Neoverse-N2 → Neoverse-N2 | 0.5988 → +61 (1.1816) | 0.9967 → +0.0021 (1.0041) |
| ARM64 | standard-1000 | Neoverse-N2 → Neoverse-N2 | 0.4762 → +12 (1.1071) | 1.2791 → +0.216 (1.0185) |
| ARM64 | standard-10000 | Neoverse-N2 → Neoverse-N2 | 0.3902 → +209 (1.3168) | 1.7902 → −0.803 (0.7322) |
| ARM64 | standard-bursts | Neoverse-N2 → Neoverse-N2 | 0.4955 → −1.5 (0.9487) | 1.0791 → +0.681 (1.0135) |
| ARM64 | pressure-standard-paced | Neoverse-V3 → Neoverse-V3 | 0.7773 → +143 (1.0324) | 0.9943 → −0.000063 (0.9983) |
| ARM64 | pressure-enhanced-paced | Neoverse-V3 → Neoverse-V3 | 0.6337 → −692 (0.8067) | 0.9992 → +0.000155 (1.0041) |

The mixed catalog rotates cases within a process. The two-client slow case
has ten measured requests per process. The 10,000-chunk case has two. Each
paced pressure case uses one large transfer per process, with a requested
64 KiB receive buffer. The [two-client controls](slow-pair.md) and
[longer streaming runs](dotnet11-projection-streaming.md) cover other
builds. They cannot provide copy controls for these jobs.

## Expanded requests

Each process serves seven cases in rotating order, with 1,000 measured
requests per case. The table includes the earlier Responses and tool risks.

| Target | Case | Rate | CPU | p50 | p95 | p99 |
| --- | --- | --- | --- | --- | --- | --- |
| x64 | chat-json | 1.0687 → +43.6 (1.1660) | 0.9061 → −1.04 (0.8431) | 0.9227 → −2.12 (0.8371) | 0.9107 → −3.34 (0.8427) | 0.9775 → −1.37 (0.9567) |
| x64 | responses-json | 1.1052 → +47.7 (1.1695) | 0.8534 → −1.01 (0.8385) | 0.8714 → −2.13 (0.8388) | 0.8598 → −2.35 (0.9034) | 1.0690 → −2.79 (0.9526) |
| x64 | responses-sse | 1.0825 → +9.23 (1.0823) | 0.8692 → −1.28 (0.8507) | 0.9176 → −2.49 (0.9284) | 0.9174 → −3.06 (0.9226) | 0.9787 → −1.58 (0.9671) |
| x64 | standard-tools | 1.0729 → +2.4 (1.0239) | 0.8340 → −1.07 (0.9249) | 0.9299 → −1.23 (0.9678) | 0.9340 → +0.0204 (1.0004) | 0.9752 → −2.25 (0.9692) |
| x64 | enhanced-tools | 1.0438 → +6.43 (1.0570) | 0.7663 → −1.12 (0.8731) | 0.9622 → −2.3 (0.9349) | 0.9268 → −1.65 (0.9581) | 0.9579 → −1.79 (0.9648) |
| ARM64 | chat-json | 1.0714 → +20.1 (1.1265) | 0.9521 → −1.83 (0.8268) | 0.9466 → −2.69 (0.8792) | 0.9493 → −2.5 (0.9122) | 1.0380 → −1.7 (0.9582) |
| ARM64 | responses-json | 1.0552 → +13.5 (1.0749) | 0.9116 → −1.39 (0.8563) | 0.9367 → −1.56 (0.9254) | 0.9740 → −2.51 (0.9074) | 1.0467 → −0.762 (0.9814) |
| ARM64 | responses-sse | 1.0227 → +4.77 (1.0502) | 0.9346 → −1.61 (0.8775) | 0.9758 → −1.89 (0.9537) | 0.9828 → −1.98 (0.9580) | 1.0362 → −2.07 (0.9654) |
| ARM64 | standard-tools | 1.0197 → +5.15 (1.0535) | 0.9462 → −1.86 (0.8615) | 0.9808 → −2.13 (0.9475) | 0.9702 → −2.14 (0.9536) | 1.0345 → −2.91 (0.9522) |
| ARM64 | enhanced-tools | 1.0132 → +3.78 (1.0391) | 0.9192 → −2.01 (0.8488) | 0.9880 → −1.69 (0.9582) | 0.9642 → −1.88 (0.9592) | 1.0289 → −2.66 (0.9595) |

All seven expanded cases on both architectures met the measurable
limits. Chat gained 43.6 requests/s on x64 and 20.1 on ARM64. The
earlier x64 Responses JSON and ARM64 standard short p99 signals did
not recur in this matrix. Use the separate mixed comparison to check
which results have stable controls.

## Admin and pricing

The short authenticated Admin setting read met every measurable limit
on both targets. Throughput rose and CPU per request fell. Readiness
took about 140 ms longer. Each cell shows the difference and ratio
against corrected .NET 10. Allocation remains unqualified.

| Target | Reads/s | CPU | Peak | Readiness |
| --- | ---: | ---: | ---: | ---: |
| x64 | +356 (1.2045) | −0.323 (0.7835) | −1.28 (0.9946) | +139 (1.0742) |
| ARM64 | +169 (1.1485) | −0.47 (0.8014) | −2.8 (0.9886) | +138 (1.0481) |

Pricing p50 differences are in µs. All six medians rose again. Redis
hits on x64 added 245 µs, the largest absolute increase here and close
to the 244 µs in the previous matrix. This probe checks ownership and
cache behavior. It has no identical-copy timing control. Check latency
under the intended cache mix.

| Target | Cold fill | Local hit | Redis hit |
| --- | ---: | ---: | ---: |
| x64 | +188 (1.3676) | +5.3 (1.1704) | +245 (1.6979) |
| ARM64 | +137 (1.1619) | +11.4 (1.4559) | +107 (1.2360) |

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

The [corrected x64 request](https://github.com/nickna/Conduit/actions/runs/47553768910/job/145779126400)
hit the deadline at 120.023 s with 10,113,031 bytes, 8,290 content
chunks and no usage event. All five other requests finished. The
[previous matrix](dotnet11-provider-matrix.md) saw a legacy ARM64
timeout instead. One transfer per build and target cannot estimate
stall frequency or exclude a candidate stall.

| Target | Legacy | Corrected | Experiment |
| --- | ---: | ---: | ---: |
| x64 | 2.87 | deadline | 2.55 |
| ARM64 | 2.41 | 2.39 | 2.24 |

## Remaining signals

All four ARM64 audio cases needed more CPU. Single-client 8 MiB audio
also added 48.3 MiB of sampled peak working set. On x64 the same case
lost 0.859 requests/s. These are small samples without identical-copy
controls. Retain the signals and check representative payloads and
concurrency before assuming capacity is unchanged.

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
| x64 | standard-10000 | CPU +28.4 (1.0513) |
| x64 | standard-slow | CPU +102 (1.3297) |
| x64 | audio-1MiB-c1 | CPU +2.45 (1.1059) |
| x64 | audio-8MiB-c1 | rate −0.859 (0.9427) |
| x64 | audio-8MiB-c4 | CPU +5.96 (1.0975) |
| ARM64 | standard-100 | p50 +3.06 (1.0841) |
| ARM64 | standard-1000 | p50 +14.8 (1.1223), CPU +12 (1.1071) |
| ARM64 | standard-10000 | rate −0.803 (0.7322), p50 +93.5 (1.3060), CPU +209 (1.3168) |
| ARM64 | standard-slow | CPU +61 (1.1816) |
| ARM64 | audio-1MiB-c1 | CPU +3.49 (1.0915) |
| ARM64 | audio-8MiB-c1 | CPU +9.81 (1.0670), peak +48.3 (1.1208) |
| ARM64 | audio-1MiB-c4 | CPU +1.57 (1.0627) |
| ARM64 | audio-8MiB-c4 | CPU +6.04 (1.0594) |

</details>

## Verification

The [index](dotnet11-scrape-matrix.json) records the jobs and archive
digests, per-case outcomes, allocations where available, accounting and
published configuration checks. We verified each ZIP digest, source
archive, source commit and tree, harness file and bound publication.
Replaying the archived summaries and financial
checks matched after normalizing local paths and platform metadata. The
8 KiB cases use request validation only. Keep the raw archives beyond CI
retention. See the [analysis procedure](../../scripts/qualification/README-analysis.md)
and [Admin protocol](../../scripts/qualification/AdminCache/README.txt).
