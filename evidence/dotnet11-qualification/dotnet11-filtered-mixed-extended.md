# Twelve rotations with the metrics filter and dynamic PGO disabled

**Chat JSON throughput cleared the limit on both targets.** Of 86
decisions, 82 were within the working limits. Four latency controls
left their comparisons open. All measured requests and charges reconciled.

The [mixed traffic run](https://github.com/nickna/Conduit/actions/runs/47564895597)
tests the managed Linux [Gateway candidate](https://github.com/nickna/Conduit/commit/a56a48b4791345b059dd6b633bcd3e1fdd3738c0)
with the combined provider and credential read, dynamic PGO
disabled and a Prometheus filter excluding the async profiler event source.
The reference is [Responses-corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097).
SDK and runtime versions are 11.0.100 / 11.0.0 and 10.0.404 / 10.0.15.
Other changes between the two builds include the EF spend projection.
This comparison cannot isolate a single cause.

See the [broader matrix](dotnet11-filtered-matrix.md),
[previous mixed comparisons](dotnet11-filtered-mixed.md)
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
| x64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47564895597/job/145828285498) | AMD EPYC 9V74 80-Core Processor | 0.9813 | 1.0191 | — | — |
| x64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47564895597/job/145828285473) | Intel(R) Xeon(R) 6973P-C | 1.0317 | 0.9692 | — | — |
| x64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47564895597/job/145840721330) | Intel(R) Xeon(R) 6975P-C | 1.0082 | 0.9919 | 1.1039 | 1.1066 |
| x64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47564895597/job/145840721285) | Intel(R) Xeon(R) 6975P-C | 0.9990 | 1.0010 | 1.1176 | 1.1073 |
| ARM64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47564895597/job/145828285195) | Neoverse-N2 | 1.0073 | 0.9929 | — | — |
| ARM64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47564895597/job/145828285472) | Neoverse-N2 | 1.0088 | 0.9913 | — | — |
| ARM64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47564895597/job/145840923229) | Neoverse-N2 | 1.0129 | 0.9873 | 1.1048 | 1.1259 |
| ARM64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47564895597/job/145840923176) | Neoverse-N2 | 1.0027 | 0.9974 | 1.1020 | 1.0767 |

The four ratios span 1.1039–1.1176 on x64 and 1.0767–1.1259 on ARM64.
Both x64 comparison hosts used the same Xeon model. All ARM64 jobs
used Neoverse-N2, as in the six-rotation study. Neither study tests
this build on Neoverse-V3.

## Comparison with six rotations

The [earlier study](dotnet11-filtered-mixed.md) used the same candidate,
reference and harness. Its copy controls disagreed on five metrics and
x64 Responses SSE p99 split across comparisons. This follow-up
doubles the number of process launches per arm on each new host. The
two sets of measurements remain independent.

Each cell spans four candidate/reference medians. The table includes
all rates and CPU measurements plus any other metric that lacked a
clear result within limits in either study.

