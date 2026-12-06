# Mixed requests after narrowing the metrics subscription

**All seven rates and CPU comparisons met their limits on both targets.**
Four p99 measures lack reliable controls. Every other measure is within
its limit. These results cover the expanded mixed catalog. The broader
matrix still shows higher CPU use for long streams and slow readers.

The [mixed traffic run](https://github.com/nickna/Conduit/actions/runs/47553759262)
tests the managed Linux [Gateway candidate](https://github.com/nickna/Conduit/commit/e6f0ba205750b620195840225b13a104eae9316a)
with the combined provider read and the default tier promotion and
dynamic PGO settings. Prometheus now excludes the async profiler event
source from its event counter subscription.
The reference is [Responses-corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097).
SDK and runtime versions are 11.0.100 / 11.0.0 and 10.0.404 / 10.0.15.
Other changes between the two builds include the EF spend projection.
This comparison cannot isolate a single cause.

See the [broader matrix](dotnet11-scrape-matrix.md),
[previous provider study](dotnet11-provider-mixed.md),
[earlier mixed comparisons](dotnet11-tiered-pgo-mixed.md)
and [release decision](managed-release.md). No exception is granted here.

## Primary result

The [protocol](../../scripts/qualification/README.md) selects validated
Chat JSON requests/s. Each host runs two byte-identical copies of the
reference, called fixed and copy. Only the comparison hosts also run the
candidate. Each ratio below is the median of six paired ratios on that host.
Both reference directions must be at most 1.05 on each host. The candidate
must reach at least 0.95 against each copy on both comparison hosts.

| Target | Host job | CPU model | Copy / fixed | Fixed / copy | Candidate / fixed | Candidate / copy |
| --- | --- | --- | ---: | ---: | ---: | ---: |
| x64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47553759262/job/145779094824) | Intel(R) Xeon(R) 6975P-C | 0.9923 | 1.0078 | — | — |
| x64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47553759262/job/145779095045) | AMD EPYC 7763 64-Core Processor | 0.9984 | 1.0016 | — | — |
| x64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47553759262/job/145786158666) | AMD EPYC 9V74 80-Core Processor | 1.0184 | 0.9819 | 1.1488 | 1.1360 |
| x64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47553759262/job/145786158653) | Intel(R) Xeon(R) 6975P-C | 0.9996 | 1.0005 | 1.1619 | 1.1504 |
| ARM64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47553759262/job/145779095068) | Neoverse-N2 | 0.9818 | 1.0186 | — | — |
| ARM64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47553759262/job/145779095019) | Neoverse-V3 | 1.0037 | 0.9965 | — | — |
| ARM64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47553759262/job/145786098347) | Neoverse-N2 | 0.9996 | 1.0004 | 1.1239 | 1.1245 |
| ARM64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47553759262/job/145786098382) | Neoverse-V3 | 1.0130 | 0.9872 | 1.1054 | 1.1255 |

Chat gained 32.8–40.2 requests/s on x64 and 20.0–37.4 on ARM64.
CPU per request fell by 1.05–1.51 ms and 0.588–1.83 ms respectively.
All four hosts on each architecture passed the primary copy checks.

## Comparison with dynamic PGO disabled

The preceding `aa77c9b3d` trial disabled dynamic PGO. Both trials use the
combined provider read and the same .NET 10 reference. The current build
also adds a contract type forwarder and the event source filter. The
candidate publications contain no explicit `System.Runtime.TieredPGO`
or `System.Runtime.TieredCompilation.CallCountThreshold` setting.

The harness requests Gateway metrics after warmup before opening each
measurement window, then again after the case. All 336 candidate scrapes
reported five connected event sources, matching the reference copies.
The previous candidate reported six. All responses retained memory and
processor count samples. Periodic CPU, heap and HTTP counters appeared
in 158 of 168 candidate responses after measurement. The index records
counts and digests. The source count alone cannot identify the omitted
source or establish metric completeness.

Each cell below spans candidate/reference medians across the available
comparisons within one trial. Read the decision alongside the range.
The hosts and settings differ, so the ratios cannot isolate the effect
of the filter alone.

