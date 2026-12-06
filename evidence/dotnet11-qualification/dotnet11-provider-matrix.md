# Gateway with a combined provider and credential read

**Expanded Chat and Responses throughput recovered on both targets.**
CPU per request stayed below the reference in the expanded catalog
and the slow stream. Seven other measurements exceeded the working
limits, including fast delivery on ARM64. Cancellation accounting
still leaves holds. Keep those limits visible in the release decision.

The [candidate](https://github.com/nickna/Conduit/commit/aa77c9b3d0bf3834a0657e046908819582873b91)
lets the managed Gateway use a [single provider selection read](../../Shared/ConduitLLM.Configuration/Repositories/ProviderRepository.cs)
when the built-in provider service has compatible repositories using the
same context factory. Explicit selection readers still take precedence.
The [preceding matrix](dotnet11-tiered-pgo-matrix.md) used separate reads.
Both trials disable dynamic PGO in the managed Release Gateway.

See the [controlled mixed study](dotnet11-provider-mixed.md) for independent
checks and the [release decision](managed-release.md) for deployment scope.
These host builds grant no exception or approval.

## What was published

The [eight jobs](https://github.com/nickna/Conduit/actions/runs/47538596558)
used the same published runtime configuration as the preceding trial.
All 92 bound runtime configuration files matched byte for byte. Each of
the six candidate Gateway publications retained `System.Runtime.TieredPGO=false`.
The index lists changed files. Between the two trials the product changes
are confined to five shared source files. The harness checkout also changed.

## What the numbers compare

Both matrices use Responses-corrected .NET 10 (`911d7b6bb`, SDK 10.0.404,
runtime 10.0.15) as reference. Each matrix tests one .NET 11 build (SDK
11.0.100, runtime 11.0.0) with synthetic loopback clients. The two builds
share product sources apart from the provider changes. The previous
matrix ran on separate hosts. Neither matrix includes an independent pair
of identical references. Changes between them cannot isolate the effect
of the combined read or settle the earlier controlled findings.

Each ratio is the median of five candidate/reference pairs on the same
host. Each difference is the median of five corresponding differences.
In the next two tables, each metric cell shows **previous ratio → experimental
difference (experimental ratio)**. Rate is validated requests/s, CPU is
process ms per validated request, peak is sampled working set in MiB and
times are ms. Keep architectures, CPUs and workload windows separate.

## Streaming and slow readers

The two-client slow case used 150 ms less CPU per completed request on
x64 and 136 ms less on ARM64. Delivery rates stayed within 2% of the
reference. The 10,000-chunk case again used less CPU and completed faster
on both targets. These short samples do not establish sustained capacity.

The large standard paced stream used 1,321 ms less CPU per request on
x64 and 855 ms less on ARM64 than corrected .NET 10. Pacing kept rates
close to the reference. With a fast reader on ARM64, the same standard
transfer lost 0.217 requests/s (0.8953) and added 23.5 ms to p50.
This comparison used Neoverse-V3. Check delivery on deployment hardware
and networks before drawing a capacity conclusion.

| Target | Case | Previous → current CPU model | CPU | Rate |
| --- | --- | --- | --- | --- |
| x64 | standard-slow | Xeon 6975P-C → EPYC 9V45 | 0.4798 → −150 (0.4924) | 0.9653 → −0.006 (0.9888) |
| x64 | standard-1000 | Xeon 6975P-C → EPYC 9V45 | 0.5146 → −12.7 (0.6581) | 1.5559 → +3.95 (1.1024) |
| x64 | standard-10000 | Xeon 6975P-C → EPYC 9V45 | 0.4004 → −254 (0.4052) | 1.8218 → +3.43 (1.6255) |
| x64 | standard-bursts | Xeon 6975P-C → EPYC 9V45 | 0.6437 → −7.72 (0.6560) | 1.0367 → +1.87 (1.0355) |
| x64 | pressure-standard-paced | EPYC 7763 → Xeon 6975P-C | 0.7467 → −1,321 (0.7326) | 1.0078 → +0.000716 (1.0196) |
| x64 | pressure-enhanced-paced | EPYC 7763 → Xeon 6975P-C | 0.5173 → −1,866 (0.5556) | 1.0105 → +0.000639 (1.0173) |
| ARM64 | standard-slow | Neoverse-N2 → Neoverse-N2 | 0.5239 → −136 (0.5988) | 0.9787 → −0.0017 (0.9967) |
| ARM64 | standard-1000 | Neoverse-N2 → Neoverse-N2 | 0.5344 → −48.7 (0.4762) | 1.0831 → +6.15 (1.2791) |
| ARM64 | standard-10000 | Neoverse-N2 → Neoverse-N2 | 0.3548 → −395 (0.3902) | 1.7431 → +2.52 (1.7902) |
| ARM64 | standard-bursts | Neoverse-N2 → Neoverse-N2 | 0.6400 → −16.3 (0.4955) | 1.0238 → +3.9 (1.0791) |
| ARM64 | pressure-standard-paced | Neoverse-N2 → Neoverse-V3 | 0.7948 → −855 (0.7773) | 1.0050 → −0.000220 (0.9943) |
| ARM64 | pressure-enhanced-paced | Neoverse-N2 → Neoverse-V3 | 0.6276 → −854 (0.6337) | 0.9994 → −0.000030 (0.9992) |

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
| x64 | chat-json | 0.9286 → +19.5 (1.0687) | 1.1101 → −0.485 (0.9061) | 1.0721 → −1.01 (0.9227) | 1.0879 → −1.7 (0.9107) | 1.0004 → −0.704 (0.9775) |
| x64 | responses-json | 0.9668 → +31.2 (1.1052) | 1.0211 → −0.818 (0.8534) | 0.9974 → −1.61 (0.8714) | 1.0110 → −2.82 (0.8598) | 1.0315 → +2.11 (1.0690) |
| x64 | responses-sse | 0.9740 → +9.55 (1.0825) | 1.0916 → −1.08 (0.8692) | 1.0212 → −2.79 (0.9176) | 1.0495 → −3.33 (0.9174) | 1.0149 → −1.05 (0.9787) |
| x64 | standard-tools | 0.9823 → +8.63 (1.0729) | 1.0439 → −1.5 (0.8340) | 1.0204 → −2.31 (0.9299) | 1.0002 → −2.6 (0.9340) | 1.0624 → −1.64 (0.9752) |
| x64 | enhanced-tools | 0.9665 → +5.16 (1.0438) | 0.9424 → −2.23 (0.7663) | 1.0261 → −1.24 (0.9622) | 1.0033 → −2.96 (0.9268) | 1.0367 → −2.18 (0.9579) |
| ARM64 | chat-json | 0.8903 → +12.5 (1.0714) | 1.1221 → −0.458 (0.9521) | 1.1294 → −1.14 (0.9466) | 1.0508 → −1.54 (0.9493) | 1.1360 → +1.59 (1.0380) |
| ARM64 | responses-json | 0.8930 → +10 (1.0552) | 1.0827 → −0.858 (0.9116) | 1.1281 → −1.32 (0.9367) | 1.0360 → −0.656 (0.9740) | 1.1015 → +1.87 (1.0467) |
| ARM64 | responses-sse | 0.9603 → +2.29 (1.0227) | 1.0686 → −0.805 (0.9346) | 1.0408 → −0.937 (0.9758) | 1.0166 → −0.801 (0.9828) | 1.1019 → +2.07 (1.0362) |
| ARM64 | standard-tools | 0.9739 → +1.98 (1.0197) | 0.8836 → −0.678 (0.9462) | 1.0434 → −0.747 (0.9808) | 0.9654 → −1.35 (0.9702) | 0.9638 → +2.07 (1.0345) |
| ARM64 | enhanced-tools | 0.9515 → +1.31 (1.0132) | 1.0888 → −1.03 (0.9192) | 1.0528 → −0.473 (0.9880) | 1.0474 → −1.66 (0.9642) | 1.0098 → +1.69 (1.0289) |

On both targets all seven expanded cases met the throughput and CPU
limits. This includes ARM64 Responses JSON, previously down 10.7% in
rate and up 8.3% in CPU. Check tail latency separately. x64 Responses
JSON p99 and ARM64 standard short p99 exceeded their paired allowances
by 0.35% and 0.20%, respectively.

Order matters. Chat ran first after 100 warmups, then in positions
7, 6, 5 and 4 in successive fresh processes. In first position its rate
ratio was 1.223 on x64 and 1.273 on ARM64. In the other positions it
ranged from 0.960 to 1.091 and 0.968 to 1.080, respectively. The index
keeps per-position traffic, CPU and first and last quarter timings for
both trials. One observation per position cannot separate earlier
traffic, elapsed time and runtime optimization.

## Admin and pricing

The short authenticated Admin read met its measurable limits on both
targets. Cells give the paired difference and ratio against corrected
.NET 10. Keep earlier, longer comparisons tied to their original builds.

| Target | Reads/s | CPU | Peak | Readiness |
| --- | ---: | ---: | ---: | ---: |
| x64 | +242 (1.2082) | −0.524 (0.7522) | −1.44 (0.9940) | +220 (1.0739) |
| ARM64 | +513 (1.1875) | −0.227 (0.7662) | −3.09 (0.9870) | +101 (1.0711) |

Pricing p50 differences are in µs. All six medians increased. The largest
absolute increase was 244 µs for an x64 Redis hit. Check cache latency
under the intended load. The isolated probe checks ownership and cache
behavior and has no independent timing control.

| Target | Cold fill | Local hit | Redis hit |
| --- | ---: | ---: | ---: |
| x64 | +114 (1.1363) | +12 (1.4563) | +244 (1.5132) |
| ARM64 | +193 (1.4453) | +10.1 (1.6012) | +113 (1.3549) |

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

The [legacy ARM64 request](https://github.com/nickna/Conduit/actions/runs/47538596558/job/145731522687)
again reached the deadline. It had read 7,519,311 bytes and 6,164 content
chunks without a usage event. Preserve the incomplete request. The other
five requests finished. One observation per build cannot estimate the
probability of a stall.

| Target | Legacy | Corrected | Experiment |
| --- | ---: | ---: | ---: |
| x64 | 2.74 | 2.82 | 2.20 |
| ARM64 | deadline | 1.21 | 1.11 |

## Remaining signals

Check short Chat p95 and large audio latency on x64. Each process had
100 measured requests for short Chat and ten for four-client 8 MiB
audio. Both saw some faster pairs and some slower pairs. The expanded
Chat case uses a different traffic history. Its result cannot clear
the short case. On ARM64, CPU rose in all five single-client 1 MiB audio
pairs. Repeat that case alongside fast standard delivery with identical
references. Retain the two expanded p99 observations even where the
controlled study cannot decide a tail metric.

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
| x64 | chat-json | p95 +14.3 (1.4478) |
| x64 | audio-8MiB-c4 | p50 +31.2 (1.1910) |
| x64 | core responses-json | p99 +2.11 (1.0690) |
| ARM64 | audio-1MiB-c1 | CPU +3.73 (1.1002) |
| ARM64 | core standard-short | p99 +3.27 (1.0521) |
| ARM64 | pressure-standard-fast | rate −0.217 (0.8953), p50 +23.5 (1.1268) |

</details>

## Verification

The [index](dotnet11-provider-matrix.json) records the jobs and archive
digests, per-case outcomes, allocations where available, accounting and
published configuration checks. We verified each ZIP digest, source
archive and bound file. Replaying the archived summaries and financial
checks matched after normalizing local paths and platform metadata. The
8 KiB cases use request validation only. Keep the raw archives beyond CI
retention. See the [analysis procedure](../../scripts/qualification/README-analysis.md)
and [Admin protocol](../../scripts/qualification/AdminCache/README.txt).