| Target | Case | Metric | Six rotations | Twelve rotations |
| --- | --- | --- | --- | --- |
| x64 | chat-json | Rate | 1.1103 to 1.1367, within | 1.1039 to 1.1176, within |
| x64 | chat-json | CPU | 0.8626 to 0.9037, control failed | 0.8864 to 0.9012, within |
| x64 | chat-json | p95 | 0.8684 to 0.9185, control failed | 0.9025 to 0.9074, within |
| x64 | chat-json | p99 | 0.8761 to 0.9533, within | 0.8983 to 0.9962, control failed |
| x64 | standard-short | Rate | 1.0400 to 1.0704, within | 1.0423 to 1.0800, within |
| x64 | standard-short | CPU | 0.8746 to 0.9227, within | 0.8495 to 0.9026, within |
| x64 | enhanced-short | Rate | 1.0528 to 1.0687, within | 1.0479 to 1.0857, within |
| x64 | enhanced-short | CPU | 0.8011 to 0.8217, within | 0.8144 to 0.8270, within |
| x64 | standard-tools | Rate | 1.0432 to 1.0658, within | 1.0420 to 1.0525, within |
| x64 | standard-tools | CPU | 0.8708 to 0.8919, within | 0.8741 to 0.9242, within |
| x64 | standard-tools | p99 | 0.9194 to 0.9850, within | 0.9417 to 0.9673, control failed |
| x64 | enhanced-tools | Rate | 1.0514 to 1.0813, within | 1.0351 to 1.0563, within |
| x64 | enhanced-tools | CPU | 0.8621 to 0.9162, within | 0.8791 to 0.9309, within |
| x64 | responses-json | Rate | 1.1893 to 1.2230, within | 1.1720 to 1.2040, within |
| x64 | responses-json | CPU | 0.7529 to 0.7912, within | 0.7631 to 0.8263, within |
| x64 | responses-json | p95 | 0.8134 to 0.8549, within | 0.8095 to 0.8768, control failed |
| x64 | responses-sse | Rate | 1.0200 to 1.0362, within | 1.0288 to 1.0677, within |
| x64 | responses-sse | CPU | 0.9288 to 0.9365, within | 0.9290 to 0.9375, within |
| x64 | responses-sse | p99 | 0.9675 to 1.0859, mixed | 0.9366 to 0.9829, within |
| ARM64 | chat-json | Rate | 1.1036 to 1.1205, within | 1.0767 to 1.1259, within |
| ARM64 | chat-json | CPU | 0.8709 to 0.8849, within | 0.8590 to 0.8882, within |
| ARM64 | chat-json | p95 | 0.8960 to 0.9279, control failed | 0.8638 to 0.9230, within |
| ARM64 | standard-short | Rate | 1.0372 to 1.0773, within | 1.0501 to 1.0694, within |
| ARM64 | standard-short | CPU | 0.8145 to 0.9013, within | 0.8657 to 0.8929, within |
| ARM64 | enhanced-short | Rate | 1.0224 to 1.0642, within | 1.0462 to 1.0587, within |
| ARM64 | enhanced-short | CPU | 0.8125 to 0.8819, within | 0.8224 to 0.8703, within |
| ARM64 | enhanced-short | p99 | 0.9612 to 0.9911, within | 0.9564 to 1.0097, control failed |
| ARM64 | standard-tools | Rate | 1.0390 to 1.0672, within | 1.0420 to 1.0572, within |
| ARM64 | standard-tools | CPU | 0.8676 to 0.8944, within | 0.8718 to 0.8871, within |
| ARM64 | standard-tools | p99 | 0.9577 to 0.9985, control failed | 0.9668 to 0.9870, within |
| ARM64 | enhanced-tools | Rate | 1.0415 to 1.0552, within | 1.0291 to 1.0621, within |
| ARM64 | enhanced-tools | CPU | 0.8657 to 0.9012, within | 0.8496 to 0.9057, within |
| ARM64 | responses-json | Rate | 1.1089 to 1.2011, within | 1.0957 to 1.1225, within |
| ARM64 | responses-json | CPU | 0.7946 to 0.8618, within | 0.8371 to 0.8715, within |
| ARM64 | responses-json | p99 | 0.9213 to 1.0798, control failed | 0.9972 to 1.0423, within |
| ARM64 | responses-sse | Rate | 1.0431 to 1.0740, within | 1.0418 to 1.0597, within |
| ARM64 | responses-sse | CPU | 0.8568 to 0.8985, within | 0.8819 to 0.8969, within |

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
| x64 | 1 | fixed | 1 | 1.3875 | 1.2597 | 1.0672 to 1.1355 | 0.6413 | 0.6661 | 0.8124 to 0.9567 |
| x64 | 1 | fixed | 2 | 1.3747 | 1.3450 | 1.0433 to 1.1229 | 0.6510 | 0.6105 | 0.8724 to 0.9515 |
| x64 | 1 | copy | 1 | 1.3728 | 1.3458 | 1.0759 to 1.1084 | 0.6427 | 0.6163 | 0.8557 to 0.9685 |
| x64 | 1 | copy | 2 | 1.3625 | 1.3262 | 1.0525 to 1.1396 | 0.6506 | 0.6091 | 0.8406 to 0.9535 |
| x64 | 2 | fixed | 1 | 1.3224 | 1.3462 | 1.0624 to 1.1261 | 0.6787 | 0.6219 | 0.8394 to 0.9708 |
| x64 | 2 | fixed | 2 | 1.3276 | 1.4562 | 1.0560 to 1.1108 | 0.6875 | 0.5893 | 0.8632 to 0.9797 |
| x64 | 2 | copy | 1 | 1.3533 | 1.3437 | 1.0733 to 1.1084 | 0.6594 | 0.6112 | 0.8649 to 0.9663 |
| x64 | 2 | copy | 2 | 1.3274 | 1.2947 | 1.0757 to 1.1170 | 0.6790 | 0.6668 | 0.8546 to 0.9554 |
| ARM64 | 1 | fixed | 1 | 1.3820 | 1.1689 | 1.0819 to 1.1047 | 0.6203 | 0.7277 | 0.8603 to 0.9174 |
| ARM64 | 1 | fixed | 2 | 1.3242 | 1.1875 | 1.0563 to 1.3359 | 0.6418 | 0.6712 | 0.7301 to 0.9123 |
| ARM64 | 1 | copy | 1 | 1.3821 | 1.1895 | 1.0514 to 1.1709 | 0.6164 | 0.6694 | 0.8276 to 0.9270 |
| ARM64 | 1 | copy | 2 | 1.4225 | 1.1813 | 0.9756 to 1.1558 | 0.5979 | 0.7218 | 0.8317 to 0.9941 |
| ARM64 | 2 | fixed | 1 | 1.4682 | 1.1031 | 0.9940 to 1.1041 | 0.5864 | 0.7582 | 0.8909 to 0.9818 |
| ARM64 | 2 | fixed | 2 | 1.3280 | 1.1390 | 1.0277 to 1.1112 | 0.6395 | 0.7777 | 0.8527 to 0.9318 |
| ARM64 | 2 | copy | 1 | 1.3439 | 1.0738 | 1.0175 to 1.0797 | 0.6233 | 0.7982 | 0.9143 to 0.9488 |
| ARM64 | 2 | copy | 2 | 1.3919 | 1.1651 | 1.0154 to 1.1219 | 0.6120 | 0.7950 | 0.8309 to 0.9544 |

