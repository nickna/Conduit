# Mixed requests after the batch integration

**Chat JSON throughput cleared the limit on both targets.** Of 86
decisions, 79 were within the working limits. Four ARM64 results split
and three latency controls failed. The recurring cost increase for
Responses SSE on Neoverse-V3 matters for capacity planning. All measured
requests and charges reconciled.

The [mixed traffic run](https://github.com/nickna/Conduit/actions/runs/47572185122)
tests the managed Linux [Gateway candidate](https://github.com/nickna/Conduit/commit/d5a5852bea5ca3b6428d71ad0c912c580ca655f1)
with the combined provider and credential read, dynamic PGO
disabled and a Prometheus filter excluding the async profiler event source.
The reference is [Responses-corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097).
SDK and runtime versions are 11.0.100 / 11.0.0 and 10.0.404 / 10.0.15.
Other changes between the two builds include the EF spend projection.
This comparison cannot isolate a single cause. It exercises the online
request catalog. The separate batch paths and migration rollback require
their own evidence.

See the [broader matrix](dotnet11-integrated-matrix.md),
[previous mixed comparisons](dotnet11-filtered-mixed-extended.md)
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
| x64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47572185122/job/145837302191) | AMD EPYC 7763 64-Core Processor | 0.9976 | 1.0025 | — | — |
| x64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47572185122/job/145837302115) | AMD EPYC 7763 64-Core Processor | 0.9982 | 1.0018 | — | — |
| x64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47572185122/job/145851289360) | Intel(R) Xeon(R) 6973P-C | 0.9889 | 1.0112 | 1.0635 | 1.0697 |
| x64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47572185122/job/145851289425) | AMD EPYC 9V74 80-Core Processor | 1.0006 | 0.9994 | 1.0846 | 1.0943 |
| ARM64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47572185122/job/145837301872) | Neoverse-N2 | 1.0031 | 0.9969 | — | — |
| ARM64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47572185122/job/145837302165) | Neoverse-V3 | 1.0046 | 0.9958 | — | — |
| ARM64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47572185122/job/145849867237) | Neoverse-V3 | 0.9925 | 1.0076 | 1.0501 | 1.0396 |
| ARM64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47572185122/job/145849867276) | Neoverse-N2 | 1.0068 | 0.9933 | 1.0515 | 1.0471 |

The four ratios span 1.0635–1.0943 on x64 and 1.0396–1.0515 on ARM64.
The ARM64 comparison hosts cover Neoverse-V3 and N2. The previous
study used N2 for both ARM64 comparisons.

## Comparison with the previous filtered build

The [earlier study](dotnet11-filtered-mixed-extended.md) used the same
reference and 12 rotations. The integrated source adds batch routing,
persistence, billing changes and migrations. The harness also changed,
including stricter checks on warmup configuration. Each study ran on
separate hosts. Compare the decisions without pooling the measurements.

Each cell spans four candidate/reference medians. The table includes
all rates and CPU measurements plus any other metric that lacked a
clear result within limits in either study.

