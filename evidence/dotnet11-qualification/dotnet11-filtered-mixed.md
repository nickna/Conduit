# Mixed requests with the metrics filter and dynamic PGO disabled

**All seven throughput comparisons met their limits on both targets.**
No metric missed its limit against both copies on both comparison hosts.
One x64 tail measure split, and five metrics lacked stable controls.
All ARM64 hosts used Neoverse-N2. Keep the earlier V3 CPU concern open.

The [mixed traffic run](https://github.com/nickna/Conduit/actions/runs/47559377436)
tests the managed Linux [Gateway candidate](https://github.com/nickna/Conduit/commit/a56a48b4791345b059dd6b633bcd3e1fdd3738c0)
with the combined provider read and dynamic PGO disabled. Prometheus
excludes the async profiler event source from its event counter subscription.
The reference is [Responses-corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097).
SDK and runtime versions are 11.0.100 / 11.0.0 and 10.0.404 / 10.0.15.
Other changes between the two builds include the EF spend projection.
This comparison cannot isolate a single cause.

See the [broader matrix](dotnet11-filtered-matrix.md),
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
| x64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47559377436/job/145796849424) | Intel(R) Xeon(R) 6973P-C | 0.9670 | 1.0341 | — | — |
| x64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47559377436/job/145796849134) | INTEL(R) XEON(R) PLATINUM 8573C | 1.0211 | 0.9794 | — | — |
| x64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47559377436/job/145811262279) | Intel(R) Xeon(R) 6975P-C | 0.9888 | 1.0114 | 1.1103 | 1.1218 |
| x64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47559377436/job/145811262262) | Intel(R) Xeon(R) 6975P-C | 1.0099 | 0.9903 | 1.1367 | 1.1178 |
| ARM64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47559377436/job/145796849354) | Neoverse-N2 | 1.0111 | 0.9891 | — | — |
| ARM64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47559377436/job/145796849441) | Neoverse-N2 | 0.9956 | 1.0045 | — | — |
| ARM64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47559377436/job/145811359124) | Neoverse-N2 | 0.9861 | 1.0141 | 1.1036 | 1.1044 |
| ARM64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47559377436/job/145811359066) | Neoverse-N2 | 0.9683 | 1.0333 | 1.1195 | 1.1205 |

Chat gained 30.3–35.4 requests/s on x64 and 18.4–19.8 on ARM64.
On ARM64 it used 1.19–1.29 ms less CPU per request. The lower observed
x64 CPU values are descriptive because one copy check failed.

## Comparison with the runtime defaults

The [preceding trial](dotnet11-scrape-mixed.md) used the same harness,
metrics filter, combined provider read and .NET 10 reference. The only
source change is the Gateway project setting. Every candidate publication
sets `System.Runtime.TieredPGO=false`. No build sets a tier promotion
threshold. The two studies ran on separate hosts.

The harness requests metrics before and after each measured Gateway
case. All 336 candidate responses reported five connected event
sources, matching the previous filtered build. All included memory
and processor count samples. Periodic CPU, heap and HTTP counters
appeared in 153 of 168 responses after measurement. The index
records counts and digests. A total cannot identify a specific source.

The earlier provider study also disabled dynamic PGO. It predates the
filter and a contract type forwarder. Each cell below spans candidate
ratios against both .NET 10 copies on both comparison hosts within one
study. Read the decision alongside the range. These studies use separate
hosts, so subtracting ratios cannot measure the effect of either change.

