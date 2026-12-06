# Twelve rotations with the narrower metrics subscription

**Chat JSON throughput cleared the limit on both targets.** Of 86
decisions, 84 were within the working limits. Two x64 p99 controls
left their comparisons open. All measured requests and charges reconciled.

The [mixed traffic run](https://github.com/nickna/Conduit/actions/runs/47556387214)
tests the managed Linux [Gateway candidate](https://github.com/nickna/Conduit/commit/e6f0ba205750b620195840225b13a104eae9316a)
with the combined provider and credential read, the default tiering
settings and a Prometheus filter excluding the async profiler event source.
The reference is [Responses-corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097).
SDK and runtime versions are 11.0.100 / 11.0.0 and 10.0.404 / 10.0.15.
Other changes between the two builds include the EF spend projection.
This comparison cannot isolate a single cause.

See the [broader matrix](dotnet11-scrape-matrix.md),
[previous mixed comparisons](dotnet11-scrape-mixed.md)
and [release decision](managed-release.md). No exception is granted here.

## Primary result

The [protocol](../../scripts/qualification/README.md) selects validated
Chat JSON requests/s. Each host runs two byte-identical copies of the
reference, called fixed and copy. Only the comparison hosts also run the
candidate. Each ratio below is the median of twelve paired ratios on that host.
Both reference directions must be at most 1.05 on each host. The candidate
must reach at least 0.95 against each copy on both comparison hosts.

| Target | Host job | CPU model | Copy / fixed | Fixed / copy | Candidate / fixed | Candidate / copy |
| --- | --- | --- | ---: | ---: | ---: | ---: |
| x64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47556387214/job/145804421006) | AMD EPYC 7763 64-Core Processor | 1.0010 | 0.9990 | — | — |
| x64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47556387214/job/145804420762) | AMD EPYC 7763 64-Core Processor | 1.0060 | 0.9941 | — | — |
| x64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47556387214/job/145825525244) | AMD EPYC 7763 64-Core Processor | 1.0192 | 0.9812 | 1.1716 | 1.1694 |
| x64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47556387214/job/145825525221) | AMD EPYC 9V74 80-Core Processor | 0.9878 | 1.0123 | 1.1634 | 1.1810 |
| ARM64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47556387214/job/145804421028) | Neoverse-V3 | 0.9810 | 1.0194 | — | — |
| ARM64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47556387214/job/145804421051) | Neoverse-V3 | 0.9967 | 1.0033 | — | — |
| ARM64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47556387214/job/145822383294) | Neoverse-N2 | 1.0005 | 0.9995 | 1.1509 | 1.1509 |
| ARM64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47556387214/job/145822383262) | Neoverse-N2 | 0.9976 | 1.0024 | 1.1273 | 1.1238 |

The four ratios span 1.1634–1.1810 on x64 and 1.1238–1.1509 on ARM64.
The ARM64 comparison hosts both used Neoverse-N2. The Neoverse-V3
hosts in this study ran only the identical references. The six-rotation
study included a candidate comparison on each ARM64 model.

## Comparison with six rotations

The [earlier study](dotnet11-scrape-mixed.md) used the same candidate,
reference and harness. Its copy controls disagreed on x64 Chat and
standard short p99 and on Responses JSON p99 on both targets. This follow-up
doubles the number of process launches per arm on each new host. The
two sets of measurements remain independent.

Each cell spans four candidate/reference medians. The table includes
all rates and CPU measurements plus any other metric that lacked a
clear result within limits in either study.

