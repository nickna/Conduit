# Mixed requests with pooled spend reads

**Chat JSON throughput cleared the limit on both targets.** Of 86
decisions, 82 were within the working limits. ARM64 Chat p99 split
and three p99 controls failed. All ARM64 jobs here used Neoverse-N2.
This study cannot establish whether pooling resolves the recurring
Neoverse-V3 CPU increase.

The [mixed traffic run](https://github.com/nickna/Conduit/actions/runs/47586133694)
tests the managed Linux [Gateway candidate](https://github.com/nickna/Conduit/commit/ba8640fa226633c96ec85fadac4de7d45111f520)
with pooled EF contexts for detached spend reads, the combined provider and
credential read, dynamic PGO disabled and the narrower Prometheus filter.

The reference is [Responses-corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097).
SDK and runtime versions are 11.0.100 / 11.0.0 and 10.0.404 / 10.0.15.
Other changes between the two builds include the EF spend projection.
This comparison cannot isolate a single cause. It exercises the online
request catalog. The separate batch paths and migration rollback require
their own evidence.

See the [broader matrix](dotnet11-pooled-matrix.md),
[previous mixed comparisons](dotnet11-integrated-mixed.md)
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
| x64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47586133694/job/145881478076) | Intel(R) Xeon(R) 6975P-C | 0.9938 | 1.0063 | — | — |
| x64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47586133694/job/145881478070) | Intel(R) Xeon(R) 6975P-C | 1.0039 | 0.9961 | — | — |
| x64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47586133694/job/145893149457) | Intel(R) Xeon(R) 6975P-C | 1.0046 | 0.9954 | 1.1723 | 1.1901 |
| x64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47586133694/job/145893149508) | Intel(R) Xeon(R) 6973P-C | 0.9903 | 1.0098 | 1.1514 | 1.1172 |
| ARM64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47586133694/job/145881478036) | Neoverse-N2 | 0.9903 | 1.0098 | — | — |
| ARM64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47586133694/job/145881477878) | Neoverse-N2 | 1.0058 | 0.9942 | — | — |
| ARM64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47586133694/job/145893520696) | Neoverse-N2 | 0.9784 | 1.0221 | 1.1148 | 1.1618 |
| ARM64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47586133694/job/145893520589) | Neoverse-N2 | 1.0170 | 0.9833 | 1.1205 | 1.1155 |

The four ratios span 1.1172–1.1901 on x64 and 1.1148–1.1618 on ARM64.
Both x64 comparison hosts used Xeon processors. Each architecture
gained throughput against both copies on both hosts.

## Comparison with the first integrated build

The [earlier study](dotnet11-integrated-mixed.md) used the same reference
and 12 rotations. The candidate now pools contexts for Gateway spend
reads and changes Admin tiering. The harness adds optional CPU selection.
These two runs used ordinary ARM64 assignments. Keep their decisions
separate.

Each cell spans four candidate/reference medians. The table includes
all rates and CPU measurements plus any other metric that lacked a
clear result within limits in either study.