| Target | Case | Metric | Previous | Filter and defaults |
| --- | --- | --- | --- | --- |
| x64 | chat-json | Rate | 1.0841 to 1.0986, within | 1.1360 to 1.1619, within |
| x64 | chat-json | CPU | 0.9117 to 0.9585, within | 0.7837 to 0.8430, within |
| x64 | standard-short | Rate | 1.0255 to 1.0415, within | 1.0508 to 1.0777, within |
| x64 | standard-short | CPU | 0.8819 to 0.9395, within | 0.7394 to 0.8862, within |
| x64 | enhanced-short | Rate | 1.0480 to 1.0630, within | 1.0439 to 1.0745, within |
| x64 | enhanced-short | CPU | 0.8433 to 0.8712, within | 0.7510 to 0.8536, within |
| x64 | standard-tools | Rate | 1.0111 to 1.0410, within | 1.0327 to 1.0633, within |
| x64 | standard-tools | CPU | 0.8936 to 0.9809, within | 0.7471 to 0.9095, within |
| x64 | enhanced-tools | Rate | 1.0224 to 1.0492, within | 1.0591 to 1.0758, within |
| x64 | enhanced-tools | CPU | 0.9163 to 0.9467, within | 0.7645 to 0.8848, within |
| x64 | responses-json | Rate | 1.1312 to 1.1844, within | 1.1303 to 1.1542, within |
| x64 | responses-json | CPU | 0.8226 to 0.8591, within | 0.7684 to 0.8483, within |
| x64 | responses-sse | Rate | 1.0082 to 1.0540, within | 1.0620 to 1.0894, within |
| x64 | responses-sse | CPU | 0.9820 to 1.0071, within | 0.7150 to 0.8843, within |
| ARM64 | chat-json | Rate | 1.0320 to 1.1793, within | 1.1054 to 1.1255, within |
| ARM64 | chat-json | CPU | 0.8136 to 0.9851, within | 0.8224 to 0.8745, within |
| ARM64 | standard-short | Rate | 0.9971 to 1.0896, within | 1.0254 to 1.0560, within |
| ARM64 | standard-short | CPU | 0.8624 to 1.0502, mixed | 0.8208 to 0.9804, within |
| ARM64 | enhanced-short | Rate | 1.0245 to 1.0623, within | 1.0226 to 1.0721, within |
| ARM64 | enhanced-short | CPU | 0.8629 to 1.0022, within | 0.8320 to 0.9243, within |
| ARM64 | standard-tools | Rate | 1.0048 to 1.0758, within | 1.0145 to 1.0605, within |
| ARM64 | standard-tools | CPU | 0.8683 to 1.0801, control failed | 0.8175 to 0.9592, within |
| ARM64 | enhanced-tools | Rate | 1.0035 to 1.0715, within | 1.0251 to 1.0628, within |
| ARM64 | enhanced-tools | CPU | 0.8634 to 1.1230, mixed | 0.8046 to 0.9342, within |
| ARM64 | responses-json | Rate | 1.0437 to 1.1614, within | 1.1172 to 1.1588, within |
| ARM64 | responses-json | CPU | 0.8379 to 0.9480, within | 0.8166 to 0.8721, within |
| ARM64 | responses-sse | Rate | 1.0099 to 1.0964, within | 1.0504 to 1.0742, within |
| ARM64 | responses-sse | CPU | 0.8707 to 1.0842, mixed | 0.8249 to 0.9942, within |

## Why process history matters

Each fresh Gateway serves seven cases before exit. Four clients issue
100 warmups and 1,000 measured requests per case. The first case advances
one place in catalog order per repetition. This preserves the five orders
in the earlier matrix and adds a sixth. Each arm appears equally often in
each process launch slot. All comparisons retain every repetition.

Chat JSON appears in positions 1, 7, 6, 5, 4 and 3. The process has served
100 requests before measurement at position 1, 2,300 at position 3 and
3,400–6,700 at positions 4–7. The table describes these positions.
Only the full set of six rotations has a decision rule. Higher CPU
means more process CPU per validated request.