| Target | Case | Metric | Six rotations | Twelve rotations |
| --- | --- | --- | --- | --- |
| x64 | chat-json | Rate | 1.1360 to 1.1619, within | 1.1634 to 1.1810, within |
| x64 | chat-json | CPU | 0.7837 to 0.8430, within | 0.7595 to 0.7703, within |
| x64 | chat-json | p99 | 0.8784 to 0.9565, control failed | 0.8978 to 0.9471, within |
| x64 | standard-short | Rate | 1.0508 to 1.0777, within | 1.0344 to 1.0579, within |
| x64 | standard-short | CPU | 0.7394 to 0.8862, within | 0.7364 to 0.7595, within |
| x64 | standard-short | p99 | 0.9449 to 0.9870, control failed | 0.9337 to 0.9897, within |
| x64 | enhanced-short | Rate | 1.0439 to 1.0745, within | 1.0160 to 1.0621, within |
| x64 | enhanced-short | CPU | 0.7510 to 0.8536, within | 0.7549 to 0.7978, within |
| x64 | enhanced-short | p99 | 0.9228 to 0.9665, within | 0.9550 to 0.9859, control failed |
| x64 | standard-tools | Rate | 1.0327 to 1.0633, within | 1.0452 to 1.0778, within |
| x64 | standard-tools | CPU | 0.7471 to 0.9095, within | 0.7333 to 0.7781, within |
| x64 | enhanced-tools | Rate | 1.0591 to 1.0758, within | 1.0444 to 1.0700, within |
| x64 | enhanced-tools | CPU | 0.7645 to 0.8848, within | 0.7426 to 0.7701, within |
| x64 | responses-json | Rate | 1.1303 to 1.1542, within | 1.1258 to 1.1692, within |
| x64 | responses-json | CPU | 0.7684 to 0.8483, within | 0.7694 to 0.8012, within |
| x64 | responses-json | p99 | 0.9413 to 1.0542, control failed | 0.9460 to 1.0295, control failed |
| x64 | responses-sse | Rate | 1.0620 to 1.0894, within | 1.0699 to 1.0753, within |
| x64 | responses-sse | CPU | 0.7150 to 0.8843, within | 0.7238 to 0.7410, within |
| ARM64 | chat-json | Rate | 1.1054 to 1.1255, within | 1.1238 to 1.1509, within |
| ARM64 | chat-json | CPU | 0.8224 to 0.8745, within | 0.8082 to 0.8242, within |
| ARM64 | standard-short | Rate | 1.0254 to 1.0560, within | 1.0567 to 1.0666, within |
| ARM64 | standard-short | CPU | 0.8208 to 0.9804, within | 0.8011 to 0.8219, within |
| ARM64 | enhanced-short | Rate | 1.0226 to 1.0721, within | 1.0544 to 1.0657, within |
| ARM64 | enhanced-short | CPU | 0.8320 to 0.9243, within | 0.8154 to 0.8426, within |
| ARM64 | standard-tools | Rate | 1.0145 to 1.0605, within | 1.0580 to 1.0708, within |
| ARM64 | standard-tools | CPU | 0.8175 to 0.9592, within | 0.8328 to 0.8396, within |
| ARM64 | enhanced-tools | Rate | 1.0251 to 1.0628, within | 1.0568 to 1.0586, within |
| ARM64 | enhanced-tools | CPU | 0.8046 to 0.9342, within | 0.8072 to 0.8186, within |
| ARM64 | responses-json | Rate | 1.1172 to 1.1588, within | 1.1213 to 1.1638, within |
| ARM64 | responses-json | CPU | 0.8166 to 0.8721, within | 0.8116 to 0.8264, within |
| ARM64 | responses-json | p99 | 0.8995 to 1.0531, control failed | 0.9165 to 0.9701, within |
| ARM64 | responses-sse | Rate | 1.0504 to 1.0742, within | 1.0632 to 1.0713, within |
| ARM64 | responses-sse | CPU | 0.8249 to 0.9942, within | 0.8142 to 0.8228, within |

## Why process history matters

Each fresh Gateway serves seven cases before exit. Four clients issue
100 warmups and 1,000 measured requests per case. Each arm uses 12 fresh
Gateways per host. The first case advances one
place in catalog order through six rotations. The next six repeat these
case orders with the list of launch permutations reversed. Each arm
appears equally often in each launch slot within a cycle. All decisions
use the 12 pairs on each host together.

Chat JSON appears in positions 1, 7, 6, 5, 4 and 3. The process has served
100 requests before measurement at position 1, 2,300 at position 3 and
3,400–6,700 at positions 4–7. The table describes these positions.
Only the full set of 12 rotations has a decision rule. Higher CPU
means more process CPU per validated request.

