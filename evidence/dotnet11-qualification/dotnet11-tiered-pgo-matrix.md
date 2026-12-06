# Gateway Release with dynamic PGO disabled

**Slow streams used less CPU on both targets. Short JSON requests lost
throughput after the process had handled other traffic.** Expanded Chat
JSON missed the 0.95 rate floor on both targets. Expanded Responses JSON
also missed on ARM64. Investigate the cost after warmup before adopting
this setting. The broad matrix cannot establish a release exception.

The [experiment](https://github.com/nickna/Conduit/actions/runs/47531862790)
uses `a846e7697` on native Linux x64 and ARM64. Its only change from
`fc631bb16` sets `TieredPGO=false` by default for managed Release builds
of [Gateway](../../Services/ConduitLLM.Gateway/ConduitLLM.Gateway.csproj).
It preserves explicit project overrides. Tiered compilation remains enabled
by default. See the [release decision](managed-release.md) for image
identities. This run grants no exception or production approval.

## What was published

We inspected the published runtime configuration files in all eight
artifacts against the [previous matrix](dotnet11-billing-trial.md) at
`bd5ae502a`. Of 92 files, only the six experimental Gateway configurations
changed. Each added the Boolean `System.Runtime.TieredPGO=false` under
`runtimeOptions.configProperties`. The corresponding reference and legacy
files remained byte-identical. So did all Admin, migrator and harness
runtime configurations.

Across the eight comparisons, 228 published DLL pairs differed in file
hash. For each pair we read the method bodies directly from the executable
files. The sorted body hashes matched, including duplicate counts.
An additional order-sensitive check of declarations and bodies differed
for eight pairs, including unchanged control builds. These checks leave
metadata differences unresolved and cannot establish binary equivalence.

The archives establish the published setting. The run recorded GC overrides
but did not collect a complete inventory of JIT environment overrides or
method-level profiles. Assembly hashes can differ between source revisions.
These are host publications and do not attest to any particular image.

## What the numbers compare

Both matrices use Responses-corrected .NET 10 (`911d7b6bb`, SDK 10.0.404,
runtime 10.0.15) as reference. Each matrix tests one .NET 11 build (SDK
11.0.100, runtime 11.0.0) with synthetic loopback clients. The two builds
share product sources apart from the Gateway project setting. The previous
matrix ran on separate hosts. Neither matrix includes an independent pair
of identical references. Changes between them cannot isolate the effect
of dynamic PGO or settle the earlier controlled findings.

Each ratio is the median of five candidate/reference pairs on the same
host. Each difference is the median of five corresponding differences.
In the next two tables, each metric cell shows **previous ratio → experimental
difference (experimental ratio)**. Rate is validated requests/s, CPU is
process ms per validated request, peak is sampled working set in MiB and
times are ms. Keep architectures, CPUs and workload windows separate.

## Streaming and slow readers

In the two-client slow case, CPU per validated request fell by 168 ms
on x64 and 180 ms on ARM64 relative to the corrected reference. Rate
remained within its limit. Both targets also used less CPU in the short
10,000-chunk test. Retest sustained traffic separately.

The ARM64 standard paced pressure test used 1,323 ms less CPU per stream
than corrected .NET 10. All five paired ratios were between 0.716 and
0.877. On x64 the decrease was 1,640 ms, with ratios from 0.689 to 0.816.
Enhanced paced peak rose 23.6 MiB on ARM64 (1.0718) and 28.6 MiB on x64
(1.0930). One x64 pair reached 1.110. Both medians met the limit.
Check concurrency before inferring memory headroom from a single transfer.

| Target | Case | Previous → current CPU model | CPU | Rate |
| --- | --- | --- | --- | --- |
| x64 | standard-slow | EPYC 7763 → Xeon 6975P-C | 1.5525 → −168 (0.4798) | 1.0286 → −0.018 (0.9653) |
| x64 | standard-1000 | EPYC 7763 → Xeon 6975P-C | 0.8918 → −40.9 (0.5146) | 1.0075 → +13.7 (1.5559) |
| x64 | standard-10000 | EPYC 7763 → Xeon 6975P-C | 1.1093 → −417 (0.4004) | 0.8508 → +2.8 (1.8218) |
| x64 | standard-bursts | EPYC 7763 → Xeon 6975P-C | 0.9813 → −11.9 (0.6437) | 0.9630 → +2 (1.0367) |
| x64 | pressure-standard-paced | EPYC 9V74 → EPYC 7763 | 1.0000 → −1,640 (0.7467) | 0.9795 → +0.000289 (1.0078) |
| x64 | pressure-enhanced-paced | EPYC 9V74 → EPYC 7763 | 0.6696 → −2,756 (0.5173) | 1.0181 → +0.000384 (1.0105) |
| ARM64 | standard-slow | Neoverse-N2 → Neoverse-N2 | 1.2670 → −180 (0.5239) | 1.0002 → −0.0112 (0.9787) |
| ARM64 | standard-1000 | Neoverse-N2 → Neoverse-N2 | 0.9556 → −34.9 (0.5344) | 1.0138 → +2.25 (1.0831) |
| ARM64 | standard-10000 | Neoverse-N2 → Neoverse-N2 | 0.9816 → −461 (0.3548) | 1.0171 → +2.82 (1.7431) |
| ARM64 | standard-bursts | Neoverse-N2 → Neoverse-N2 | 1.0212 → −14.2 (0.6400) | 0.9618 → +1.21 (1.0238) |
| ARM64 | pressure-standard-paced | Neoverse-N2 → Neoverse-N2 | 1.0614 → −1,323 (0.7948) | 0.9972 → +0.000180 (1.0050) |
| ARM64 | pressure-enhanced-paced | Neoverse-N2 → Neoverse-N2 | 0.7802 → −1,485 (0.6276) | 0.9998 → −0.000023 (0.9994) |

The mixed catalog rotates cases within a process. The two-client slow case
has ten measured requests per process. The 10,000-chunk case has two. Each
paced pressure case uses one large transfer per process, with a requested
64 KiB receive buffer. See the [two-client controls](slow-pair.md) and
[longer streaming runs](dotnet11-projection-streaming.md) for different
windows on the earlier build.

## Expanded requests

Each process serves seven cases in rotating order, with 1,000 measured
requests per case. The table includes the earlier Responses and tool risks.

| Target | Case | Rate | CPU | p50 | p95 | p99 |
| --- | --- | --- | --- | --- | --- | --- |
| x64 | chat-json | 1.0375 → −19.7 (0.9286) | 0.8970 → +0.694 (1.1101) | 0.9551 → +0.984 (1.0721) | 1.0271 → +1.87 (1.0879) | 1.0167 → +0.0133 (1.0004) |
| x64 | responses-json | 1.0118 → −9.11 (0.9668) | 0.9242 → +0.14 (1.0211) | 0.9874 → −0.0354 (0.9974) | 0.9961 → +0.224 (1.0110) | 1.0620 → +1.1 (1.0315) |
| x64 | responses-sse | 1.0012 → −3.2 (0.9740) | 0.8314 → +0.838 (1.0916) | 0.9834 → +0.673 (1.0212) | 1.0330 → +1.82 (1.0495) | 0.9577 → +0.712 (1.0149) |
| x64 | standard-tools | 0.9911 → −2.13 (0.9823) | 0.9346 → +0.431 (1.0439) | 1.0185 → +0.654 (1.0204) | 1.0142 → +0.00898 (1.0002) | 0.9853 → +3.17 (1.0624) |
| x64 | enhanced-tools | 0.9947 → −4.07 (0.9665) | 0.9125 → −0.636 (0.9424) | 1.0077 → +0.84 (1.0261) | 1.0126 → +0.133 (1.0033) | 1.0381 → +1.82 (1.0367) |
| ARM64 | chat-json | 0.9832 → −20.3 (0.8903) | 0.9496 → +1.13 (1.1221) | 1.0132 → +2.66 (1.1294) | 0.9994 → +1.47 (1.0508) | 0.9998 → +5.59 (1.1360) |
| ARM64 | responses-json | 1.0043 → −20.5 (0.8930) | 0.9715 → +0.758 (1.0827) | 1.0077 → +2.52 (1.1281) | 0.9924 → +1 (1.0360) | 0.9641 → +3.92 (1.1015) |
| ARM64 | responses-sse | 1.0106 → −3.9 (0.9603) | 0.9398 → +0.877 (1.0686) | 0.9932 → +1.62 (1.0408) | 1.0266 → +0.778 (1.0166) | 0.9248 → +5.95 (1.1019) |
| ARM64 | standard-tools | 0.9791 → −2.42 (0.9739) | 0.9780 → −1.69 (0.8836) | 1.0127 → +1.79 (1.0434) | 1.0070 → −2.32 (0.9654) | 1.0130 → −2.32 (0.9638) |
| ARM64 | enhanced-tools | 0.9927 → −4.58 (0.9515) | 0.9334 → +1.2 (1.0888) | 0.9988 → +2.18 (1.0528) | 1.0212 → +2.26 (1.0474) | 1.0172 → +0.592 (1.0098) |

The ARM64 Responses JSON loss was 20.5 requests/s with an additional
0.758 CPU ms per request. On x64 Responses JSON stayed within the limits.
Standard tools met the measurable limits except for x64 p99 (+3.17 ms).

### Early and late requests

Four clients issue 100 warmups before each measured case. Within a pair,
the two processes serve cases in the same order. The reference runs first
in repetitions 1, 3 and 5. Position one has 100 prior requests and position
seven has 6,700. Case order, earlier traffic and elapsed time vary together.

- Chat JSON ran in positions 1, 7, 6, 5 and 4. When first, its rate ratios
  were 1.140 on x64 and 1.241 on ARM64. All four later positions missed
  rate on both targets. Their CPU ratios ranged from 1.051 to 1.122 on
  x64 and 1.094 to 1.183 on ARM64.
- ARM64 Responses JSON ran in positions 6 through 2. Its rate met the
  floor in positions 2 and 5. In position 6 the ratio fell to 0.831 and
  CPU reached 1.209. ARM64 enhanced tool CPU also rose above its limit
  in positions 3 through 5 after meeting it in positions 1 and 2.
- As a diagnostic, sort each batch by request start. Compare throughput
  over the first 250 and last 250 requests separately. On ARM64, median
  paired ratios shifted from 0.907 to 0.850 for Chat JSON and from 0.957
  to 0.866 for Responses JSON. On x64, Chat JSON shifted from 0.926 to
  1.013. The index records durations and both subsets. CPU was measured
  only over whole cases. These short windows cannot establish steady
  performance or attribute the shift to compilation.

Repeat with independent copies of the reference, separating a fresh
process from one that has already served several thousand requests.

## Admin and pricing

The short Admin jobs used the unchanged read path and met all measurable
limits. Differences and ratios
below compare the experimental checkout to its .NET 10 reference.

| Target | Reads/s | CPU | Peak | Readiness |
| --- | ---: | ---: | ---: | ---: |
| x64 | +469 (1.2655) | −0.329 (0.7673) | +0.484 (1.0020) | +25.1 (1.0135) |
| ARM64 | +208 (1.1731) | −0.619 (0.7137) | −6.57 (0.9732) | +216 (1.0786) |

Pricing p50 differences are in µs. The isolated probe checks ownership
and cache behavior. Gateway’s project setting does not apply to that probe.

| Target | Cold fill | Local hit | Redis hit |
| --- | ---: | ---: | ---: |
| x64 | +173 (1.3200) | +5.4 (1.1662) | +180 (1.4319) |
| ARM64 | +282 (1.3905) | +15.7 (1.6520) | +324 (1.6911) |

## Accounting and diagnostics

Accounting and validated counts matched the previous matrix. Each main
job recorded 44,110 client observations per corrected or experimental
build, including warmups. Expected recorded cost, logs and ledger debit
agreed at 3.76443750. Known persisted spend drained. **Full reconciliation
remains false.** Each build retained 2.2768000 in holds and 0.004125 of
known indeterminate cost, with 55 cancellations before usage and 55 after.
The historical control reproduced five Responses failures and the missing
0.00037500 charge. Every 64 KiB arm reconciled 20 charges totaling
0.00150000.

The separate 8 KiB fast-reader diagnostic runs once per build and target.
Linux reported 16 KiB. Times below are seconds against the 120-second
deadline. The diagnostic omits spend drain and financial qualification.
Retain the [earlier deadline failures](dotnet11-phase2-native-pressure8-v2.json)
and the [later ARM64 legacy timeout](https://github.com/nickna/Conduit/actions/runs/47512676225/job/145651272340).

| Target | Legacy | Corrected | Experiment |
| --- | ---: | ---: | ---: |
| x64 | 1.77 | 1.75 | 1.29 |
| ARM64 | 2.41 | 2.42 | 2.33 |

## Remaining signals

Both targets flagged CPU for expanded Responses SSE. ARM64 also flagged
enhanced tool latency and CPU. On x64 the short standard stream exceeded
its expanded p95 allowance narrowly (median paired budget ratio 1.00003).
The earlier mixed four-client audio signals remain relevant. The 1 MiB
case added 3.16 ms to x64 p50 and lost 6.81 requests/s on ARM64.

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
| x64 | enhanced-short | p95 +7.86 (1.2022) |
| x64 | enhanced-bursts | CPU +0.639 (1.0565) |
| x64 | audio-1MiB-c4 | p50 +3.16 (1.0947) |
| x64 | core chat-json | rate −19.7 (0.9286), CPU +0.694 (1.1101) |
| x64 | core standard-short | p95 +2 (1.0545), p99 +5.34 (1.1180), CPU +0.707 (1.0785) |
| x64 | core standard-tools | p99 +3.17 (1.0624) |
| x64 | core responses-sse | CPU +0.838 (1.0916) |
| ARM64 | chat-json | rate −15.1 (0.9060), p50 +2.44 (1.1031) |
| ARM64 | standard-short | p95 +5.24 (1.0858) |
| ARM64 | audio-1MiB-c4 | rate −6.81 (0.9101) |
| ARM64 | core chat-json | rate −20.3 (0.8903), p50 +2.66 (1.1294), p99 +5.59 (1.1360), CPU +1.13 (1.1221) |
| ARM64 | core standard-short | p99 +5.78 (1.1034) |
| ARM64 | core enhanced-tools | p50 +2.18 (1.0528), CPU +1.2 (1.0888) |
| ARM64 | core responses-json | rate −20.5 (0.8930), p50 +2.52 (1.1281), p99 +3.92 (1.1015), CPU +0.758 (1.0827) |
| ARM64 | core responses-sse | p99 +5.95 (1.1019), CPU +0.877 (1.0686) |

</details>

## Verification

The [index](dotnet11-tiered-pgo-matrix.json) records the jobs and archive
digests, per-case outcomes, allocations where available, accounting and
published configuration checks. We verified each ZIP digest, source
archive and bound file. Replaying the archived summaries and financial
checks matched after normalizing local paths and platform metadata. The
8 KiB cases use request validation only. Keep the raw archives beyond CI
retention. See the [analysis procedure](../../scripts/qualification/README-analysis.md)
and [Admin protocol](../../scripts/qualification/AdminCache/README.txt).