| Target | Host | Copy | Rate 1 | Rate 3 | Rate 4–7 | CPU 1 | CPU 3 | CPU 4–7 |
| --- | ---: | --- | ---: | ---: | --- | ---: | ---: | --- |
| x64 | 1 | fixed | 1.1170 | 1.1082 | 1.1476 to 1.1831 | 0.8439 | 0.8678 | 0.7215 to 0.7906 |
| x64 | 1 | copy | 1.0913 | 1.1419 | 1.1228 to 1.1607 | 0.8411 | 0.8316 | 0.7374 to 0.8006 |
| x64 | 2 | fixed | 1.1642 | 1.0950 | 1.1364 to 1.2374 | 0.8249 | 0.9335 | 0.7913 to 0.8661 |
| x64 | 2 | copy | 1.1831 | 1.1017 | 1.1306 to 1.2168 | 0.8174 | 0.8868 | 0.7771 to 0.8801 |
| ARM64 | 1 | fixed | 1.1213 | 1.0590 | 1.0701 to 1.1827 | 0.8490 | 0.9762 | 0.7743 to 0.8870 |
| ARM64 | 1 | copy | 1.1137 | 1.0999 | 1.0585 to 1.1899 | 0.8470 | 0.9776 | 0.7841 to 0.8807 |
| ARM64 | 2 | fixed | 1.0882 | 1.0672 | 1.0828 to 1.1644 | 0.8969 | 0.9680 | 0.8391 to 0.8774 |
| ARM64 | 2 | copy | 1.1402 | 1.0526 | 1.0690 to 1.1681 | 0.8749 | 0.9666 | 0.8533 to 0.8759 |

Chat was faster and used less CPU than both copies in every observed
position. On V3 the later tool and Responses SSE positions also used
less CPU, a change from the previous provider study. Only one comparison
host used V3 here. The studies differ in runtime configuration as well
as their metrics subscription.

For tools and Responses SSE, split observed ratios by process position.
Each cell spans two medians on a single host, one against each copy.
The earlier group has at most 2,300 preceding requests, the later group
at least 3,400. Keep these subsets descriptive. They have no separate
control or decision rule.

| Target | Host | Case | CPU 1–3 | CPU 4–7 | Rate 1–3 | Rate 4–7 |
| --- | ---: | --- | --- | --- | --- | --- |
| x64 | 1 | standard-tools | 0.8956 to 0.9112 | 0.6864 to 0.7049 | 1.0179 to 1.0280 | 1.0373 to 1.0894 |
| x64 | 1 | enhanced-tools | 0.8520 to 0.8773 | 0.7145 to 0.7269 | 1.0142 to 1.0348 | 1.0943 to 1.0962 |
| x64 | 1 | responses-sse | 0.8734 to 0.8813 | 0.7035 to 0.7112 | 1.0551 to 1.0793 | 1.0728 to 1.0749 |
| x64 | 2 | standard-tools | 0.9816 to 1.0007 | 0.8577 to 0.8747 | 1.0191 to 1.0471 | 1.0651 to 1.0734 |
| x64 | 2 | enhanced-tools | 0.9114 to 0.9375 | 0.8658 to 0.8822 | 1.0295 to 1.0768 | 1.0747 to 1.0796 |
| x64 | 2 | responses-sse | 0.9878 to 1.0151 | 0.8505 to 0.8515 | 1.0168 to 1.0602 | 1.0728 to 1.0894 |
| ARM64 | 1 | standard-tools | 0.8710 to 0.8906 | 0.7876 to 0.8065 | 1.0386 to 1.0640 | 1.0519 to 1.0931 |
| ARM64 | 1 | enhanced-tools | 0.8456 to 0.8668 | 0.7899 to 0.8025 | 1.0582 to 1.0619 | 1.0521 to 1.0637 |
| ARM64 | 1 | responses-sse | 0.9086 to 0.9432 | 0.8094 to 0.8143 | 1.0282 to 1.0508 | 1.0723 to 1.0751 |
| ARM64 | 2 | standard-tools | 0.9250 to 0.9327 | 0.9657 to 0.9861 | 1.0107 to 1.0190 | 1.0119 to 1.0183 |
| ARM64 | 2 | enhanced-tools | 0.9483 to 0.9817 | 0.9245 to 0.9253 | 1.0192 to 1.0331 | 1.0289 to 1.0415 |
| ARM64 | 2 | responses-sse | 1.0091 to 1.0315 | 0.9394 to 0.9489 | 1.0373 to 1.0606 | 1.0514 to 1.0842 |

Order, prior traffic and elapsed time change together. One first-position
observation per arm on each host cannot establish a cold-start distribution.
CPU covers the complete measured server window, including client startup,
observation and background activity. The index also records durations and
descriptive timing for the first and last 250 requests sorted by start time.
It cannot split server CPU within a case.

## Decisions by metric

Each target has 42 case metrics and one process readiness metric. Check
the 1.05 two-way copy limit separately for each metric. A failed control
leaves that metric undecided even when all candidate results point in one
direction. With valid controls, four in bounds means **Within**, four outside
means **Miss**, and any split is **Mixed**. A missing comparison leaves the
decision open. Controls and CPU models from one job cannot qualify another.