| Target | Host | Copy | Cycle | Rate 1 | Rate 3 | Rate 4–7 | CPU 1 | CPU 3 | CPU 4–7 |
| --- | ---: | --- | ---: | ---: | ---: | --- | ---: | ---: | --- |
| x64 | 1 | fixed | 1 | 1.2017 | 1.0747 | 1.1402 to 1.2548 | 0.7752 | 0.8479 | 0.6938 to 0.7637 |
| x64 | 1 | fixed | 2 | 1.1219 | 1.1372 | 1.1523 to 1.1983 | 0.8283 | 0.8503 | 0.7089 to 0.7771 |
| x64 | 1 | copy | 1 | 1.1724 | 1.1226 | 1.1716 to 1.2141 | 0.7842 | 0.8254 | 0.7091 to 0.7720 |
| x64 | 1 | copy | 2 | 1.0944 | 1.1066 | 1.1196 to 1.2444 | 0.8455 | 0.8893 | 0.6992 to 0.7884 |
| x64 | 2 | fixed | 1 | 1.2012 | 1.1947 | 1.0889 to 1.2293 | 0.7559 | 0.7912 | 0.6758 to 0.8180 |
| x64 | 2 | fixed | 2 | 1.1783 | 1.0365 | 1.1125 to 1.2186 | 0.7758 | 0.9129 | 0.7443 to 0.7725 |
| x64 | 2 | copy | 1 | 1.1549 | 1.1766 | 1.1854 to 1.2121 | 0.8098 | 0.7865 | 0.6910 to 0.7778 |
| x64 | 2 | copy | 2 | 1.1365 | 1.0527 | 1.1225 to 1.3110 | 0.7896 | 0.8916 | 0.6611 to 0.7662 |
| ARM64 | 1 | fixed | 1 | 1.0629 | 1.0649 | 1.0901 to 1.1737 | 0.9084 | 0.9544 | 0.8006 to 0.8508 |
| ARM64 | 1 | fixed | 2 | 1.1593 | 1.0430 | 1.1722 to 1.2120 | 0.8189 | 1.0219 | 0.7477 to 0.8067 |
| ARM64 | 1 | copy | 1 | 1.0599 | 1.0094 | 1.1269 to 1.1679 | 0.9251 | 1.0858 | 0.7975 to 0.8258 |
| ARM64 | 1 | copy | 2 | 1.1872 | 1.0241 | 1.1477 to 1.2628 | 0.7940 | 0.9917 | 0.7183 to 0.8127 |
| ARM64 | 2 | fixed | 1 | 1.1292 | 1.0314 | 1.1184 to 1.1528 | 0.8556 | 1.0693 | 0.7972 to 0.8273 |
| ARM64 | 2 | fixed | 2 | 1.1063 | 1.0823 | 1.1231 to 1.1709 | 0.8410 | 0.9454 | 0.7735 to 0.8218 |
| ARM64 | 2 | copy | 1 | 1.1383 | 1.0643 | 1.1182 to 1.1563 | 0.8576 | 1.0214 | 0.7899 to 0.8468 |
| ARM64 | 2 | copy | 2 | 1.1206 | 1.0621 | 1.1035 to 1.1768 | 0.8286 | 1.0074 | 0.7766 to 0.8261 |

Chat rate improved in every listed pair. ARM64 CPU ratios reached
1.0858 at position 3, where rate gains were smallest. At positions
4–7 all ARM64 Chat pairs used less CPU (0.7183–0.8508). On x64 the
candidate used less CPU throughout. Both targets also show larger
CPU savings later in the process for the three streaming cases below.

Earlier provider trials raised questions about CPU on ARM64. For tools and
Responses SSE, split the observations by process position to see what
the full median combines. Each cell spans two descriptive medians, one
against each copy on that host. Positions 1–3 have at most 2,300 earlier
requests and positions 4–7 have at least 3,400. Each case visits six of
the seven positions twice. These subsets have no separate control or
decision rule.