| Target | Case | Metric | Earlier, PGO off | Filter, defaults | Filter, PGO off |
| --- | --- | --- | --- | --- | --- |
| x64 | chat-json | Rate | 1.0841 to 1.0986, within | 1.1360 to 1.1619, within | 1.1103 to 1.1367, within |
| x64 | chat-json | CPU | 0.9117 to 0.9585, within | 0.7837 to 0.8430, within | 0.8626 to 0.9037, control failed |
| x64 | standard-short | Rate | 1.0255 to 1.0415, within | 1.0508 to 1.0777, within | 1.0400 to 1.0704, within |
| x64 | standard-short | CPU | 0.8819 to 0.9395, within | 0.7394 to 0.8862, within | 0.8746 to 0.9227, within |
| x64 | enhanced-short | Rate | 1.0480 to 1.0630, within | 1.0439 to 1.0745, within | 1.0528 to 1.0687, within |
| x64 | enhanced-short | CPU | 0.8433 to 0.8712, within | 0.7510 to 0.8536, within | 0.8011 to 0.8217, within |
| x64 | standard-tools | Rate | 1.0111 to 1.0410, within | 1.0327 to 1.0633, within | 1.0432 to 1.0658, within |
| x64 | standard-tools | CPU | 0.8936 to 0.9809, within | 0.7471 to 0.9095, within | 0.8708 to 0.8919, within |
| x64 | enhanced-tools | Rate | 1.0224 to 1.0492, within | 1.0591 to 1.0758, within | 1.0514 to 1.0813, within |
| x64 | enhanced-tools | CPU | 0.9163 to 0.9467, within | 0.7645 to 0.8848, within | 0.8621 to 0.9162, within |
| x64 | responses-json | Rate | 1.1312 to 1.1844, within | 1.1303 to 1.1542, within | 1.1893 to 1.2230, within |
| x64 | responses-json | CPU | 0.8226 to 0.8591, within | 0.7684 to 0.8483, within | 0.7529 to 0.7912, within |
| x64 | responses-sse | Rate | 1.0082 to 1.0540, within | 1.0620 to 1.0894, within | 1.0200 to 1.0362, within |
| x64 | responses-sse | CPU | 0.9820 to 1.0071, within | 0.7150 to 0.8843, within | 0.9288 to 0.9365, within |
| ARM64 | chat-json | Rate | 1.0320 to 1.1793, within | 1.1054 to 1.1255, within | 1.1036 to 1.1205, within |
| ARM64 | chat-json | CPU | 0.8136 to 0.9851, within | 0.8224 to 0.8745, within | 0.8709 to 0.8849, within |
| ARM64 | standard-short | Rate | 0.9971 to 1.0896, within | 1.0254 to 1.0560, within | 1.0372 to 1.0773, within |
| ARM64 | standard-short | CPU | 0.8624 to 1.0502, mixed | 0.8208 to 0.9804, within | 0.8145 to 0.9013, within |
| ARM64 | enhanced-short | Rate | 1.0245 to 1.0623, within | 1.0226 to 1.0721, within | 1.0224 to 1.0642, within |
| ARM64 | enhanced-short | CPU | 0.8629 to 1.0022, within | 0.8320 to 0.9243, within | 0.8125 to 0.8819, within |
| ARM64 | standard-tools | Rate | 1.0048 to 1.0758, within | 1.0145 to 1.0605, within | 1.0390 to 1.0672, within |
| ARM64 | standard-tools | CPU | 0.8683 to 1.0801, control failed | 0.8175 to 0.9592, within | 0.8676 to 0.8944, within |
| ARM64 | enhanced-tools | Rate | 1.0035 to 1.0715, within | 1.0251 to 1.0628, within | 1.0415 to 1.0552, within |
| ARM64 | enhanced-tools | CPU | 0.8634 to 1.1230, mixed | 0.8046 to 0.9342, within | 0.8657 to 0.9012, within |
| ARM64 | responses-json | Rate | 1.0437 to 1.1614, within | 1.1172 to 1.1588, within | 1.1089 to 1.2011, within |
| ARM64 | responses-json | CPU | 0.8379 to 0.9480, within | 0.8166 to 0.8721, within | 0.7946 to 0.8618, within |
| ARM64 | responses-sse | Rate | 1.0099 to 1.0964, within | 1.0504 to 1.0742, within | 1.0431 to 1.0740, within |
| ARM64 | responses-sse | CPU | 0.8707 to 1.0842, mixed | 0.8249 to 0.9942, within | 0.8568 to 0.8985, within |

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
| x64 | 1 | fixed | 1.3499 | 1.2729 | 1.0687 to 1.1239 | 0.6551 | 0.6271 | 0.8705 to 0.9474 |
| x64 | 1 | copy | 1.3473 | 1.2837 | 1.0800 to 1.1399 | 0.6454 | 0.6299 | 0.8403 to 0.9632 |
| x64 | 2 | fixed | 1.3568 | 1.3694 | 1.0928 to 1.1679 | 0.6548 | 0.6247 | 0.8139 to 0.9573 |
| x64 | 2 | copy | 1.3884 | 1.3685 | 1.0654 to 1.1459 | 0.6367 | 0.5833 | 0.8367 to 0.9570 |
| ARM64 | 1 | fixed | 1.3499 | 1.0904 | 1.0001 to 1.2046 | 0.6337 | 0.8525 | 0.8100 to 0.9928 |
| ARM64 | 1 | copy | 1.3728 | 1.0000 | 1.0662 to 1.2024 | 0.6298 | 0.8977 | 0.8160 to 0.9090 |
| ARM64 | 2 | fixed | 1.2868 | 1.1880 | 0.9966 to 1.1811 | 0.6731 | 0.7567 | 0.8338 to 0.9767 |
| ARM64 | 2 | copy | 1.2973 | 1.1664 | 0.9392 to 1.1242 | 0.6635 | 0.7284 | 0.8746 to 1.0494 |