| Target | Case | Metric | Before integration | Integrated |
| --- | --- | --- | --- | --- |
| x64 | chat-json | Rate | 1.1039 to 1.1176, within | 1.0635 to 1.0943, within |
| x64 | chat-json | CPU | 0.8864 to 0.9012, within | 0.8273 to 0.9487, within |
| x64 | chat-json | p99 | 0.8983 to 0.9962, control failed | 0.9795 to 1.0163, control failed |
| x64 | standard-short | Rate | 1.0423 to 1.0800, within | 1.0230 to 1.0494, within |
| x64 | standard-short | CPU | 0.8495 to 0.9026, within | 0.7637 to 0.9351, within |
| x64 | enhanced-short | Rate | 1.0479 to 1.0857, within | 1.0300 to 1.0765, within |
| x64 | enhanced-short | CPU | 0.8144 to 0.8270, within | 0.7036 to 0.8625, within |
| x64 | standard-tools | Rate | 1.0420 to 1.0525, within | 1.0517 to 1.0750, within |
| x64 | standard-tools | CPU | 0.8741 to 0.9242, within | 0.7356 to 0.9155, within |
| x64 | standard-tools | p99 | 0.9417 to 0.9673, control failed | 0.9388 to 1.0006, within |
| x64 | enhanced-tools | Rate | 1.0351 to 1.0563, within | 1.0318 to 1.0570, within |
| x64 | enhanced-tools | CPU | 0.8791 to 0.9309, within | 0.7313 to 0.9325, within |
| x64 | responses-json | Rate | 1.1720 to 1.2040, within | 1.1346 to 1.1997, within |
| x64 | responses-json | CPU | 0.7631 to 0.8263, within | 0.7125 to 0.8136, within |
| x64 | responses-json | p95 | 0.8095 to 0.8768, control failed | 0.8200 to 0.9057, within |
| x64 | responses-sse | Rate | 1.0288 to 1.0677, within | 1.0382 to 1.0664, within |
| x64 | responses-sse | CPU | 0.9290 to 0.9375, within | 0.8052 to 0.9842, within |
| ARM64 | chat-json | Rate | 1.0767 to 1.1259, within | 1.0396 to 1.0515, within |
| ARM64 | chat-json | CPU | 0.8590 to 0.8882, within | 0.9177 to 0.9509, within |
| ARM64 | chat-json | p99 | 0.9961 to 1.0322, within | 0.9780 to 1.0795, mixed |
| ARM64 | standard-short | Rate | 1.0501 to 1.0694, within | 1.0010 to 1.0207, within |
| ARM64 | standard-short | CPU | 0.8657 to 0.8929, within | 0.9049 to 1.0489, within |
| ARM64 | enhanced-short | Rate | 1.0462 to 1.0587, within | 1.0227 to 1.0420, within |
| ARM64 | enhanced-short | CPU | 0.8224 to 0.8703, within | 0.9081 to 0.9312, within |
| ARM64 | enhanced-short | p99 | 0.9564 to 1.0097, control failed | 0.9281 to 1.0579, mixed |
| ARM64 | standard-tools | Rate | 1.0420 to 1.0572, within | 1.0136 to 1.0509, within |
| ARM64 | standard-tools | CPU | 0.8718 to 0.8871, within | 0.9147 to 1.0564, mixed |
| ARM64 | standard-tools | p99 | 0.9668 to 0.9870, within | 0.9663 to 1.0203, control failed |
| ARM64 | enhanced-tools | Rate | 1.0291 to 1.0621, within | 1.0086 to 1.0447, within |
| ARM64 | enhanced-tools | CPU | 0.8496 to 0.9057, within | 0.8991 to 1.0115, within |
| ARM64 | responses-json | Rate | 1.0957 to 1.1225, within | 1.0743 to 1.0935, within |
| ARM64 | responses-json | CPU | 0.8371 to 0.8715, within | 0.8622 to 0.8965, within |
| ARM64 | responses-json | p95 | 0.8717 to 0.8842, within | 0.8808 to 0.9220, control failed |
| ARM64 | responses-sse | Rate | 1.0418 to 1.0597, within | 1.0162 to 1.0387, within |
| ARM64 | responses-sse | CPU | 0.8819 to 0.8969, within | 0.8851 to 1.0741, mixed |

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
| x64 | 1 | fixed | 1 | 1.3523 | 1.2362 | 1.0347 to 1.0716 | 0.6484 | 0.6528 | 0.9174 to 1.0243 |
| x64 | 1 | fixed | 2 | 1.3482 | 1.2494 | 0.9492 to 1.0802 | 0.6678 | 0.6663 | 0.9383 to 1.0444 |
| x64 | 1 | copy | 1 | 1.3720 | 1.2807 | 1.0393 to 1.0795 | 0.6422 | 0.6335 | 0.9039 to 0.9963 |
| x64 | 1 | copy | 2 | 1.2769 | 1.2612 | 0.9846 to 1.0732 | 0.6891 | 0.6443 | 0.9074 to 1.0117 |
| x64 | 2 | fixed | 1 | 1.3764 | 1.2968 | 1.0488 to 1.1044 | 0.5929 | 0.5855 | 0.8303 to 0.8706 |
| x64 | 2 | fixed | 2 | 1.3633 | 1.2345 | 1.0589 to 1.0848 | 0.6093 | 0.6061 | 0.8107 to 0.8881 |
| x64 | 2 | copy | 1 | 1.3706 | 1.2950 | 1.0692 to 1.1125 | 0.5958 | 0.5827 | 0.7901 to 0.8691 |
| x64 | 2 | copy | 2 | 1.3533 | 1.2347 | 1.0363 to 1.1028 | 0.6108 | 0.6082 | 0.8236 to 0.9031 |
| ARM64 | 1 | fixed | 1 | 1.3535 | 1.1818 | 0.9994 to 1.0468 | 0.6590 | 0.6679 | 0.9306 to 1.0211 |
| ARM64 | 1 | fixed | 2 | 1.3211 | 1.2259 | 0.9734 to 1.0882 | 0.6638 | 0.6795 | 0.9090 to 1.0250 |
| ARM64 | 1 | copy | 1 | 1.3946 | 1.1573 | 0.9955 to 1.0938 | 0.6469 | 0.7050 | 0.8852 to 1.0157 |
| ARM64 | 1 | copy | 2 | 1.3681 | 1.2047 | 1.0057 to 1.0508 | 0.6592 | 0.7021 | 0.9216 to 1.0211 |
| ARM64 | 2 | fixed | 1 | 1.3444 | 1.0704 | 0.9917 to 1.0452 | 0.6373 | 0.8979 | 0.9339 to 0.9899 |
| ARM64 | 2 | fixed | 2 | 1.3588 | 1.0532 | 1.0096 to 1.0726 | 0.6408 | 0.8778 | 0.8831 to 0.9875 |
| ARM64 | 2 | copy | 1 | 1.3333 | 1.1677 | 1.0181 to 1.0472 | 0.6405 | 0.7857 | 0.9076 to 0.9644 |
| ARM64 | 2 | copy | 2 | 1.3298 | 1.0027 | 1.0303 to 1.0773 | 0.6560 | 0.9175 | 0.9010 to 0.9361 |