| Target | Host | Case | CPU 1–3 | CPU 4–7 | Rate 1–3 | Rate 4–7 |
| --- | ---: | --- | --- | --- | --- | --- |
| x64 | 1 | standard-tools | 0.8451 to 0.8940 | 0.7138 to 0.7168 | 1.0264 to 1.0700 | 1.0757 to 1.0778 |
| x64 | 1 | enhanced-tools | 0.8780 to 0.8930 | 0.7093 to 0.7137 | 1.0492 to 1.0539 | 1.0870 to 1.0901 |
| x64 | 1 | responses-sse | 0.9116 to 0.9197 | 0.7059 to 0.7103 | 1.0353 to 1.0485 | 1.0876 to 1.0931 |
| x64 | 2 | standard-tools | 0.8511 to 0.8697 | 0.6996 to 0.7234 | 1.0393 to 1.0416 | 1.0485 to 1.0833 |
| x64 | 2 | enhanced-tools | 0.8565 to 0.8715 | 0.6910 to 0.7134 | 1.0317 to 1.0449 | 1.0568 to 1.0883 |
| x64 | 2 | responses-sse | 0.8937 to 0.8997 | 0.7111 to 0.7281 | 1.0570 to 1.0751 | 1.0699 to 1.0753 |
| ARM64 | 1 | standard-tools | 0.8594 to 0.8920 | 0.8058 to 0.8074 | 1.0454 to 1.0552 | 1.0784 to 1.0787 |
| ARM64 | 1 | enhanced-tools | 0.8770 to 0.8843 | 0.7845 to 0.8038 | 1.0481 to 1.0570 | 1.0568 to 1.0634 |
| ARM64 | 1 | responses-sse | 0.9305 to 0.9626 | 0.7868 to 0.8046 | 1.0282 to 1.0346 | 1.0671 to 1.0834 |
| ARM64 | 2 | standard-tools | 0.8642 to 0.8680 | 0.8091 to 0.8186 | 1.0495 to 1.0497 | 1.0740 to 1.0798 |
| ARM64 | 2 | enhanced-tools | 0.8552 to 0.8640 | 0.8026 to 0.8148 | 1.0536 to 1.0571 | 1.0569 to 1.0804 |
| ARM64 | 2 | responses-sse | 0.9466 to 0.9519 | 0.8005 to 0.8056 | 1.0222 to 1.0232 | 1.0727 to 1.0787 |

Order, prior traffic and elapsed time change together. Two first-position
observations per arm on each host cannot establish a cold-start distribution.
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
| x64 | 41 | 0 | 0 | 2 | 0 |
| ARM64 | 43 | 0 | 0 | 0 | 0 |

The earlier x64 Chat and standard short p99 checks and ARM64 Responses
JSON p99 now fall within limits with valid controls. The x64 Responses
JSON p99 control still failed (1.0797). The x64 enhanced short p99
control also failed this time (1.0600), even though its candidate
medians all improved. Doubling the rotations did not settle every tail.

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
| chat-json | Rate | 1.0192 | 1.1634 to 1.1810 | +30.3 to +40.5 | Within |
| chat-json | CPU | 1.0161 | 0.7595 to 0.7703 | -2.21 to -1.57 | Within |
| chat-json | Peak | 1.0374 | 1.0162 to 1.0469 | +5.59 to +15.9 | Within |
| chat-json | p50 | 1.0174 | 0.8405 to 0.8577 | -3.31 to -2.16 | Within |
| chat-json | p95 | 1.0402 | 0.8546 to 0.9043 | -3.77 to -3.02 | Within |
| chat-json | p99 | 1.0238 | 0.8978 to 0.9471 | -4.19 to -3.08 | Within |
| standard-short | Rate | 1.0121 | 1.0344 to 1.0579 | +3.17 to +5.63 | Within |
| standard-short | CPU | 1.0128 | 0.7364 to 0.7595 | -3.68 to -3.07 | Within |
| standard-short | Peak | 1.0269 | 1.0182 to 1.0485 | +6.08 to +16.9 | Within |
| standard-short | p50 | 1.0057 | 0.9478 to 0.9642 | -2.22 to -1.33 | Within |
| standard-short | p95 | 1.0087 | 0.9291 to 0.9576 | -3.46 to -1.99 | Within |
| standard-short | p99 | 1.0304 | 0.9337 to 0.9897 | -4.77 to -0.87 | Within |
| enhanced-short | Rate | 1.0085 | 1.0160 to 1.0621 | +1.71 to +5.72 | Within |
| enhanced-short | CPU | 1.0092 | 0.7549 to 0.7978 | -3.51 to -2.58 | Within |
| enhanced-short | Peak | 1.0118 | 1.0143 to 1.0211 | +5.1 to +7.32 | Within |
| enhanced-short | p50 | 1.0148 | 0.9412 to 0.9802 | -2.27 to -0.785 | Within |
| enhanced-short | p95 | 1.0171 | 0.9481 to 0.9975 | -3.19 to -0.14 | Within |
| enhanced-short | p99 | 1.0600 | 0.9550 to 0.9859 | -3.6 to -0.762 | Control failed |
| standard-tools | Rate | 1.0107 | 1.0452 to 1.0778 | +4.73 to +6.99 | Within |
| standard-tools | CPU | 1.0155 | 0.7333 to 0.7781 | -3.49 to -2.72 | Within |
| standard-tools | Peak | 1.0142 | 1.0154 to 1.0337 | +5.44 to +11.3 | Within |
| standard-tools | p50 | 1.0130 | 0.9330 to 0.9508 | -2.6 to -1.86 | Within |
| standard-tools | p95 | 1.0084 | 0.9436 to 0.9794 | -2.65 to -1.1 | Within |
| standard-tools | p99 | 1.0224 | 0.9042 to 0.9652 | -5.97 to -2.2 | Within |
| enhanced-tools | Rate | 1.0056 | 1.0444 to 1.0700 | +4.65 to +6.98 | Within |
| enhanced-tools | CPU | 1.0056 | 0.7426 to 0.7701 | -3.54 to -2.73 | Within |
| enhanced-tools | Peak | 1.0213 | 1.0058 to 1.0356 | +2.1 to +12.4 | Within |
| enhanced-tools | p50 | 1.0067 | 0.9303 to 0.9509 | -2.87 to -1.8 | Within |
| enhanced-tools | p95 | 1.0277 | 0.9311 to 0.9699 | -3.21 to -1.34 | Within |
| enhanced-tools | p99 | 1.0208 | 0.9356 to 0.9652 | -4.6 to -2.03 | Within |
| responses-json | Rate | 1.0060 | 1.1258 to 1.1692 | +25.4 to +29.3 | Within |
| responses-json | CPU | 1.0179 | 0.7694 to 0.8012 | -2.19 to -1.54 | Within |
| responses-json | Peak | 1.0158 | 1.0110 to 1.0210 | +3.95 to +7.49 | Within |
| responses-json | p50 | 1.0148 | 0.8452 to 0.8686 | -2.82 to -2.03 | Within |
| responses-json | p95 | 1.0287 | 0.9031 to 0.9316 | -2.45 to -1.85 | Within |
| responses-json | p99 | 1.0797 | 0.9460 to 1.0295 | -3.14 to +1.49 | Control failed |
| responses-sse | Rate | 1.0105 | 1.0699 to 1.0753 | +7.06 to +7.75 | Within |
| responses-sse | CPU | 1.0130 | 0.7238 to 0.7410 | -3.26 to -2.54 | Within |
| responses-sse | Peak | 1.0126 | 1.0135 to 1.0340 | +4.81 to +12.2 | Within |
| responses-sse | p50 | 1.0213 | 0.9293 to 0.9353 | -2.61 to -2.35 | Within |
| responses-sse | p95 | 1.0218 | 0.9209 to 0.9395 | -3.56 to -2.59 | Within |
| responses-sse | p99 | 1.0220 | 0.9209 to 0.9437 | -4.9 to -3.75 | Within |
| process | Ready | 1.0035 | 1.0229 to 1.0403 | +52 to +117 | Within |