Chat gained over 28% in first position on every comparison host.
Positions 4–7 had smaller gains. On the second ARM64 host one
position fell to 0.939 against the copy. The primary result includes
that observation.

The [earlier extended provider study](dotnet11-provider-mixed-extended.md)
found higher CPU for tools and Responses SSE on V3 after several
thousand requests. Neither ARM64 comparison host here covers V3.

For tools and Responses SSE, split observed ratios by process position.
Each cell spans two medians on a single host, one against each copy.
The earlier group has at most 2,300 preceding requests, the later group
at least 3,400. Keep these subsets descriptive. They have no separate
control or decision rule.

| Target | Host | Case | CPU 1–3 | CPU 4–7 | Rate 1–3 | Rate 4–7 |
| --- | ---: | --- | --- | --- | --- | --- |
| x64 | 1 | standard-tools | 0.6785 to 0.6968 | 0.9652 to 0.9806 | 1.1493 to 1.1677 | 1.0085 to 1.0207 |
| x64 | 1 | enhanced-tools | 0.6783 to 0.6885 | 0.9628 to 0.9794 | 1.1425 to 1.1542 | 1.0443 to 1.0740 |
| x64 | 1 | responses-sse | 0.6118 to 0.6219 | 0.9389 to 0.9410 | 1.1533 to 1.1662 | 1.0149 to 1.0196 |
| x64 | 2 | standard-tools | 0.7199 to 0.7296 | 0.9620 to 0.9626 | 1.1679 to 1.1736 | 1.0405 to 1.0455 |
| x64 | 2 | enhanced-tools | 0.6734 to 0.6928 | 0.9516 to 0.9682 | 1.1331 to 1.1589 | 1.0177 to 1.0305 |
| x64 | 2 | responses-sse | 0.6107 to 0.6274 | 0.9351 to 0.9473 | 1.1194 to 1.1491 | 1.0137 to 1.0325 |
| ARM64 | 1 | standard-tools | 0.6781 to 0.7169 | 0.9024 to 0.9693 | 1.0809 to 1.1064 | 0.9867 to 1.0516 |
| ARM64 | 1 | enhanced-tools | 0.5957 to 0.6483 | 0.8660 to 0.8798 | 1.0593 to 1.1354 | 1.0479 to 1.0481 |
| ARM64 | 1 | responses-sse | 0.7094 to 0.7424 | 0.8947 to 0.9089 | 1.0740 to 1.1112 | 1.0434 to 1.0728 |
| ARM64 | 2 | standard-tools | 0.6605 to 0.6739 | 0.9697 to 0.9927 | 1.0990 to 1.1178 | 0.9806 to 0.9863 |
| ARM64 | 2 | enhanced-tools | 0.6491 to 0.7454 | 0.9330 to 0.9551 | 1.0825 to 1.1363 | 1.0063 to 1.0197 |
| ARM64 | 2 | responses-sse | 0.6989 to 0.7675 | 0.9011 to 0.9134 | 1.0703 to 1.1297 | 1.0391 to 1.0431 |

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
| x64 | 40 | 0 | 1 | 2 | 0 |
| ARM64 | 40 | 0 | 0 | 3 | 0 |