Chat rate gains were largest at position 1 (at least 27% on x64 and
32% on ARM64). At positions 4–7 the ratios were 0.9492–1.1125
and 0.9734–1.0938 respectively. One x64 pair was just below 0.95.
The early advantage is a poor estimate for a long-running service.

Earlier provider trials raised questions about CPU on ARM64. For tools and
Responses SSE, split the observations by process position to see what
the full median combines. Each cell spans two descriptive medians, one
against each copy on that host. Positions 1–3 have at most 2,300 earlier
requests and positions 4–7 have at least 3,400. Each case visits six of
the seven positions twice. These subsets have no separate control or
decision rule.

| Target | Host | Case | CPU 1–3 | CPU 4–7 | Rate 1–3 | Rate 4–7 |
| --- | ---: | --- | --- | --- | --- | --- |
| x64 | 1 | standard-tools | 0.7153 to 0.7214 | 0.9961 to 1.0035 | 1.1326 to 1.1329 | 1.0029 to 1.0187 |
| x64 | 1 | enhanced-tools | 0.7117 to 0.7174 | 0.9945 to 1.0000 | 1.1228 to 1.1359 | 1.0228 to 1.0235 |
| x64 | 1 | responses-sse | 0.6386 to 0.6577 | 0.9886 to 1.0006 | 1.1353 to 1.1379 | 1.0299 to 1.0447 |
| x64 | 2 | standard-tools | 0.6388 to 0.6445 | 0.8102 to 0.8115 | 1.1592 to 1.1695 | 1.0255 to 1.0282 |
| x64 | 2 | enhanced-tools | 0.6287 to 0.6347 | 0.8056 to 0.8254 | 1.1755 to 1.1844 | 1.0314 to 1.0315 |
| x64 | 2 | responses-sse | 0.5469 to 0.5650 | 0.8187 to 0.8197 | 1.1622 to 1.1675 | 1.0324 to 1.0358 |
| ARM64 | 1 | standard-tools | 0.7539 to 0.7581 | 1.0563 to 1.0793 | 1.0823 to 1.0974 | 1.0061 to 1.0185 |
| ARM64 | 1 | enhanced-tools | 0.7419 to 0.7477 | 1.0851 to 1.0873 | 1.0638 to 1.0727 | 0.9979 to 1.0005 |
| ARM64 | 1 | responses-sse | 0.7166 to 0.7198 | 1.0849 to 1.0919 | 1.0756 to 1.0863 | 1.0077 to 1.0261 |
| ARM64 | 2 | standard-tools | 0.6698 to 0.6716 | 0.9549 to 0.9563 | 1.0839 to 1.1078 | 1.0012 to 1.0075 |
| ARM64 | 2 | enhanced-tools | 0.6879 to 0.6989 | 0.9293 to 0.9381 | 1.0768 to 1.0773 | 1.0279 to 1.0286 |
| ARM64 | 2 | responses-sse | 0.7365 to 0.7681 | 0.9081 to 0.9222 | 1.0773 to 1.0874 | 1.0338 to 1.0372 |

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
| Integrated, PGO off, twelve | [1](https://github.com/nickna/Conduit/actions/runs/47572185122/job/145849867237) | 1.0442–1.0564 | 1.0037–1.0115 | 1.0663–1.0741 |

**Plan for higher CPU on V3 when serving Responses SSE.** Both copies
on each of the three V3 hosts with PGO disabled showed a ratio above
1.05. The current increase was 0.449–0.504 CPU ms per validated
request even as rate improved by 1.6–3.8%. On N2 the current CPU ratios
were 0.8851–0.8970. The ARM64 decision therefore splits.

Standard tools also split. One V3 comparison exceeded 1.05, adding
0.386 ms per request. Both N2 ratios stayed below 0.93. Enhanced tools
stayed inside the full-rotation limit, although V3 CPU rose for all
three cases at positions 4–7. Those later medians range from 1.0563
to 1.0919. No separate limit applies to a position subset. Include
sustained mixed traffic on the deployed CPU model in staging.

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
| ARM64 | 37 | 0 | 4 | 2 | 0 |

On ARM64 the two CPU splits above accompany two p99 splits. Chat and
enhanced short each exceeded the allowance only against the second
copy on N2 (+3.62 ms and +3.68 ms). The copy controls themselves passed
for those two checks. ARM64 standard tools p99 and Responses JSON p95
had invalid controls.

The [broader matrix](dotnet11-integrated-matrix.md) also flagged Chat
p99 on both targets. The x64 Chat p99 control failed here, as it did
in the earlier filtered study. Keep that tail open. The broad x64
Responses JSON p99 miss did not recur under valid controls here.
The previous x64 standard tools p99 and Responses JSON p95 controls
now pass, with all candidate medians inside their allowances.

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
| chat-json | Rate | 1.0112 | 1.0635 to 1.0943 | +15.7 to +18.6 | Within |
| chat-json | CPU | 1.0124 | 0.8273 to 0.9487 | -1.45 to -0.351 | Within |
| chat-json | Peak | 1.0236 | 0.9720 to 0.9877 | -9.82 to -4.42 | Within |
| chat-json | p50 | 1.0103 | 0.8977 to 0.9322 | -1.93 to -1 | Within |
| chat-json | p95 | 1.0248 | 0.8910 to 0.9397 | -3.06 to -1.34 | Within |
| chat-json | p99 | 1.0673 | 0.9795 to 1.0163 | -1.04 to +0.584 | Control failed |
| standard-short | Rate | 1.0111 | 1.0230 to 1.0494 | +2.66 to +5.14 | Within |
| standard-short | CPU | 1.0104 | 0.7637 to 0.9351 | -3 to -0.717 | Within |
| standard-short | Peak | 1.0159 | 0.9613 to 0.9905 | -14 to -3.24 | Within |
| standard-short | p50 | 1.0152 | 0.9547 to 0.9772 | -1.66 to -0.765 | Within |
| standard-short | p95 | 1.0148 | 0.9309 to 0.9643 | -3.51 to -1.44 | Within |
| standard-short | p99 | 1.0227 | 0.9838 to 1.0141 | -0.843 to +0.876 | Within |
| enhanced-short | Rate | 1.0060 | 1.0300 to 1.0765 | +3.47 to +8.27 | Within |
| enhanced-short | CPU | 1.0183 | 0.7036 to 0.8625 | -5.27 to -1.89 | Within |
| enhanced-short | Peak | 1.0161 | 0.9433 to 0.9863 | -20.5 to -4.73 | Within |
| enhanced-short | p50 | 1.0056 | 0.9360 to 0.9644 | -2.43 to -1.2 | Within |
| enhanced-short | p95 | 1.0173 | 0.9093 to 0.9409 | -4.63 to -2.54 | Within |
| enhanced-short | p99 | 1.0163 | 0.9046 to 0.9728 | -6.84 to -1.59 | Within |
| standard-tools | Rate | 1.0065 | 1.0517 to 1.0750 | +5.91 to +7.62 | Within |
| standard-tools | CPU | 1.0085 | 0.7356 to 0.9155 | -3.69 to -0.97 | Within |
| standard-tools | Peak | 1.0108 | 0.9707 to 0.9805 | -10.4 to -7 | Within |
| standard-tools | p50 | 1.0074 | 0.9395 to 0.9563 | -2.28 to -1.6 | Within |
| standard-tools | p95 | 1.0172 | 0.9067 to 0.9280 | -5.04 to -2.92 | Within |
| standard-tools | p99 | 1.0267 | 0.9388 to 1.0006 | -3.72 to +0.0205 | Within |
| enhanced-tools | Rate | 1.0117 | 1.0318 to 1.0570 | +3.68 to +5.89 | Within |
| enhanced-tools | CPU | 1.0146 | 0.7313 to 0.9325 | -3.73 to -0.73 | Within |
| enhanced-tools | Peak | 1.0118 | 0.9624 to 0.9753 | -13.4 to -8.84 | Within |
| enhanced-tools | p50 | 1.0050 | 0.9493 to 0.9711 | -1.89 to -0.984 | Within |
| enhanced-tools | p95 | 1.0324 | 0.9175 to 0.9467 | -4.69 to -2.12 | Within |
| enhanced-tools | p99 | 1.0397 | 0.9548 to 1.0214 | -2.88 to +1.1 | Within |
| responses-json | Rate | 1.0118 | 1.1346 to 1.1997 | +31.6 to +35.9 | Within |
| responses-json | CPU | 1.0093 | 0.7125 to 0.8136 | -3.15 to -1.53 | Within |
| responses-json | Peak | 1.0138 | 0.9612 to 0.9763 | -13.5 to -8.24 | Within |
| responses-json | p50 | 1.0201 | 0.8324 to 0.8721 | -3.55 to -2.02 | Within |
| responses-json | p95 | 1.0167 | 0.8200 to 0.9057 | -6.59 to -2.49 | Within |
| responses-json | p99 | 1.0249 | 0.9079 to 1.0408 | -3.8 to +1.83 | Within |
| responses-sse | Rate | 1.0086 | 1.0382 to 1.0664 | +4.42 to +7.55 | Within |
| responses-sse | CPU | 1.0166 | 0.8052 to 0.9842 | -2.29 to -0.152 | Within |
| responses-sse | Peak | 1.0102 | 0.9509 to 0.9700 | -17.8 to -10.8 | Within |
| responses-sse | p50 | 1.0087 | 0.9443 to 0.9598 | -1.91 to -1.35 | Within |
| responses-sse | p95 | 1.0124 | 0.9007 to 0.9372 | -4.08 to -2.72 | Within |
| responses-sse | p99 | 1.0299 | 0.9430 to 1.0077 | -3.08 to +0.388 | Within |
| process | Ready | 1.0034 | 1.0060 to 1.0215 | +12.9 to +59.8 | Within |

</details>

<details>
<summary>ARM64 measurements</summary>

| Case | Metric | Max control | Candidate ratio | Difference | Decision |
| --- | --- | ---: | --- | --- | --- |
| chat-json | Rate | 1.0076 | 1.0396 to 1.0515 | +7.79 to +18.3 | Within |
| chat-json | CPU | 1.0092 | 0.9177 to 0.9509 | -0.918 to -0.216 | Within |
| chat-json | Peak | 1.0174 | 0.9492 to 1.0070 | -19.2 to +2.54 | Within |
| chat-json | p50 | 1.0153 | 0.9482 to 0.9571 | -1.19 to -0.438 | Within |
| chat-json | p95 | 1.0249 | 0.9020 to 0.9649 | -1.79 to -0.842 | Within |
| chat-json | p99 | 1.0423 | 0.9780 to 1.0795 | -0.518 to +3.62 | Mixed |
| standard-short | Rate | 1.0066 | 1.0010 to 1.0207 | +0.132 to +1.93 | Within |
| standard-short | CPU | 1.0122 | 0.9049 to 1.0489 | -1.39 to +0.335 | Within |
| standard-short | Peak | 1.0042 | 0.9541 to 0.9689 | -17.1 to -11 | Within |
| standard-short | p50 | 1.0076 | 0.9772 to 0.9987 | -0.981 to -0.037 | Within |
| standard-short | p95 | 1.0068 | 0.9658 to 0.9980 | -1.71 to -0.0653 | Within |
| standard-short | p99 | 1.0360 | 0.9982 to 1.0408 | -0.0934 to +2.69 | Within |
| enhanced-short | Rate | 1.0144 | 1.0227 to 1.0420 | +2.1 to +5.52 | Within |
| enhanced-short | CPU | 1.0193 | 0.9081 to 0.9312 | -1.18 to -0.669 | Within |
| enhanced-short | Peak | 1.0185 | 0.9648 to 0.9795 | -13.1 to -7.48 | Within |
| enhanced-short | p50 | 1.0085 | 0.9707 to 0.9745 | -1.1 to -0.767 | Within |
| enhanced-short | p95 | 1.0125 | 0.9200 to 0.9800 | -3.04 to -0.984 | Within |
| enhanced-short | p99 | 1.0143 | 0.9281 to 1.0579 | -3.27 to +3.68 | Mixed |
| standard-tools | Rate | 1.0119 | 1.0136 to 1.0509 | +1.25 to +6.64 | Within |
| standard-tools | CPU | 1.0152 | 0.9147 to 1.0564 | -1.28 to +0.386 | Mixed |
| standard-tools | Peak | 1.0224 | 0.9665 to 0.9927 | -12.3 to -2.63 | Within |
| standard-tools | p50 | 1.0100 | 0.9620 to 0.9890 | -1.12 to -0.315 | Within |
| standard-tools | p95 | 1.0187 | 0.9232 to 0.9851 | -2.63 to -0.599 | Within |
| standard-tools | p99 | 1.0529 | 0.9663 to 1.0203 | -1.42 to +1.33 | Control failed |
| enhanced-tools | Rate | 1.0079 | 1.0086 to 1.0447 | +1.18 to +5.78 | Within |
| enhanced-tools | CPU | 1.0095 | 0.8991 to 1.0115 | -1.51 to +0.0827 | Within |
| enhanced-tools | Peak | 1.0277 | 0.9341 to 0.9818 | -24.2 to -6.49 | Within |
| enhanced-tools | p50 | 1.0053 | 0.9615 to 0.9848 | -1.63 to -0.439 | Within |
| enhanced-tools | p95 | 1.0069 | 0.9325 to 0.9833 | -2.92 to -0.546 | Within |
| enhanced-tools | p99 | 1.0454 | 0.9423 to 1.0423 | -2.58 to +1.68 | Within |
| responses-json | Rate | 1.0116 | 1.0743 to 1.0935 | +12.5 to +31.1 | Within |
| responses-json | CPU | 1.0174 | 0.8622 to 0.8965 | -1.45 to -0.475 | Within |
| responses-json | Peak | 1.0134 | 0.9481 to 0.9802 | -19.4 to -7.03 | Within |
| responses-json | p50 | 1.0150 | 0.9071 to 0.9332 | -2.11 to -0.735 | Within |
| responses-json | p95 | 1.0640 | 0.8808 to 0.9220 | -3.16 to -1.31 | Control failed |
| responses-json | p99 | 1.0356 | 0.9800 to 1.0273 | -0.636 to +1.24 | Within |
| responses-sse | Rate | 1.0046 | 1.0162 to 1.0387 | +2.22 to +5.14 | Within |
| responses-sse | CPU | 1.0090 | 0.8851 to 1.0741 | -1.69 to +0.504 | Mixed |
| responses-sse | Peak | 1.0207 | 0.9429 to 0.9802 | -20.6 to -7.07 | Within |
| responses-sse | p50 | 1.0045 | 0.9616 to 0.9880 | -1.62 to -0.338 | Within |
| responses-sse | p95 | 1.0223 | 0.9417 to 0.9677 | -2.36 to -1.03 | Within |
| responses-sse | p99 | 1.0252 | 1.0042 to 1.0341 | +0.156 to +2.1 | Within |
| process | Ready | 1.0046 | 1.0051 to 1.0494 | +7.45 to +138 | Within |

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
Runtime CPU, GC heap and HTTP started samples appeared in 264 before
and 312 after. The connected count alone cannot identify each source.

The [index](dotnet11-integrated-mixed.json) preserves every block,
including invalid controls, job and archive links, SHA-256 digests, process
order, per-run values and paired decisions. We checked archive digests,
source and published file bindings and runtime configuration. Replay
reproduced summaries, reconciliation and the recorded decisions. We
also checked process identity, the chronological sequence of warmups
and measurements, request counts, percentiles, rates and server CPU
from the individual windows.

For offline replay keep the original ZIPs and the LF files from
[harness `d5a5852be`](https://github.com/nickna/Conduit/commit/d5a5852bea5ca3b6428d71ad0c912c580ca655f1).
From that checkout run the following with the saved index and one archive.

```sh
python scripts/qualification/replay_stream.py --index /path/to/dotnet11-integrated-mixed.json BLOCK.zip
```