At position 1, Chat throughput improved by at least 32% against each
copy in both cycles on both targets. At positions 4–7 the smallest
ratio was 1.0433 on x64 and 0.9756 on ARM64. Every listed Chat pair
used less CPU. The streaming cases below also show smaller CPU savings
later in the process. For example, ARM64 Responses SSE used 0.6567–0.7182
of reference CPU early and 0.9048–0.9130 later.

Earlier provider trials raised questions about CPU on ARM64. For tools and
Responses SSE, split the observations by process position to see what
the full median combines. Each cell spans two descriptive medians, one
against each copy on that host. Positions 1–3 have at most 2,300 earlier
requests and positions 4–7 have at least 3,400. Each case visits six of
the seven positions twice. These subsets have no separate control or
decision rule.

| Target | Host | Case | CPU 1–3 | CPU 4–7 | Rate 1–3 | Rate 4–7 |
| --- | ---: | --- | --- | --- | --- | --- |
| x64 | 1 | standard-tools | 0.6782 to 0.6906 | 0.9465 to 0.9478 | 1.1311 to 1.1962 | 1.0033 to 1.0265 |
| x64 | 1 | enhanced-tools | 0.6954 to 0.7076 | 0.9482 to 0.9516 | 1.1298 to 1.1656 | 1.0054 to 1.0141 |
| x64 | 1 | responses-sse | 0.6045 to 0.6072 | 0.9433 to 0.9434 | 1.1449 to 1.1586 | 1.0403 to 1.0564 |
| x64 | 2 | standard-tools | 0.6969 to 0.7058 | 0.9554 to 0.9582 | 1.1226 to 1.1289 | 1.0287 to 1.0352 |
| x64 | 2 | enhanced-tools | 0.6830 to 0.6902 | 0.9560 to 0.9606 | 1.1284 to 1.1708 | 1.0286 to 1.0302 |
| x64 | 2 | responses-sse | 0.6255 to 0.6354 | 0.9403 to 0.9445 | 1.1449 to 1.1470 | 1.0195 to 1.0339 |
| ARM64 | 1 | standard-tools | 0.6463 to 0.6762 | 0.9283 to 0.9293 | 1.1388 to 1.1684 | 1.0244 to 1.0364 |
| ARM64 | 1 | enhanced-tools | 0.6789 to 0.6850 | 0.8929 to 0.9127 | 1.0914 to 1.1722 | 1.0155 to 1.0436 |
| ARM64 | 1 | responses-sse | 0.6567 to 0.6867 | 0.9109 to 0.9130 | 1.1108 to 1.1586 | 1.0455 to 1.0528 |
| ARM64 | 2 | standard-tools | 0.6746 to 0.7001 | 0.8907 to 0.8941 | 1.1010 to 1.1104 | 1.0167 to 1.0340 |
| ARM64 | 2 | enhanced-tools | 0.6671 to 0.6845 | 0.9148 to 0.9231 | 1.0601 to 1.0971 | 1.0250 to 1.0263 |
| ARM64 | 2 | responses-sse | 0.7029 to 0.7182 | 0.9048 to 0.9126 | 1.0698 to 1.1024 | 1.0207 to 1.0280 |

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
| x64 | 40 | 0 | 0 | 3 | 0 |
| ARM64 | 42 | 0 | 0 | 1 | 0 |