On x64 the only split was Responses SSE p99. Three comparisons met
the allowance. The second host exceeded it against the copy, adding
3.77 ms over that reference. Copy disagreement leaves Chat CPU and
Chat p95 undecided. One control host differed by 0.349 ms of CPU per
request, a ratio of 1.0515.

On ARM64 all rate and CPU controls held. The failed controls were
Chat p95, standard tools p99 and Responses JSON p99. On the second
control host the standard tools p99 difference between copies was
4.15 ms. Keep those failures when examining longer blocks.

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
| chat-json | Rate | 1.0341 | 1.1103 to 1.1367 | +30.3 to +35.4 | Within |
| chat-json | CPU | 1.0515 | 0.8626 to 0.9037 | -0.941 to -0.615 | Control failed |
| chat-json | Peak | 1.0267 | 0.9455 to 0.9826 | -19.8 to -6.11 | Within |
| chat-json | p50 | 1.0341 | 0.8665 to 0.8955 | -1.88 to -1.4 | Within |
| chat-json | p95 | 1.0523 | 0.8684 to 0.9185 | -3.07 to -1.63 | Control failed |
| chat-json | p99 | 1.0204 | 0.8761 to 0.9533 | -4.94 to -1.6 | Within |
| standard-short | Rate | 1.0281 | 1.0400 to 1.0704 | +4.9 to +8.23 | Within |
| standard-short | CPU | 1.0409 | 0.8746 to 0.9227 | -1.31 to -0.756 | Within |
| standard-short | Peak | 1.0098 | 0.9810 to 1.0022 | -6.47 to +0.596 | Within |
| standard-short | p50 | 1.0412 | 0.9399 to 0.9715 | -1.99 to -0.898 | Within |
| standard-short | p95 | 1.0303 | 0.9127 to 0.9321 | -4.13 to -2.69 | Within |
| standard-short | p99 | 1.0364 | 0.9231 to 1.0074 | -3.87 to +0.337 | Within |
| enhanced-short | Rate | 1.0241 | 1.0528 to 1.0687 | +6.33 to +8.03 | Within |
| enhanced-short | CPU | 1.0337 | 0.8011 to 0.8217 | -2.93 to -2.28 | Within |
| enhanced-short | Peak | 1.0428 | 0.9660 to 0.9902 | -12.1 to -3.41 | Within |
| enhanced-short | p50 | 1.0282 | 0.9350 to 0.9585 | -2.16 to -1.33 | Within |
| enhanced-short | p95 | 1.0404 | 0.8917 to 0.9236 | -4.96 to -3.9 | Within |
| enhanced-short | p99 | 1.0434 | 0.9022 to 0.9384 | -5.34 to -3.03 | Within |
| standard-tools | Rate | 1.0147 | 1.0432 to 1.0658 | +5.25 to +7.87 | Within |
| standard-tools | CPU | 1.0074 | 0.8708 to 0.8919 | -1.38 to -1.08 | Within |
| standard-tools | Peak | 1.0064 | 0.9736 to 0.9818 | -9.38 to -6.43 | Within |
| standard-tools | p50 | 1.0141 | 0.9411 to 0.9616 | -1.9 to -1.21 | Within |
| standard-tools | p95 | 1.0176 | 0.9153 to 0.9496 | -3.83 to -1.9 | Within |
| standard-tools | p99 | 1.0401 | 0.9194 to 0.9850 | -4.21 to -0.717 | Within |
| enhanced-tools | Rate | 1.0261 | 1.0514 to 1.0813 | +6.21 to +9.59 | Within |
| enhanced-tools | CPU | 1.0239 | 0.8621 to 0.9162 | -1.52 to -0.818 | Within |
| enhanced-tools | Peak | 1.0452 | 0.9589 to 0.9872 | -14.7 to -4.43 | Within |
| enhanced-tools | p50 | 1.0287 | 0.9193 to 0.9547 | -2.67 to -1.44 | Within |
| enhanced-tools | p95 | 1.0367 | 0.8876 to 0.9154 | -4.5 to -3.31 | Within |
| enhanced-tools | p99 | 1.0486 | 0.8821 to 0.9720 | -6.33 to -1.37 | Within |
| responses-json | Rate | 1.0277 | 1.1893 to 1.2230 | +47.6 to +51.4 | Within |
| responses-json | CPU | 1.0287 | 0.7529 to 0.7912 | -1.97 to -1.57 | Within |
| responses-json | Peak | 1.0144 | 0.9678 to 0.9898 | -11.5 to -3.58 | Within |
| responses-json | p50 | 1.0386 | 0.8109 to 0.8209 | -2.72 to -2.52 | Within |
| responses-json | p95 | 1.0160 | 0.8134 to 0.8549 | -4.85 to -3.67 | Within |
| responses-json | p99 | 1.0213 | 0.8546 to 0.8954 | -6 to -4.71 | Within |
| responses-sse | Rate | 1.0125 | 1.0200 to 1.0362 | +2.55 to +4.54 | Within |
| responses-sse | CPU | 1.0152 | 0.9288 to 0.9365 | -0.649 to -0.575 | Within |
| responses-sse | Peak | 1.0245 | 0.9406 to 0.9646 | -21.1 to -12.4 | Within |
| responses-sse | p50 | 1.0106 | 0.9643 to 0.9801 | -1.11 to -0.61 | Within |
| responses-sse | p95 | 1.0155 | 0.9561 to 0.9963 | -1.58 to -0.136 | Within |
| responses-sse | p99 | 1.0303 | 0.9675 to 1.0859 | -1.64 to +3.77 | Mixed |
| process | Ready | 1.0181 | 0.9461 to 0.9534 | -104 to -89.9 | Within |