| Target | Case | Metric | First integrated run | Pooled |
| --- | --- | --- | --- | --- |
| x64 | chat-json | Rate | 1.0635 to 1.0943, within | 1.1172 to 1.1901, within |
| x64 | chat-json | CPU | 0.8273 to 0.9487, within | 0.7999 to 0.8731, within |
| x64 | chat-json | p99 | 0.9795 to 1.0163, control failed | 0.9443 to 0.9999, control failed |
| x64 | standard-short | Rate | 1.0230 to 1.0494, within | 1.0347 to 1.0776, within |
| x64 | standard-short | CPU | 0.7637 to 0.9351, within | 0.8562 to 0.8901, within |
| x64 | enhanced-short | Rate | 1.0300 to 1.0765, within | 1.0624 to 1.0828, within |
| x64 | enhanced-short | CPU | 0.7036 to 0.8625, within | 0.7757 to 0.7956, within |
| x64 | standard-tools | Rate | 1.0517 to 1.0750, within | 1.0460 to 1.0709, within |
| x64 | standard-tools | CPU | 0.7356 to 0.9155, within | 0.8453 to 0.9094, within |
| x64 | enhanced-tools | Rate | 1.0318 to 1.0570, within | 1.0388 to 1.0585, within |
| x64 | enhanced-tools | CPU | 0.7313 to 0.9325, within | 0.8326 to 0.8817, within |
| x64 | responses-json | Rate | 1.1346 to 1.1997, within | 1.1932 to 1.2611, within |
| x64 | responses-json | CPU | 0.7125 to 0.8136, within | 0.7130 to 0.7761, within |
| x64 | responses-sse | Rate | 1.0382 to 1.0664, within | 1.0468 to 1.0683, within |
| x64 | responses-sse | CPU | 0.8052 to 0.9842, within | 0.9097 to 0.9193, within |
| ARM64 | chat-json | Rate | 1.0396 to 1.0515, within | 1.1148 to 1.1618, within |
| ARM64 | chat-json | CPU | 0.9177 to 0.9509, within | 0.7982 to 0.8338, within |
| ARM64 | chat-json | p99 | 0.9780 to 1.0795, mixed | 0.9675 to 1.0533, mixed |
| ARM64 | standard-short | Rate | 1.0010 to 1.0207, within | 1.0483 to 1.0918, within |
| ARM64 | standard-short | CPU | 0.9049 to 1.0489, within | 0.8270 to 0.8611, within |
| ARM64 | enhanced-short | Rate | 1.0227 to 1.0420, within | 1.0646 to 1.0897, within |
| ARM64 | enhanced-short | CPU | 0.9081 to 0.9312, within | 0.8036 to 0.8190, within |
| ARM64 | enhanced-short | p99 | 0.9281 to 1.0579, mixed | 0.9663 to 0.9850, within |
| ARM64 | standard-tools | Rate | 1.0136 to 1.0509, within | 1.0476 to 1.0762, within |
| ARM64 | standard-tools | CPU | 0.9147 to 1.0564, mixed | 0.8280 to 0.8580, within |
| ARM64 | standard-tools | p99 | 0.9663 to 1.0203, control failed | 0.9415 to 0.9948, control failed |
| ARM64 | enhanced-tools | Rate | 1.0086 to 1.0447, within | 1.0674 to 1.0824, within |
| ARM64 | enhanced-tools | CPU | 0.8991 to 1.0115, within | 0.8337 to 0.8511, within |
| ARM64 | responses-json | Rate | 1.0743 to 1.0935, within | 1.1545 to 1.1701, within |
| ARM64 | responses-json | CPU | 0.8622 to 0.8965, within | 0.7771 to 0.7965, within |
| ARM64 | responses-json | p95 | 0.8808 to 0.9220, control failed | 0.8247 to 0.8554, within |
| ARM64 | responses-sse | Rate | 1.0162 to 1.0387, within | 1.0624 to 1.0947, within |
| ARM64 | responses-sse | CPU | 0.8851 to 1.0741, mixed | 0.8075 to 0.8584, within |
| ARM64 | responses-sse | p99 | 1.0042 to 1.0341, within | 0.9675 to 1.0103, control failed |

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
| x64 | 1 | fixed | 1 | 1.3999 | 1.3985 | 1.1126 to 1.1627 | 0.6134 | 0.5664 | 0.7995 to 0.8941 |
| x64 | 1 | fixed | 2 | 1.4528 | 1.4339 | 1.1342 to 1.1904 | 0.6109 | 0.5472 | 0.7841 to 0.8693 |
| x64 | 1 | copy | 1 | 1.4354 | 1.3910 | 1.1052 to 1.2064 | 0.6030 | 0.5720 | 0.7955 to 0.8816 |
| x64 | 1 | copy | 2 | 1.4163 | 1.4285 | 1.1356 to 1.1938 | 0.6167 | 0.5416 | 0.8058 to 0.8700 |
| x64 | 2 | fixed | 1 | 1.3874 | 1.3084 | 1.0650 to 1.1658 | 0.6154 | 0.6114 | 0.8495 to 0.8823 |
| x64 | 2 | fixed | 2 | 1.3407 | 1.4755 | 1.0706 to 1.1285 | 0.6596 | 0.5820 | 0.8674 to 0.9047 |
| x64 | 2 | copy | 1 | 1.4235 | 1.3544 | 1.0755 to 1.1628 | 0.6138 | 0.5839 | 0.8511 to 0.9123 |
| x64 | 2 | copy | 2 | 1.3895 | 1.3759 | 1.0811 to 1.1200 | 0.6249 | 0.5758 | 0.8723 to 0.9196 |
| ARM64 | 1 | fixed | 1 | 1.4447 | 1.1465 | 1.0873 to 1.1637 | 0.5812 | 0.7438 | 0.8103 to 0.8629 |
| ARM64 | 1 | fixed | 2 | 1.3966 | 1.0584 | 1.0896 to 1.1664 | 0.5906 | 0.7762 | 0.7951 to 0.8612 |
| ARM64 | 1 | copy | 1 | 1.4756 | 1.2161 | 1.1051 to 1.2089 | 0.5660 | 0.6778 | 0.7825 to 0.8460 |
| ARM64 | 1 | copy | 2 | 1.3999 | 1.0304 | 1.1162 to 1.2131 | 0.5975 | 0.8308 | 0.7718 to 0.8572 |
| ARM64 | 2 | fixed | 1 | 1.4796 | 1.2405 | 1.0471 to 1.1668 | 0.5752 | 0.6751 | 0.8049 to 0.8920 |
| ARM64 | 2 | fixed | 2 | 1.3769 | 1.1790 | 1.0627 to 1.1265 | 0.6063 | 0.7307 | 0.8297 to 0.8734 |
| ARM64 | 2 | copy | 1 | 1.4355 | 1.1359 | 1.0344 to 1.1506 | 0.5916 | 0.7600 | 0.8241 to 0.9002 |
| ARM64 | 2 | copy | 2 | 1.3499 | 1.1363 | 1.0797 to 1.1276 | 0.6177 | 0.7652 | 0.8243 to 0.8852 |