All six earlier open metrics now fall within limits with valid controls,
including x64 Chat CPU and Responses SSE p99. Four different controls
failed here. On x64 they cover Chat p99, standard tools p99 and Responses
JSON p95. Each candidate median improved on those metrics. On ARM64 the
enhanced short p99 control failed. The candidate medians there ranged
from 2.54 ms faster to 0.58 ms slower. Keep all four decisions open.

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
| chat-json | Rate | 1.0317 | 1.1039 to 1.1176 | +28.1 to +31.8 | Within |
| chat-json | CPU | 1.0277 | 0.8864 to 0.9012 | -0.735 to -0.624 | Within |
| chat-json | Peak | 1.0232 | 0.9495 to 0.9706 | -18.1 to -10.3 | Within |
| chat-json | p50 | 1.0370 | 0.8778 to 0.8968 | -1.65 to -1.41 | Within |
| chat-json | p95 | 1.0237 | 0.9025 to 0.9074 | -2.42 to -1.95 | Within |
| chat-json | p99 | 1.0636 | 0.8983 to 0.9962 | -3.81 to -0.286 | Control failed |
| standard-short | Rate | 1.0244 | 1.0423 to 1.0800 | +5.21 to +8.99 | Within |
| standard-short | CPU | 1.0218 | 0.8495 to 0.9026 | -1.56 to -0.951 | Within |
| standard-short | Peak | 1.0163 | 0.9486 to 0.9781 | -18.2 to -7.6 | Within |
| standard-short | p50 | 1.0197 | 0.9233 to 0.9586 | -2.66 to -1.31 | Within |
| standard-short | p95 | 1.0405 | 0.9087 to 0.9380 | -4.27 to -2.42 | Within |
| standard-short | p99 | 1.0049 | 0.9376 to 0.9564 | -3.01 to -2.09 | Within |
| enhanced-short | Rate | 1.0140 | 1.0479 to 1.0857 | +5.7 to +9.71 | Within |
| enhanced-short | CPU | 1.0112 | 0.8144 to 0.8270 | -2.85 to -1.96 | Within |
| enhanced-short | Peak | 1.0149 | 0.9510 to 0.9849 | -17.1 to -5.22 | Within |
| enhanced-short | p50 | 1.0199 | 0.9290 to 0.9606 | -2.45 to -1.27 | Within |
| enhanced-short | p95 | 1.0314 | 0.9125 to 0.9549 | -4.16 to -1.64 | Within |
| enhanced-short | p99 | 1.0424 | 0.9524 to 0.9851 | -3.08 to -0.782 | Within |
| standard-tools | Rate | 1.0194 | 1.0420 to 1.0525 | +5.06 to +6.12 | Within |
| standard-tools | CPU | 1.0276 | 0.8741 to 0.9242 | -1.28 to -0.702 | Within |
| standard-tools | Peak | 1.0123 | 0.9484 to 0.9744 | -18.4 to -9.12 | Within |
| standard-tools | p50 | 1.0157 | 0.9458 to 0.9628 | -1.81 to -1.17 | Within |
| standard-tools | p95 | 1.0364 | 0.9131 to 0.9555 | -3.37 to -1.71 | Within |
| standard-tools | p99 | 1.0538 | 0.9417 to 0.9673 | -3.02 to -1.71 | Control failed |
| enhanced-tools | Rate | 1.0251 | 1.0351 to 1.0563 | +4.37 to +6.55 | Within |
| enhanced-tools | CPU | 1.0157 | 0.8791 to 0.9309 | -1.23 to -0.641 | Within |
| enhanced-tools | Peak | 1.0173 | 0.9454 to 0.9679 | -19.5 to -11.4 | Within |
| enhanced-tools | p50 | 1.0216 | 0.9473 to 0.9724 | -1.76 to -0.864 | Within |
| enhanced-tools | p95 | 1.0294 | 0.9331 to 0.9593 | -2.75 to -2.03 | Within |
| enhanced-tools | p99 | 1.0396 | 0.9544 to 1.0160 | -2.18 to +0.794 | Within |
| responses-json | Rate | 1.0494 | 1.1720 to 1.2040 | +45.9 to +49.7 | Within |
| responses-json | CPU | 1.0282 | 0.7631 to 0.8263 | -1.85 to -1.2 | Within |
| responses-json | Peak | 1.0121 | 0.9588 to 0.9797 | -14.5 to -7.28 | Within |
| responses-json | p50 | 1.0384 | 0.7976 to 0.8398 | -3.06 to -2.23 | Within |
| responses-json | p95 | 1.0610 | 0.8095 to 0.8768 | -4.62 to -3.31 | Control failed |
| responses-json | p99 | 1.0330 | 0.8509 to 0.9464 | -5.24 to -2.41 | Within |
| responses-sse | Rate | 1.0172 | 1.0288 to 1.0677 | +3.66 to +8.03 | Within |
| responses-sse | CPU | 1.0189 | 0.9290 to 0.9375 | -0.631 to -0.543 | Within |
| responses-sse | Peak | 1.0252 | 0.9431 to 0.9718 | -20.2 to -9.8 | Within |
| responses-sse | p50 | 1.0190 | 0.9354 to 0.9737 | -2.14 to -0.832 | Within |
| responses-sse | p95 | 1.0332 | 0.9098 to 0.9588 | -3.48 to -1.59 | Within |
| responses-sse | p99 | 1.0339 | 0.9366 to 0.9829 | -3.16 to -0.85 | Within |
| process | Ready | 1.0048 | 0.9505 to 0.9558 | -96.3 to -88.7 | Within |