</details>

<details>
<summary>ARM64 measurements</summary>

| Case | Metric | Max control | Candidate ratio | Difference | Decision |
| --- | --- | ---: | --- | --- | --- |
| chat-json | Rate | 1.0333 | 1.1036 to 1.1205 | +18.4 to +19.8 | Within |
| chat-json | CPU | 1.0420 | 0.8709 to 0.8849 | -1.29 to -1.19 | Within |
| chat-json | Peak | 1.0341 | 0.9519 to 0.9666 | -17.2 to -11.9 | Within |
| chat-json | p50 | 1.0287 | 0.8838 to 0.9034 | -2.7 to -2 | Within |
| chat-json | p95 | 1.0610 | 0.8960 to 0.9279 | -2.94 to -2.76 | Control failed |
| chat-json | p99 | 1.0232 | 1.0040 to 1.0200 | +0.155 to +0.888 | Within |
| standard-short | Rate | 1.0213 | 1.0372 to 1.0773 | +3.63 to +7.03 | Within |
| standard-short | CPU | 1.0281 | 0.8145 to 0.9013 | -2.83 to -1.44 | Within |
| standard-short | Peak | 1.0159 | 0.9411 to 0.9688 | -21.9 to -11.1 | Within |
| standard-short | p50 | 1.0182 | 0.9269 to 0.9641 | -3.14 to -1.44 | Within |
| standard-short | p95 | 1.0319 | 0.9254 to 0.9442 | -3.62 to -2.69 | Within |
| standard-short | p99 | 1.0198 | 0.9308 to 1.0404 | -4.31 to +2.36 | Within |
| enhanced-short | Rate | 1.0086 | 1.0224 to 1.0642 | +2.13 to +6.31 | Within |
| enhanced-short | CPU | 1.0282 | 0.8125 to 0.8819 | -2.75 to -1.69 | Within |
| enhanced-short | Peak | 1.0228 | 0.9444 to 0.9537 | -20.6 to -17.1 | Within |
| enhanced-short | p50 | 1.0094 | 0.9423 to 0.9787 | -2.29 to -0.873 | Within |
| enhanced-short | p95 | 1.0107 | 0.9236 to 0.9653 | -3.58 to -1.65 | Within |
| enhanced-short | p99 | 1.0284 | 0.9612 to 0.9911 | -2.44 to -0.516 | Within |
| standard-tools | Rate | 1.0183 | 1.0390 to 1.0672 | +3.37 to +6.51 | Within |
| standard-tools | CPU | 1.0261 | 0.8676 to 0.8944 | -1.88 to -1.47 | Within |
| standard-tools | Peak | 1.0293 | 0.9400 to 0.9650 | -21.9 to -12.6 | Within |
| standard-tools | p50 | 1.0201 | 0.9373 to 0.9697 | -2.47 to -1.35 | Within |
| standard-tools | p95 | 1.0175 | 0.9181 to 0.9422 | -4.12 to -2.61 | Within |
| standard-tools | p99 | 1.0703 | 0.9577 to 0.9985 | -2.89 to -0.035 | Control failed |
| enhanced-tools | Rate | 1.0147 | 1.0415 to 1.0552 | +3.95 to +5.27 | Within |
| enhanced-tools | CPU | 1.0309 | 0.8657 to 0.9012 | -1.75 to -1.37 | Within |
| enhanced-tools | Peak | 1.0224 | 0.9396 to 0.9739 | -22.6 to -9.47 | Within |
| enhanced-tools | p50 | 1.0122 | 0.9473 to 0.9580 | -2.15 to -1.73 | Within |
| enhanced-tools | p95 | 1.0160 | 0.9383 to 0.9601 | -2.99 to -1.87 | Within |
| enhanced-tools | p99 | 1.0205 | 0.9574 to 0.9939 | -2.66 to -0.452 | Within |
| responses-json | Rate | 1.0212 | 1.1089 to 1.2011 | +20.6 to +32.6 | Within |
| responses-json | CPU | 1.0295 | 0.7946 to 0.8618 | -2.01 to -1.21 | Within |
| responses-json | Peak | 1.0237 | 0.9288 to 0.9593 | -25.9 to -15.6 | Within |
| responses-json | p50 | 1.0215 | 0.8320 to 0.9021 | -3.45 to -1.84 | Within |
| responses-json | p95 | 1.0315 | 0.8129 to 0.8728 | -5.54 to -3.38 | Within |
| responses-json | p99 | 1.0528 | 0.9213 to 1.0798 | -3.64 to +2.95 | Control failed |
| responses-sse | Rate | 1.0131 | 1.0431 to 1.0740 | +4.19 to +6.84 | Within |
| responses-sse | CPU | 1.0345 | 0.8568 to 0.8985 | -1.86 to -1.26 | Within |
| responses-sse | Peak | 1.0195 | 0.9292 to 0.9764 | -26.6 to -8.57 | Within |
| responses-sse | p50 | 1.0149 | 0.9316 to 0.9587 | -2.87 to -1.66 | Within |
| responses-sse | p95 | 1.0237 | 0.9347 to 0.9510 | -3.36 to -2.31 | Within |
| responses-sse | p99 | 1.0270 | 0.9642 to 0.9770 | -2.23 to -1.44 | Within |
| process | Ready | 1.0411 | 0.9716 to 1.0322 | -80.2 to +88.7 | Within |

</details>

## Correctness and replay

All eight jobs validated every request and fully reconciled their stores.
Counting reference copies separately gives 20 arms of 46,200 requests
including warmups. Expected recorded cost, logs and ledger debit agreed
at 3.46500000 per arm. The total was 69.30000000 across 924,000 calls.
There were no remaining holds, known indeterminate costs or missing known
charges. The mixed cases do not test cancellation accounting.

The [index](dotnet11-filtered-mixed.json) preserves every block,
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
python scripts/qualification/replay_stream.py --index /path/to/dotnet11-filtered-mixed.json BLOCK.zip
```