Every listed Chat pair gained throughput and used less CPU. The gains
were largest early in the process. At position 1, rate improved by at
least 34% on both targets. At positions 4–7, gains ranged from 6.5%
to 20.6% on x64 and 3.4% to 21.3% on ARM64. The three streaming cases
below also show smaller CPU savings later in the process.

Earlier provider trials raised questions about CPU on ARM64. For tools and
Responses SSE, split the observations by process position to see what
the full median combines. Each cell spans two descriptive medians, one
against each copy on that host. Positions 1–3 have at most 2,300 earlier
requests and positions 4–7 have at least 3,400. Each case visits six of
the seven positions twice. These subsets have no separate control or
decision rule.

| Target | Host | Case | CPU 1–3 | CPU 4–7 | Rate 1–3 | Rate 4–7 |
| --- | ---: | --- | --- | --- | --- | --- |
| x64 | 1 | standard-tools | 0.6567 to 0.6624 | 0.9151 to 0.9172 | 1.1602 to 1.1681 | 1.0349 to 1.0430 |
| x64 | 1 | enhanced-tools | 0.6565 to 0.6578 | 0.9053 to 0.9183 | 1.1814 to 1.1931 | 1.0342 to 1.0424 |
| x64 | 1 | responses-sse | 0.6204 to 0.6219 | 0.9252 to 0.9443 | 1.1704 to 1.1722 | 1.0509 to 1.0599 |
| x64 | 2 | standard-tools | 0.6971 to 0.7039 | 0.9361 to 0.9602 | 1.1482 to 1.1707 | 1.0339 to 1.0400 |
| x64 | 2 | enhanced-tools | 0.6858 to 0.6910 | 0.9548 to 0.9695 | 1.1487 to 1.1612 | 1.0283 to 1.0303 |
| x64 | 2 | responses-sse | 0.6336 to 0.6479 | 0.9206 to 0.9311 | 1.1371 to 1.1660 | 1.0394 to 1.0428 |
| ARM64 | 1 | standard-tools | 0.6556 to 0.6663 | 0.8653 to 0.8667 | 1.1128 to 1.1509 | 1.0526 to 1.0639 |
| ARM64 | 1 | enhanced-tools | 0.6209 to 0.6479 | 0.8570 to 0.8573 | 1.0939 to 1.1036 | 1.0503 to 1.0621 |
| ARM64 | 1 | responses-sse | 0.6872 to 0.6947 | 0.8520 to 0.8561 | 1.1040 to 1.1227 | 1.0524 to 1.0735 |
| ARM64 | 2 | standard-tools | 0.6329 to 0.6367 | 0.8708 to 0.8864 | 1.1201 to 1.1359 | 1.0453 to 1.0486 |
| ARM64 | 2 | enhanced-tools | 0.6555 to 0.6587 | 0.8632 to 0.8732 | 1.0969 to 1.1346 | 1.0612 to 1.0634 |
| ARM64 | 2 | responses-sse | 0.6626 to 0.6683 | 0.8757 to 0.8759 | 1.1409 to 1.1441 | 1.0581 to 1.0692 |