| Target | Within | Miss | Mixed | Control failed | No comparison |
| --- | ---: | ---: | ---: | ---: | ---: |
| x64 | 40 | 0 | 0 | 3 | 0 |
| ARM64 | 42 | 0 | 0 | 1 | 0 |

The undecided measures are Chat and standard short p99 on x64 and
Responses JSON p99 on both targets. Responses JSON p99 rose by as much
as 2.78 ms on x64 and 2.60 ms on ARM64. Other pairings improved. Keep
the failed controls, including for Chat and standard short where all
candidate ratios were below one. More rotations can check whether
the reference copies agree over a longer window.

Rate must reach 0.95 of reference. CPU must stay within 1.05 and sampled
peak working set within 1.10. Allow the larger of 5% or 2 ms for completion
percentiles and 10% or 50 ms for readiness. For these timing checks divide
by the allowed value within each pair before taking the median. Bounds use
unrounded values.

The tables show the largest control ratio, then ranges of candidate ratios
and signed differences across both copies and comparison hosts. Differences
are paired medians in requests/s, CPU ms per validated request, MiB for peak
and ms for completion or readiness. Treat values with invalid controls as
descriptive. First content remains descriptive. These runs cannot qualify
managed allocation.

<details>
<summary>x64 measurements</summary>

| Case | Metric | Max control | Candidate ratio | Difference | Decision |
| --- | --- | ---: | --- | --- | --- |
| chat-json | Rate | 1.0184 | 1.1360 to 1.1619 | +32.8 to +40.2 | Within |
| chat-json | CPU | 1.0211 | 0.7837 to 0.8430 | -1.51 to -1.05 | Within |
| chat-json | Peak | 1.0281 | 1.0102 to 1.0402 | +3.57 to +13.6 | Within |
| chat-json | p50 | 1.0061 | 0.8581 to 0.8740 | -2.17 to -1.91 | Within |
| chat-json | p95 | 1.0424 | 0.8710 to 0.9162 | -3.38 to -1.81 | Within |
| chat-json | p99 | 1.0744 | 0.8784 to 0.9565 | -4.51 to -1.62 | Control failed |
| standard-short | Rate | 1.0110 | 1.0508 to 1.0777 | +5.4 to +8.31 | Within |
| standard-short | CPU | 1.0104 | 0.7394 to 0.8862 | -3.29 to -1.06 | Within |
| standard-short | Peak | 1.0087 | 1.0198 to 1.0437 | +6.98 to +15.2 | Within |
| standard-short | p50 | 1.0078 | 0.9328 to 0.9502 | -2.43 to -1.64 | Within |
| standard-short | p95 | 1.0050 | 0.9233 to 0.9695 | -2.95 to -1.35 | Within |
| standard-short | p99 | 1.0577 | 0.9449 to 0.9870 | -3.55 to -0.673 | Control failed |
| enhanced-short | Rate | 1.0245 | 1.0439 to 1.0745 | +4.65 to +7.78 | Within |
| enhanced-short | CPU | 1.0115 | 0.7510 to 0.8536 | -2.98 to -1.34 | Within |
| enhanced-short | Peak | 1.0212 | 1.0193 to 1.0333 | +6.88 to +11.9 | Within |
| enhanced-short | p50 | 1.0266 | 0.9306 to 0.9626 | -2.78 to -1.4 | Within |
| enhanced-short | p95 | 1.0322 | 0.9196 to 0.9683 | -3.64 to -1.39 | Within |
| enhanced-short | p99 | 1.0429 | 0.9228 to 0.9665 | -4.64 to -1.78 | Within |
| standard-tools | Rate | 1.0273 | 1.0327 to 1.0633 | +3.57 to +6.8 | Within |
| standard-tools | CPU | 1.0106 | 0.7471 to 0.9095 | -2.95 to -0.916 | Within |
| standard-tools | Peak | 1.0180 | 1.0105 to 1.0409 | +3.69 to +13.9 | Within |
| standard-tools | p50 | 1.0262 | 0.9446 to 0.9663 | -1.93 to -1.32 | Within |
| standard-tools | p95 | 1.0090 | 0.9221 to 0.9694 | -3.51 to -1.29 | Within |
| standard-tools | p99 | 1.0261 | 0.9493 to 1.0323 | -3.13 to +1.79 | Within |
| enhanced-tools | Rate | 1.0296 | 1.0591 to 1.0758 | +6.05 to +8.62 | Within |
| enhanced-tools | CPU | 1.0200 | 0.7645 to 0.8848 | -2.75 to -1.04 | Within |
| enhanced-tools | Peak | 1.0157 | 1.0149 to 1.0425 | +5.05 to +14.4 | Within |
| enhanced-tools | p50 | 1.0301 | 0.9293 to 0.9520 | -2.67 to -1.81 | Within |
| enhanced-tools | p95 | 1.0274 | 0.9180 to 0.9395 | -3.26 to -2.42 | Within |
| enhanced-tools | p99 | 1.0330 | 0.9102 to 0.9358 | -5.02 to -3.71 | Within |
| responses-json | Rate | 1.0115 | 1.1303 to 1.1542 | +29 to +33.8 | Within |
| responses-json | CPU | 1.0194 | 0.7684 to 0.8483 | -1.52 to -0.942 | Within |
| responses-json | Peak | 1.0279 | 1.0202 to 1.0554 | +6.64 to +19.3 | Within |
| responses-json | p50 | 1.0138 | 0.8557 to 0.8751 | -2.1 to -1.88 | Within |
| responses-json | p95 | 1.0409 | 0.8790 to 0.9674 | -3.02 to -1.14 | Within |
| responses-json | p99 | 1.0726 | 0.9413 to 1.0542 | -3.13 to +2.78 | Control failed |
| responses-sse | Rate | 1.0201 | 1.0620 to 1.0894 | +6.99 to +10.4 | Within |
| responses-sse | CPU | 1.0158 | 0.7150 to 0.8843 | -2.73 to -1.03 | Within |
| responses-sse | Peak | 1.0216 | 0.9887 to 1.0198 | -4.05 to +6.7 | Within |
| responses-sse | p50 | 1.0201 | 0.9210 to 0.9421 | -2.5 to -1.83 | Within |
| responses-sse | p95 | 1.0161 | 0.9058 to 0.9264 | -3.67 to -2.98 | Within |
| responses-sse | p99 | 1.0418 | 0.9358 to 0.9616 | -3.62 to -1.91 | Within |
| process | Ready | 1.0120 | 1.0262 to 1.0400 | +58.7 to +86.1 | Within |