</details>

<details>
<summary>ARM64 measurements</summary>

| Case | Metric | Max control | Candidate ratio | Difference | Decision |
| --- | --- | ---: | --- | --- | --- |
| chat-json | Rate | 1.0129 | 1.0767 to 1.1259 | +14.1 to +24.5 | Within |
| chat-json | CPU | 1.0140 | 0.8590 to 0.8882 | -1.23 to -0.993 | Within |
| chat-json | Peak | 1.0182 | 0.9441 to 0.9557 | -20.8 to -16 | Within |
| chat-json | p50 | 1.0105 | 0.8830 to 0.9285 | -2.28 to -1.46 | Within |
| chat-json | p95 | 1.0408 | 0.8638 to 0.9230 | -3.7 to -1.99 | Within |
| chat-json | p99 | 1.0352 | 0.9961 to 1.0322 | -0.157 to +1.33 | Within |
| standard-short | Rate | 1.0164 | 1.0501 to 1.0694 | +4.95 to +6.95 | Within |
| standard-short | CPU | 1.0176 | 0.8657 to 0.8929 | -1.72 to -1.4 | Within |
| standard-short | Peak | 1.0153 | 0.9276 to 0.9515 | -27.2 to -18.1 | Within |
| standard-short | p50 | 1.0150 | 0.9323 to 0.9553 | -2.65 to -1.76 | Within |
| standard-short | p95 | 1.0342 | 0.9228 to 0.9441 | -3.51 to -2.62 | Within |
| standard-short | p99 | 1.0126 | 0.9773 to 0.9937 | -1.4 to -0.39 | Within |
| enhanced-short | Rate | 1.0182 | 1.0462 to 1.0587 | +4.88 to +5.75 | Within |
| enhanced-short | CPU | 1.0207 | 0.8224 to 0.8703 | -2.38 to -1.62 | Within |
| enhanced-short | Peak | 1.0304 | 0.9311 to 0.9878 | -25.2 to -4.38 | Within |
| enhanced-short | p50 | 1.0151 | 0.9420 to 0.9585 | -2.32 to -1.56 | Within |
| enhanced-short | p95 | 1.0229 | 0.9354 to 0.9462 | -3.09 to -2.35 | Within |
| enhanced-short | p99 | 1.0529 | 0.9564 to 1.0097 | -2.54 to +0.579 | Control failed |
| standard-tools | Rate | 1.0228 | 1.0420 to 1.0572 | +4.13 to +5.71 | Within |
| standard-tools | CPU | 1.0408 | 0.8718 to 0.8871 | -1.67 to -1.43 | Within |
| standard-tools | Peak | 1.0232 | 0.9394 to 0.9630 | -22.2 to -13.4 | Within |
| standard-tools | p50 | 1.0197 | 0.9501 to 0.9561 | -1.94 to -1.75 | Within |
| standard-tools | p95 | 1.0308 | 0.9370 to 0.9570 | -2.94 to -2 | Within |
| standard-tools | p99 | 1.0189 | 0.9668 to 0.9870 | -2.13 to -0.816 | Within |
| enhanced-tools | Rate | 1.0211 | 1.0291 to 1.0621 | +2.92 to +6.24 | Within |
| enhanced-tools | CPU | 1.0094 | 0.8496 to 0.9057 | -1.98 to -1.25 | Within |
| enhanced-tools | Peak | 1.0066 | 0.9346 to 0.9542 | -24.3 to -16.8 | Within |
| enhanced-tools | p50 | 1.0120 | 0.9430 to 0.9663 | -2.21 to -1.35 | Within |
| enhanced-tools | p95 | 1.0234 | 0.9248 to 0.9704 | -3.52 to -1.35 | Within |
| enhanced-tools | p99 | 1.0359 | 0.9459 to 0.9826 | -3.14 to -0.982 | Within |
| responses-json | Rate | 1.0218 | 1.0957 to 1.1225 | +19.2 to +24.3 | Within |
| responses-json | CPU | 1.0239 | 0.8371 to 0.8715 | -1.45 to -1.11 | Within |
| responses-json | Peak | 1.0131 | 0.9342 to 0.9755 | -24.3 to -8.9 | Within |
| responses-json | p50 | 1.0228 | 0.8855 to 0.9113 | -2.2 to -1.65 | Within |
| responses-json | p95 | 1.0121 | 0.8717 to 0.8842 | -3.57 to -3.08 | Within |
| responses-json | p99 | 1.0198 | 0.9972 to 1.0423 | -0.106 to +1.63 | Within |
| responses-sse | Rate | 1.0074 | 1.0418 to 1.0597 | +4.21 to +6.3 | Within |
| responses-sse | CPU | 1.0215 | 0.8819 to 0.8969 | -1.48 to -1.27 | Within |
| responses-sse | Peak | 1.0223 | 0.9431 to 0.9499 | -20.9 to -18 | Within |
| responses-sse | p50 | 1.0071 | 0.9415 to 0.9624 | -2.27 to -1.46 | Within |
| responses-sse | p95 | 1.0151 | 0.9394 to 0.9477 | -2.7 to -2.37 | Within |
| responses-sse | p99 | 1.0378 | 0.9827 to 1.0144 | -1.01 to +0.826 | Within |
| process | Ready | 1.0070 | 0.9602 to 0.9883 | -105 to -29.9 | Within |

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
Runtime CPU, GC heap and HTTP started samples appeared in 271 before
and 308 after. The connected count alone cannot identify each source.

The [index](dotnet11-filtered-mixed-extended.json) preserves every block,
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
python scripts/qualification/replay_stream.py --index /path/to/dotnet11-filtered-mixed-extended.json BLOCK.zip
```