</details>

<details>
<summary>ARM64 measurements</summary>

| Case | Metric | Max control | Candidate ratio | Difference | Decision |
| --- | --- | ---: | --- | --- | --- |
| chat-json | Rate | 1.0194 | 1.1238 to 1.1509 | +22.3 to +25.1 | Within |
| chat-json | CPU | 1.0092 | 0.8082 to 0.8242 | -1.86 to -1.59 | Within |
| chat-json | Peak | 1.0221 | 1.0121 to 1.0551 | +4.36 to +19.1 | Within |
| chat-json | p50 | 1.0201 | 0.8625 to 0.8812 | -2.98 to -2.24 | Within |
| chat-json | p95 | 1.0269 | 0.8867 to 0.9090 | -3.2 to -2.91 | Within |
| chat-json | p99 | 1.0422 | 0.9164 to 0.9477 | -3.59 to -2.11 | Within |
| standard-short | Rate | 1.0141 | 1.0567 to 1.0666 | +5.57 to +5.85 | Within |
| standard-short | CPU | 1.0115 | 0.8011 to 0.8219 | -2.87 to -2.37 | Within |
| standard-short | Peak | 1.0158 | 1.0206 to 1.0432 | +7.66 to +14.6 | Within |
| standard-short | p50 | 1.0144 | 0.9374 to 0.9497 | -2.7 to -2.02 | Within |
| standard-short | p95 | 1.0122 | 0.9264 to 0.9396 | -3.56 to -2.84 | Within |
| standard-short | p99 | 1.0299 | 0.9444 to 0.9659 | -3.16 to -2.1 | Within |
| enhanced-short | Rate | 1.0043 | 1.0544 to 1.0657 | +5.53 to +5.98 | Within |
| enhanced-short | CPU | 1.0060 | 0.8154 to 0.8426 | -2.65 to -2.38 | Within |
| enhanced-short | Peak | 1.0390 | 1.0078 to 1.0374 | +2.73 to +13.4 | Within |
| enhanced-short | p50 | 1.0047 | 0.9365 to 0.9440 | -2.61 to -2.13 | Within |
| enhanced-short | p95 | 1.0084 | 0.9404 to 0.9533 | -3.04 to -2.12 | Within |
| enhanced-short | p99 | 1.0293 | 0.9438 to 0.9719 | -3.81 to -1.95 | Within |
| standard-tools | Rate | 1.0060 | 1.0580 to 1.0708 | +5.4 to +6.8 | Within |
| standard-tools | CPU | 1.0222 | 0.8328 to 0.8396 | -2.8 to -2.38 | Within |
| standard-tools | Peak | 1.0156 | 1.0223 to 1.0348 | +7.91 to +12.4 | Within |
| standard-tools | p50 | 1.0085 | 0.9342 to 0.9434 | -2.97 to -2.37 | Within |
| standard-tools | p95 | 1.0153 | 0.9359 to 0.9572 | -3.32 to -2.17 | Within |
| standard-tools | p99 | 1.0356 | 0.9501 to 0.9712 | -4 to -1.6 | Within |
| enhanced-tools | Rate | 1.0034 | 1.0568 to 1.0586 | +5.28 to +5.47 | Within |
| enhanced-tools | CPU | 1.0087 | 0.8072 to 0.8186 | -2.71 to -2.49 | Within |
| enhanced-tools | Peak | 1.0251 | 1.0065 to 1.0242 | +2.23 to +9.04 | Within |
| enhanced-tools | p50 | 1.0073 | 0.9426 to 0.9460 | -2.45 to -2.17 | Within |
| enhanced-tools | p95 | 1.0061 | 0.9336 to 0.9593 | -3.23 to -1.89 | Within |
| enhanced-tools | p99 | 1.0345 | 0.9474 to 0.9785 | -3.38 to -1.24 | Within |
| responses-json | Rate | 1.0115 | 1.1213 to 1.1638 | +22.9 to +24.7 | Within |
| responses-json | CPU | 1.0099 | 0.8116 to 0.8264 | -2.09 to -1.58 | Within |
| responses-json | Peak | 1.0241 | 0.9925 to 1.0291 | -2.73 to +10.4 | Within |
| responses-json | p50 | 1.0053 | 0.8579 to 0.8893 | -3.01 to -2.18 | Within |
| responses-json | p95 | 1.0140 | 0.8645 to 0.9061 | -4.89 to -2.87 | Within |
| responses-json | p99 | 1.0311 | 0.9165 to 0.9701 | -4.1 to -1.47 | Within |
| responses-sse | Rate | 1.0051 | 1.0632 to 1.0713 | +6.06 to +7.35 | Within |
| responses-sse | CPU | 1.0127 | 0.8142 to 0.8228 | -2.42 to -2.17 | Within |
| responses-sse | Peak | 1.0318 | 0.9951 to 1.0283 | -1.81 to +10.2 | Within |
| responses-sse | p50 | 1.0062 | 0.9329 to 0.9386 | -2.62 to -2.51 | Within |
| responses-sse | p95 | 1.0187 | 0.9370 to 0.9492 | -2.81 to -2.34 | Within |
| responses-sse | p99 | 1.0253 | 0.9275 to 0.9607 | -4.29 to -2.37 | Within |
| process | Ready | 1.0078 | 1.0244 to 1.0421 | +68.9 to +112 | Within |

</details>

## Correctness and replay

All 20 arms across eight jobs validated 92,400 calls each, including
warmups. Each store reconciled fully. Expected recorded cost, logs and
ledger debit agreed at 6.93000000 per arm and 138.60000000 across
1,848,000 calls. No holds, known indeterminate costs or missing known
charges remained in this workload. Cancellation accounting requires
the separate matrix.

Each of 336 candidate scrapes before measurement and 336 after reported
five connected event sources, managed memory and processor count.
Runtime CPU, GC heap and HTTP started samples appeared in 276 before
and 320 after. The connected count alone cannot identify each source.

The [index](dotnet11-scrape-mixed-extended.json) preserves every block,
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
python scripts/qualification/replay_stream.py --index /path/to/dotnet11-scrape-mixed-extended.json BLOCK.zip
```