</details>

<details>
<summary>ARM64 measurements</summary>

| Case | Metric | Max control | Candidate ratio | Difference | Decision |
| --- | --- | ---: | --- | --- | --- |
| chat-json | Rate | 1.0186 | 1.1054 to 1.1255 | +20 to +37.4 | Within |
| chat-json | CPU | 1.0105 | 0.8224 to 0.8745 | -1.83 to -0.588 | Within |
| chat-json | Peak | 1.0353 | 1.0000 to 1.0451 | +0.00977 to +15.3 | Within |
| chat-json | p50 | 1.0162 | 0.8800 to 0.8962 | -2.67 to -1.22 | Within |
| chat-json | p95 | 1.0351 | 0.8930 to 0.9275 | -3.41 to -1.17 | Within |
| chat-json | p99 | 1.0323 | 0.9350 to 1.0788 | -3.28 to +1.82 | Within |
| standard-short | Rate | 1.0278 | 1.0254 to 1.0560 | +3.04 to +5.57 | Within |
| standard-short | CPU | 1.0211 | 0.8208 to 0.9804 | -2.52 to -0.203 | Within |
| standard-short | Peak | 1.0143 | 0.9943 to 1.0065 | -2.03 to +2.39 | Within |
| standard-short | p50 | 1.0255 | 0.9482 to 0.9837 | -2.16 to -0.531 | Within |
| standard-short | p95 | 1.0203 | 0.9309 to 0.9564 | -3.08 to -1.59 | Within |
| standard-short | p99 | 1.0286 | 0.9560 to 0.9693 | -3.09 to -1.24 | Within |
| enhanced-short | Rate | 1.0236 | 1.0226 to 1.0721 | +2.97 to +6.48 | Within |
| enhanced-short | CPU | 1.0388 | 0.8320 to 0.9243 | -2.48 to -0.53 | Within |
| enhanced-short | Peak | 1.0251 | 1.0243 to 1.0387 | +8.82 to +14.3 | Within |
| enhanced-short | p50 | 1.0228 | 0.9323 to 0.9789 | -2.97 to -0.62 | Within |
| enhanced-short | p95 | 1.0313 | 0.9160 to 0.9785 | -4.01 to -0.747 | Within |
| enhanced-short | p99 | 1.0406 | 0.9246 to 0.9724 | -4.47 to -1.31 | Within |
| standard-tools | Rate | 1.0303 | 1.0145 to 1.0605 | +1.8 to +5.76 | Within |
| standard-tools | CPU | 1.0373 | 0.8175 to 0.9592 | -2.56 to -0.286 | Within |
| standard-tools | Peak | 1.0240 | 1.0243 to 1.0437 | +8.66 to +15.3 | Within |
| standard-tools | p50 | 1.0341 | 0.9432 to 0.9868 | -2.27 to -0.432 | Within |
| standard-tools | p95 | 1.0220 | 0.9457 to 0.9936 | -2.64 to -0.245 | Within |
| standard-tools | p99 | 1.0443 | 0.9534 to 0.9941 | -2.67 to -0.25 | Within |
| enhanced-tools | Rate | 1.0287 | 1.0251 to 1.0628 | +3.13 to +5.85 | Within |
| enhanced-tools | CPU | 1.0304 | 0.8046 to 0.9342 | -2.74 to -0.48 | Within |
| enhanced-tools | Peak | 1.0324 | 1.0188 to 1.0275 | +6.95 to +9.61 | Within |
| enhanced-tools | p50 | 1.0335 | 0.9442 to 0.9795 | -2.27 to -0.638 | Within |
| enhanced-tools | p95 | 1.0058 | 0.9344 to 0.9704 | -3.02 to -1.1 | Within |
| enhanced-tools | p99 | 1.0440 | 0.9424 to 0.9869 | -3.36 to -0.737 | Within |
| responses-json | Rate | 1.0310 | 1.1172 to 1.1588 | +24.5 to +46.9 | Within |
| responses-json | CPU | 1.0269 | 0.8166 to 0.8721 | -1.67 to -0.644 | Within |
| responses-json | Peak | 1.0295 | 1.0144 to 1.0335 | +5.32 to +12.1 | Within |
| responses-json | p50 | 1.0199 | 0.8707 to 0.8954 | -2.45 to -1.08 | Within |
| responses-json | p95 | 1.0392 | 0.8292 to 0.8993 | -3.33 to -1.94 | Within |
| responses-json | p99 | 1.0745 | 0.8995 to 1.0531 | -2.73 to +2.6 | Control failed |
| responses-sse | Rate | 1.0186 | 1.0504 to 1.0742 | +5.92 to +9.59 | Within |
| responses-sse | CPU | 1.0199 | 0.8249 to 0.9942 | -2.16 to +0.00922 | Within |
| responses-sse | Peak | 1.0360 | 1.0236 to 1.0457 | +8.59 to +15.9 | Within |
| responses-sse | p50 | 1.0163 | 0.9321 to 0.9534 | -2.6 to -1.38 | Within |
| responses-sse | p95 | 1.0401 | 0.8899 to 0.9562 | -3.91 to -1.91 | Within |
| responses-sse | p99 | 1.0383 | 0.8825 to 1.0006 | -5.2 to +0.0333 | Within |
| process | Ready | 1.0034 | 1.0375 to 1.0692 | +82.4 to +113 | Within |

</details>

## Correctness and replay

All eight jobs validated every request and fully reconciled their stores.
Counting reference copies separately gives 20 arms of 46,200 requests
including warmups. Expected recorded cost, logs and ledger debit agreed
at 3.46500000 per arm. The total was 69.30000000 across 924,000 calls.
There were no remaining holds, known indeterminate costs or missing known
charges. The mixed cases do not test cancellation accounting.

The [index](dotnet11-scrape-mixed.json) preserves every block,
including invalid controls, job and archive links, SHA-256 digests, process
order, per-run values and paired decisions. We checked archive digests,
source and published file bindings and runtime configuration. Replay
reproduced summaries, reconciliation and the recorded decisions. We
also checked process identity, the chronological sequence of warmups
and measurements, request counts, percentiles, rates and server CPU
from the individual windows.

For offline replay keep the original ZIPs and the LF files from
[harness `e6f0ba205`](https://github.com/nickna/Conduit/commit/e6f0ba205750b620195840225b13a104eae9316a).
From that checkout run the following with the saved index and one archive.

```sh
python scripts/qualification/replay_stream.py --index /path/to/dotnet11-scrape-mixed.json BLOCK.zip
```