Order, prior traffic and elapsed time change together. Two first-position
observations per arm on each host cannot establish a cold-start distribution.
CPU covers the complete measured server window, including client startup,
observation and background activity. The index also records durations and
descriptive timing for the first and last 250 requests sorted by start time.
It cannot split server CPU within a case.

## Neoverse-V3 CPU across builds

Each row covers a single V3 comparison host. The ranges span its two
full-rotation CPU ratios against the same corrected .NET 10 reference
build. The number in the study name gives rotations per arm. The 1.05
CPU limit applies to each ratio. A failed copy control anywhere in that
study leaves the metric undecided. Each study still uses all its ARM64
hosts for the decision. These rows help assess capacity on V3 specifically.

| Study | Host | Standard tools | Enhanced tools | Responses SSE |
| --- | ---: | --- | --- | --- |
| [Provider, PGO off, six](dotnet11-provider-mixed.md) | [1](https://github.com/nickna/Conduit/actions/runs/47538594045/job/145738425497) | 1.0795–1.0801 (control failed) | 1.1110–1.1230 | 1.0801–1.0842 |
| [Provider, PGO off, twelve](dotnet11-provider-mixed-extended.md) | [2](https://github.com/nickna/Conduit/actions/runs/47544454593/job/145763788872) | 1.0456–1.0505 | 1.0348–1.0398 | 1.0539–1.0582 |
| [300-call threshold, six](dotnet11-mixed-tiering.md) | [2](https://github.com/nickna/Conduit/actions/runs/47542628064/job/145750955788) | 0.9707–1.0151 | 0.9891–1.0045 | 1.0415–1.0469 |
| [Filtered, default PGO, six](dotnet11-scrape-mixed.md) | [2](https://github.com/nickna/Conduit/actions/runs/47553759262/job/145786098382) | 0.9506–0.9592 | 0.9280–0.9342 | 0.9837–0.9942 |
| [Integrated, PGO off, twelve](dotnet11-integrated-mixed.md) | [1](https://github.com/nickna/Conduit/actions/runs/47572185122/job/145849867237) | 1.0442–1.0564 | 1.0037–1.0115 | 1.0663–1.0741 |

This table contains historical builds only. Across three V3 comparison
hosts with dynamic PGO off, all six Responses SSE CPU ratios exceeded
1.05 under valid controls. The prior integrated V3 host also exceeded
the standard tools limit against one copy. See the separate
[pooled V3 study](dotnet11-pooled-mixed-v3.md), which selects the model
before measurement. Its checkout and this one share product source.

The earlier filtered studies with PGO off ran their candidate comparisons
only on Neoverse-N2. Hosts, builds and process histories differ across
studies. These observations cannot isolate a runtime setting or predict
production utilization.

## Decisions by metric

Each target has 42 case metrics and one process readiness metric. Check
the 1.05 two-way copy limit separately for each metric. A failed control
leaves that metric undecided even when all candidate results point in one
direction. With valid controls, four in bounds means **Within**, four outside
means **Miss**, and any split is **Mixed**. A missing comparison leaves the
decision open. Controls and CPU models from one job cannot qualify another.

| Target | Within | Miss | Mixed | Control failed | No comparison |
| --- | ---: | ---: | ---: | ---: | ---: |
| x64 | 42 | 0 | 0 | 1 | 0 |
| ARM64 | 40 | 0 | 1 | 2 | 0 |

All rates and CPU measurements were within limits. On N2, Responses
SSE used 0.8075–0.8584 of reference CPU, and standard tools used
0.8280–0.8580. The two ARM64 p99 misses in the
[pooled matrix](dotnet11-pooled-matrix.md), standard short and Responses
JSON, did not recur under valid controls here.

ARM64 Chat p99 split again. Three comparisons met the allowance.
Against the second copy on host 2 it rose 2.12 ms (1.0533). Three p99
controls failed, covering x64 Chat and ARM64 standard tools and Responses
SSE. The first two also lacked valid controls in the integrated study.
Keep these tails open.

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
| chat-json | Rate | 1.0098 | 1.1172 to 1.1901 | +33.4 to +50 | Within |
| chat-json | CPU | 1.0160 | 0.7999 to 0.8731 | -1.28 to -0.789 | Within |
| chat-json | Peak | 1.0179 | 0.9774 to 1.0193 | -7.87 to +6.67 | Within |
| chat-json | p50 | 1.0100 | 0.8472 to 0.8744 | -2.1 to -1.64 | Within |
| chat-json | p95 | 1.0232 | 0.8164 to 0.8859 | -4.52 to -2.28 | Within |
| chat-json | p99 | 1.0573 | 0.9443 to 0.9999 | -1.83 to -0.00321 | Control failed |
| standard-short | Rate | 1.0127 | 1.0347 to 1.0776 | +4.34 to +9.33 | Within |
| standard-short | CPU | 1.0130 | 0.8562 to 0.8901 | -1.41 to -1.1 | Within |
| standard-short | Peak | 1.0200 | 0.9837 to 1.0193 | -5.88 to +6.5 | Within |
| standard-short | p50 | 1.0160 | 0.9352 to 0.9694 | -2.06 to -0.944 | Within |
| standard-short | p95 | 1.0226 | 0.8964 to 0.9342 | -4.04 to -2.4 | Within |
| standard-short | p99 | 1.0242 | 0.9242 to 1.0055 | -3.65 to +0.229 | Within |
| enhanced-short | Rate | 1.0107 | 1.0624 to 1.0828 | +7.46 to +9.72 | Within |
| enhanced-short | CPU | 1.0089 | 0.7757 to 0.7956 | -3.18 to -2.61 | Within |
| enhanced-short | Peak | 1.0331 | 0.9836 to 0.9977 | -5.84 to -0.824 | Within |
| enhanced-short | p50 | 1.0111 | 0.9323 to 0.9504 | -2.19 to -1.6 | Within |
| enhanced-short | p95 | 1.0067 | 0.9005 to 0.9141 | -4.58 to -3.71 | Within |
| enhanced-short | p99 | 1.0492 | 0.8982 to 0.9945 | -6.43 to -0.246 | Within |
| standard-tools | Rate | 1.0102 | 1.0460 to 1.0709 | +5.69 to +8.59 | Within |
| standard-tools | CPU | 1.0195 | 0.8453 to 0.9094 | -1.58 to -0.898 | Within |
| standard-tools | Peak | 1.0150 | 0.9930 to 1.0115 | -2.46 to +3.95 | Within |
| standard-tools | p50 | 1.0090 | 0.9339 to 0.9589 | -2.11 to -1.28 | Within |
| standard-tools | p95 | 1.0272 | 0.8887 to 0.9196 | -4.45 to -3.01 | Within |
| standard-tools | p99 | 1.0125 | 0.9182 to 1.0073 | -4.21 to +0.322 | Within |
| enhanced-tools | Rate | 1.0217 | 1.0388 to 1.0585 | +4.81 to +7.1 | Within |
| enhanced-tools | CPU | 1.0085 | 0.8326 to 0.8817 | -1.71 to -1.2 | Within |
| enhanced-tools | Peak | 1.0127 | 0.9718 to 1.0107 | -10 to +3.74 | Within |
| enhanced-tools | p50 | 1.0258 | 0.9484 to 0.9674 | -1.66 to -1.01 | Within |
| enhanced-tools | p95 | 1.0215 | 0.8993 to 0.9490 | -3.92 to -1.87 | Within |
| enhanced-tools | p99 | 1.0362 | 0.9474 to 1.0242 | -2.65 to +1.05 | Within |
| responses-json | Rate | 1.0110 | 1.1932 to 1.2611 | +53.2 to +58.6 | Within |
| responses-json | CPU | 1.0234 | 0.7130 to 0.7761 | -2.21 to -1.57 | Within |
| responses-json | Peak | 1.0118 | 0.9792 to 1.0293 | -7.27 to +10 | Within |
| responses-json | p50 | 1.0104 | 0.7649 to 0.8241 | -3.42 to -2.43 | Within |
| responses-json | p95 | 1.0276 | 0.8103 to 0.8312 | -4.89 to -4.31 | Within |
| responses-json | p99 | 1.0374 | 0.8953 to 0.9493 | -4.75 to -2.11 | Within |
| responses-sse | Rate | 1.0149 | 1.0468 to 1.0683 | +5.93 to +8.5 | Within |
| responses-sse | CPU | 1.0111 | 0.9097 to 0.9193 | -0.823 to -0.7 | Within |
| responses-sse | Peak | 1.0160 | 0.9709 to 0.9879 | -10.3 to -4.29 | Within |
| responses-sse | p50 | 1.0114 | 0.9361 to 0.9570 | -2 to -1.33 | Within |
| responses-sse | p95 | 1.0160 | 0.9187 to 0.9504 | -3.09 to -1.77 | Within |
| responses-sse | p99 | 1.0344 | 0.9121 to 0.9905 | -4.36 to -0.435 | Within |
| process | Ready | 1.0090 | 1.0070 to 1.0184 | +13.4 to +33.4 | Within |

</details>

<details>
<summary>ARM64 measurements</summary>

| Case | Metric | Max control | Candidate ratio | Difference | Decision |
| --- | --- | ---: | --- | --- | --- |
| chat-json | Rate | 1.0221 | 1.1148 to 1.1618 | +21.9 to +29.4 | Within |
| chat-json | CPU | 1.0222 | 0.7982 to 0.8338 | -1.91 to -1.44 | Within |
| chat-json | Peak | 1.0063 | 0.9589 to 0.9676 | -15.3 to -11.7 | Within |
| chat-json | p50 | 1.0253 | 0.8596 to 0.8962 | -2.93 to -2.08 | Within |
| chat-json | p95 | 1.0392 | 0.8362 to 0.8916 | -4.76 to -3.01 | Within |
| chat-json | p99 | 1.0463 | 0.9675 to 1.0533 | -1.46 to +2.12 | Mixed |
| standard-short | Rate | 1.0182 | 1.0483 to 1.0918 | +4.85 to +8.75 | Within |
| standard-short | CPU | 1.0138 | 0.8270 to 0.8611 | -2.39 to -1.8 | Within |
| standard-short | Peak | 1.0190 | 0.9758 to 0.9946 | -8.67 to -2.01 | Within |
| standard-short | p50 | 1.0160 | 0.9188 to 0.9517 | -3.31 to -1.88 | Within |
| standard-short | p95 | 1.0227 | 0.8857 to 0.9367 | -5.58 to -2.9 | Within |
| standard-short | p99 | 1.0362 | 0.9907 to 1.0051 | -0.537 to +0.301 | Within |
| enhanced-short | Rate | 1.0121 | 1.0646 to 1.0897 | +6.32 to +8.55 | Within |
| enhanced-short | CPU | 1.0188 | 0.8036 to 0.8190 | -2.73 to -2.4 | Within |
| enhanced-short | Peak | 1.0034 | 0.9706 to 0.9797 | -10.9 to -7.57 | Within |
| enhanced-short | p50 | 1.0106 | 0.9141 to 0.9450 | -3.53 to -2.19 | Within |
| enhanced-short | p95 | 1.0145 | 0.9121 to 0.9302 | -4.06 to -3.27 | Within |
| enhanced-short | p99 | 1.0328 | 0.9663 to 0.9850 | -2.09 to -0.894 | Within |
| standard-tools | Rate | 1.0126 | 1.0476 to 1.0762 | +4.7 to +7.56 | Within |
| standard-tools | CPU | 1.0147 | 0.8280 to 0.8580 | -2.3 to -1.87 | Within |
| standard-tools | Peak | 1.0059 | 0.9707 to 0.9776 | -10.5 to -8.22 | Within |
| standard-tools | p50 | 1.0209 | 0.9282 to 0.9519 | -2.83 to -1.95 | Within |
| standard-tools | p95 | 1.0201 | 0.9110 to 0.9476 | -4.22 to -2.43 | Within |
| standard-tools | p99 | 1.0552 | 0.9415 to 0.9948 | -3.66 to -0.323 | Control failed |
| enhanced-tools | Rate | 1.0115 | 1.0674 to 1.0824 | +6.65 to +7.95 | Within |
| enhanced-tools | CPU | 1.0149 | 0.8337 to 0.8511 | -2.3 to -1.93 | Within |
| enhanced-tools | Peak | 1.0292 | 0.9667 to 0.9951 | -12.5 to -1.78 | Within |
| enhanced-tools | p50 | 1.0113 | 0.9247 to 0.9382 | -3.04 to -2.52 | Within |
| enhanced-tools | p95 | 1.0183 | 0.9147 to 0.9244 | -3.97 to -3.58 | Within |
| enhanced-tools | p99 | 1.0209 | 0.9682 to 0.9939 | -1.93 to -0.398 | Within |
| responses-json | Rate | 1.0088 | 1.1545 to 1.1701 | +29.2 to +31.9 | Within |
| responses-json | CPU | 1.0126 | 0.7771 to 0.7965 | -2.06 to -1.85 | Within |
| responses-json | Peak | 1.0268 | 0.9529 to 1.0029 | -17.4 to +1.07 | Within |
| responses-json | p50 | 1.0075 | 0.8517 to 0.8669 | -2.93 to -2.62 | Within |
| responses-json | p95 | 1.0286 | 0.8247 to 0.8554 | -4.64 to -4.14 | Within |
| responses-json | p99 | 1.0373 | 0.9834 to 1.0390 | -0.64 to +1.52 | Within |
| responses-sse | Rate | 1.0198 | 1.0624 to 1.0947 | +6.23 to +9.39 | Within |
| responses-sse | CPU | 1.0175 | 0.8075 to 0.8584 | -2.59 to -1.78 | Within |
| responses-sse | Peak | 1.0125 | 0.9574 to 0.9658 | -15.7 to -12.3 | Within |
| responses-sse | p50 | 1.0192 | 0.9135 to 0.9382 | -3.52 to -2.42 | Within |
| responses-sse | p95 | 1.0245 | 0.8917 to 0.9386 | -4.97 to -2.76 | Within |
| responses-sse | p99 | 1.0596 | 0.9675 to 1.0103 | -1.94 to +0.613 | Control failed |
| process | Ready | 1.0056 | 1.0313 to 1.0480 | +81.3 to +123 | Within |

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
Runtime CPU, GC heap and HTTP started samples appeared in 270 before
and 304 after. The connected count alone cannot identify each source.

The [index](dotnet11-pooled-mixed.json) preserves every block,
including invalid controls, job and archive links, SHA-256 digests, process
order, per-run values and paired decisions. We checked archive digests,
source and published file bindings and runtime configuration. Replay
reproduced summaries, reconciliation and the recorded decisions. We
also checked process identity, the chronological sequence of warmups
and measurements, request counts, percentiles, rates and server CPU
from the individual windows.

For offline replay keep the original ZIPs and the LF files from
[harness `ba8640fa2`](https://github.com/nickna/Conduit/commit/ba8640fa226633c96ec85fadac4de7d45111f520).
From that checkout run the following with the saved index and one archive.

```sh
python scripts/qualification/replay_stream.py --index /path/to/dotnet11-pooled-mixed.json BLOCK.zip
```
