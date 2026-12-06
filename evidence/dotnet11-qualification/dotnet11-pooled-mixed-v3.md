# Mixed requests on Neoverse-V3 with pooled spend reads

**Both V3 hosts cleared the Responses SSE CPU limit against both
reference copies.** All rate and CPU checks passed. Of 43 decisions,
40 were within limits. Standard tools p99 split and the Chat and Responses
JSON p99 controls failed. All measured requests and charges reconciled.

The [mixed traffic run](https://github.com/nickna/Conduit/actions/runs/47585807803)
tests the managed Linux [Gateway candidate](https://github.com/nickna/Conduit/commit/6b52e14463b7320f76550f32ae9dd79d656bb7b5)
with pooled EF contexts for detached spend reads, the combined provider
and credential read, dynamic PGO
disabled and a Prometheus filter excluding the async profiler event source.
The reference is [Responses-corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097).
SDK and runtime versions are 11.0.100 / 11.0.0 and 10.0.404 / 10.0.15.
Other changes between the two builds include the EF spend projection.
This comparison cannot isolate a single cause. It exercises the online
request catalog. The separate batch paths and migration rollback require
their own evidence.

See the [pooled matrix](dotnet11-pooled-matrix.md),
[ordinary mixed run](dotnet11-pooled-mixed.md),
[previous mixed comparisons](dotnet11-integrated-mixed.md)
and [release decision](managed-release.md). No exception is granted here.

## Processor assignments

The [processor check](https://github.com/nickna/Conduit/blob/ba8640fa226633c96ec85fadac4de7d45111f520/scripts/qualification/check_processor.py)
requires native ARM64 and exactly one observed model, Neoverse-V3.
It runs before SDK setup, tests and measurement. GitHub marks mismatches
as failed jobs. The table retains every assignment across attempts.
We verified each receipt against GitHub's ZIP digest and step history.
For measured jobs we also matched the processor identification in the
bound topology. GitHub can show a retained success under a fresh job
link on retry. The index maps these links back to the original when
runner, start and end times, steps, checkout and outcome match. Each
actual assignment appears once below. Both independent control jobs
finished before either comparison started. No measured job was discarded.

| Attempt | Phase | Block | Observed model | Job | Assignment ZIP |
| ---: | --- | ---: | --- | --- | --- |
| 1 | control | 1 | Neoverse-N2 | [no measurement](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145880429508) | [receipt](https://github.com/nickna/Conduit/actions/runs/47585807803/artifacts/15960756046) |
| 1 | control | 2 | Neoverse-N2 | [no measurement](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145880429367) | [receipt](https://github.com/nickna/Conduit/actions/runs/47585807803/artifacts/15960591345) |
| 2 | control | 1 | Neoverse-V3 | [measured](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145881315840) | [receipt](https://github.com/nickna/Conduit/actions/runs/47585807803/artifacts/15960058289) |
| 2 | control | 2 | Neoverse-N2 | [no measurement](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145881316078) | [receipt](https://github.com/nickna/Conduit/actions/runs/47585807803/artifacts/15960372493) |
| 3 | comparison | 1 | Neoverse-V3 | [measured](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145901830479) | [receipt](https://github.com/nickna/Conduit/actions/runs/47585807803/artifacts/15964380091) |
| 3 | comparison | 2 | Neoverse-N2 | [no measurement](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145901830535) | [receipt](https://github.com/nickna/Conduit/actions/runs/47585807803/artifacts/15964310180) |
| 3 | control | 2 | Neoverse-V3 | [measured](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145889698795) | [receipt](https://github.com/nickna/Conduit/actions/runs/47585807803/artifacts/15962122330) |
| 4 | comparison | 2 | Neoverse-N2 | [no measurement](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145919432688) | [receipt](https://github.com/nickna/Conduit/actions/runs/47585807803/artifacts/15966116260) |
| 5 | comparison | 2 | Neoverse-N2 | [no measurement](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145919664764) | [receipt](https://github.com/nickna/Conduit/actions/runs/47585807803/artifacts/15965337562) |
| 6 | comparison | 2 | Neoverse-N2 | [no measurement](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145919878208) | [receipt](https://github.com/nickna/Conduit/actions/runs/47585807803/artifacts/15966045917) |
| 7 | comparison | 2 | Neoverse-N2 | [no measurement](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145920182712) | [receipt](https://github.com/nickna/Conduit/actions/runs/47585807803/artifacts/15966151595) |
| 8 | comparison | 2 | Neoverse-N2 | [no measurement](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145920466122) | [receipt](https://github.com/nickna/Conduit/actions/runs/47585807803/artifacts/15965892394) |
| 9 | comparison | 2 | Neoverse-V3 | [measured](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145920653520) | [receipt](https://github.com/nickna/Conduit/actions/runs/47585807803/artifacts/15965682672) |

## Primary result

The [protocol](../../scripts/qualification/README.md) selects validated
Chat JSON requests/s. Each host runs two byte-identical copies of the
reference, called fixed and copy. Only the comparison hosts also run the
candidate. Each ratio below is the median of twelve paired ratios on that host.
Both reference directions must be at most 1.05 on each host. The candidate
must reach at least 0.95 against each copy on both comparison hosts.

| Target | Host job | CPU model | Copy / fixed | Fixed / copy | Candidate / fixed | Candidate / copy |
| --- | --- | --- | ---: | ---: | ---: | ---: |
| ARM64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145881315840) | Neoverse-V3 | 1.0006 | 0.9994 | — | — |
| ARM64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145889698795) | Neoverse-V3 | 0.9954 | 1.0046 | — | — |
| ARM64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145901830479) | Neoverse-V3 | 1.0049 | 0.9951 | 1.1032 | 1.1154 |
| ARM64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145920653520) | Neoverse-V3 | 1.0488 | 0.9535 | 1.1513 | 1.1192 |

Across nine attempts, nine N2 assignments stopped before measurement.
The four V3 assignments ran two controls and two comparisons. Chat rate
improved by 10.3–15.1% against the reference copies. The largest primary
control ratio was 1.0488, just inside the 1.05 limit.

## Comparison with the first integrated run

The [earlier study](dotnet11-integrated-mixed.md) used the same
reference and 12 rotations. It compared the candidate on one N2 and
one V3 host. The [ARM64 repeat](dotnet11-integrated-mixed-arm64.md)
used the same Gateway source. This study restricts all four jobs to V3
and changes the spend read path. Keep the decisions independent.

Each ARM64 candidate publication contained 120 files. The Gateway
runtime configuration was byte-identical across all four publications.
The index records the individual changed file hashes. The harness
checkout used here adds only workflow and qualification files to the
tested source. It is also the product revision used in the ordinary
pooled study, whose ARM64 comparisons ran on N2.

Each cell spans four candidate/reference medians. The table includes
all rates and CPU measurements plus any other metric that lacked a
clear result within limits in either study.

| Target | Case | Metric | First integrated run | Pooled on V3 |
| --- | --- | --- | --- | --- |
| ARM64 | chat-json | Rate | 1.0396 to 1.0515, within | 1.1032 to 1.1513, within |
| ARM64 | chat-json | CPU | 0.9177 to 0.9509, within | 0.8417 to 0.8741, within |
| ARM64 | chat-json | p99 | 0.9780 to 1.0795, mixed | 0.9420 to 1.0378, control failed |
| ARM64 | standard-short | Rate | 1.0010 to 1.0207, within | 1.0363 to 1.0515, within |
| ARM64 | standard-short | CPU | 0.9049 to 1.0489, within | 0.9198 to 0.9521, within |
| ARM64 | enhanced-short | Rate | 1.0227 to 1.0420, within | 1.0161 to 1.0576, within |
| ARM64 | enhanced-short | CPU | 0.9081 to 0.9312, within | 0.8136 to 0.8662, within |
| ARM64 | enhanced-short | p99 | 0.9281 to 1.0579, mixed | 0.9057 to 0.9598, within |
| ARM64 | standard-tools | Rate | 1.0136 to 1.0509, within | 1.0256 to 1.0526, within |
| ARM64 | standard-tools | CPU | 0.9147 to 1.0564, mixed | 0.9247 to 0.9853, within |
| ARM64 | standard-tools | p99 | 0.9663 to 1.0203, control failed | 0.9229 to 1.0520, mixed |
| ARM64 | enhanced-tools | Rate | 1.0086 to 1.0447, within | 1.0435 to 1.0553, within |
| ARM64 | enhanced-tools | CPU | 0.8991 to 1.0115, within | 0.9477 to 0.9720, within |
| ARM64 | responses-json | Rate | 1.0743 to 1.0935, within | 1.1463 to 1.1634, within |
| ARM64 | responses-json | CPU | 0.8622 to 0.8965, within | 0.8074 to 0.8461, within |
| ARM64 | responses-json | p95 | 0.8808 to 0.9220, control failed | 0.8329 to 0.8648, within |
| ARM64 | responses-json | p99 | 0.9800 to 1.0273, within | 0.9261 to 0.9767, control failed |
| ARM64 | responses-sse | Rate | 1.0162 to 1.0387, within | 1.0319 to 1.0587, within |
| ARM64 | responses-sse | CPU | 0.8851 to 1.0741, mixed | 0.9291 to 0.9810, within |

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
| ARM64 | 1 | fixed | 1 | 1.3597 | 1.3014 | 1.0570 to 1.0966 | 0.6380 | 0.5925 | 0.8889 to 0.9250 |
| ARM64 | 1 | fixed | 2 | 1.2657 | 1.2654 | 1.0791 to 1.1608 | 0.6743 | 0.6192 | 0.8563 to 0.9106 |
| ARM64 | 1 | copy | 1 | 1.3546 | 1.2887 | 1.0477 to 1.1131 | 0.6274 | 0.6058 | 0.8516 to 0.9299 |
| ARM64 | 1 | copy | 2 | 1.2827 | 1.3152 | 1.0583 to 1.1498 | 0.6647 | 0.6019 | 0.8462 to 0.9138 |
| ARM64 | 2 | fixed | 1 | 1.3971 | 1.3068 | 1.0596 to 1.1587 | 0.6100 | 0.5812 | 0.8233 to 0.9447 |
| ARM64 | 2 | fixed | 2 | 1.3915 | 1.3017 | 1.0272 to 1.2483 | 0.6105 | 0.6163 | 0.8332 to 0.9487 |
| ARM64 | 2 | copy | 1 | 1.3264 | 1.3826 | 1.0063 to 1.1538 | 0.6524 | 0.5904 | 0.8623 to 0.9442 |
| ARM64 | 2 | copy | 2 | 1.2985 | 1.2125 | 1.0543 to 1.0771 | 0.6517 | 0.6375 | 0.8675 to 0.9498 |

Chat throughput rose in every listed pair. At position 1 the ratios
span 1.2657–1.3971. At positions 4–7 they span 1.0063–1.2483. CPU
savings narrowed later in the process. For Responses SSE the later
CPU medians are 0.9640–0.9983, down from 1.0849–1.0919 on the earlier
integrated V3 host. The later tools medians now range from 0.9723 to
1.0137. These subsets have no separate acceptance rule.

Earlier provider trials raised questions about CPU on ARM64. For tools and
Responses SSE, split the observations by process position to see what
the full median combines. Each cell spans two descriptive medians, one
against each copy on that host. Positions 1–3 have at most 2,300 earlier
requests and positions 4–7 have at least 3,400. Each case visits six of
the seven positions twice. These subsets have no separate control or
decision rule.

| Target | Host | Case | CPU 1–3 | CPU 4–7 | Rate 1–3 | Rate 4–7 |
| --- | ---: | --- | --- | --- | --- | --- |
| ARM64 | 1 | standard-tools | 0.6482 to 0.6504 | 0.9723 to 0.9739 | 1.0933 to 1.1198 | 1.0147 to 1.0242 |
| ARM64 | 1 | enhanced-tools | 0.6759 to 0.6766 | 0.9806 to 1.0137 | 1.0738 to 1.0773 | 1.0161 to 1.0211 |
| ARM64 | 1 | responses-sse | 0.6181 to 0.6433 | 0.9936 to 0.9983 | 1.1022 to 1.1174 | 1.0403 to 1.0496 |
| ARM64 | 2 | standard-tools | 0.6820 to 0.6852 | 0.9929 to 1.0055 | 1.0694 to 1.1000 | 1.0088 to 1.0167 |
| ARM64 | 2 | enhanced-tools | 0.6855 to 0.6994 | 0.9934 to 1.0008 | 1.1072 to 1.1302 | 1.0082 to 1.0239 |
| ARM64 | 2 | responses-sse | 0.6321 to 0.6582 | 0.9640 to 0.9810 | 1.1122 to 1.1328 | 1.0243 to 1.0461 |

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
| Pooled spend reads, PGO off, twelve | [1](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145901830479) | 0.9247–0.9544 | 0.9553–0.9600 | 0.9722–0.9810 |
| Pooled spend reads, PGO off, twelve | [2](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145920653520) | 0.9637–0.9853 | 0.9477–0.9720 | 0.9291–0.9613 |

Before spend pooling, all six Responses SSE CPU ratios on the three
V3 comparison hosts with dynamic PGO disabled exceeded 1.05. In the
first integrated study the candidate used an extra 0.449–0.504 CPU ms
per validated request. The pooled candidate used 0.124–0.490 ms less
than its reference copies. Its four ratios span 0.9291–0.9810. Standard
tools and enhanced tools also used less CPU on both hosts. This clears
the repeated CPU miss for this build and workload. Keep the earlier
results and recheck sustained traffic at the deployment mix.

The earlier filtered studies with PGO off ran their candidate comparisons
only on Neoverse-N2. Hosts, builds and process histories differ across
studies. These observations cannot isolate a runtime setting or predict
production utilization.

## Decisions by metric

ARM64 has 42 case metrics and one process readiness metric. Check
the 1.05 two-way copy limit separately for each metric. A failed control
leaves that metric undecided even when all candidate results point in one
direction. With valid controls, four in bounds means **Within**, four outside
means **Miss**, and any split is **Mixed**. A missing comparison leaves the
decision open. Controls and CPU models from one job cannot qualify another.

| Target | Within | Miss | Mixed | Control failed | No comparison |
| --- | ---: | ---: | ---: | ---: | ---: |
| ARM64 | 40 | 0 | 1 | 2 | 0 |

Standard tools p99 exceeded the allowance only against the first copy
on comparison host 2 (+2.15 ms, 1.0520). Its controls passed. The Chat
and Responses JSON p99 controls exceeded 1.05 (1.0816 and 1.0517).
Their candidate medians were within limits, but the controls leave
both tails undecided. Check tail latency under the deployment workload.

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
<summary>ARM64 measurements</summary>

| Case | Metric | Max control | Candidate ratio | Difference | Decision |
| --- | --- | ---: | --- | --- | --- |
| chat-json | Rate | 1.0488 | 1.1032 to 1.1513 | +36.3 to +52.2 | Within |
| chat-json | CPU | 1.0181 | 0.8417 to 0.8741 | -0.753 to -0.564 | Within |
| chat-json | Peak | 1.0033 | 0.9802 to 1.0035 | -7 to +1.2 | Within |
| chat-json | p50 | 1.0317 | 0.8648 to 0.8970 | -1.44 to -1.06 | Within |
| chat-json | p95 | 1.0364 | 0.8139 to 0.9196 | -3.12 to -1.22 | Within |
| chat-json | p99 | 1.0816 | 0.9420 to 1.0378 | -1.44 to +0.961 | Control failed |
| standard-short | Rate | 1.0068 | 1.0363 to 1.0515 | +4.56 to +6.6 | Within |
| standard-short | CPU | 1.0149 | 0.9198 to 0.9521 | -0.587 to -0.334 | Within |
| standard-short | Peak | 1.0077 | 0.9441 to 0.9733 | -21 to -9.8 | Within |
| standard-short | p50 | 1.0057 | 0.9502 to 0.9643 | -1.53 to -1.09 | Within |
| standard-short | p95 | 1.0095 | 0.9141 to 0.9538 | -3.13 to -1.59 | Within |
| standard-short | p99 | 1.0217 | 0.9532 to 0.9887 | -2.12 to -0.505 | Within |
| enhanced-short | Rate | 1.0223 | 1.0161 to 1.0576 | +2.11 to +7.26 | Within |
| enhanced-short | CPU | 1.0106 | 0.8136 to 0.8662 | -1.64 to -1.09 | Within |
| enhanced-short | Peak | 1.0124 | 0.9587 to 0.9913 | -15 to -3.11 | Within |
| enhanced-short | p50 | 1.0147 | 0.9471 to 0.9982 | -1.68 to -0.0518 | Within |
| enhanced-short | p95 | 1.0190 | 0.9184 to 0.9375 | -2.88 to -2.34 | Within |
| enhanced-short | p99 | 1.0317 | 0.9057 to 0.9598 | -4.5 to -1.77 | Within |
| standard-tools | Rate | 1.0150 | 1.0256 to 1.0526 | +3.33 to +6.44 | Within |
| standard-tools | CPU | 1.0195 | 0.9247 to 0.9853 | -0.557 to -0.102 | Within |
| standard-tools | Peak | 1.0068 | 0.9874 to 1.0088 | -4.66 to +3.12 | Within |
| standard-tools | p50 | 1.0208 | 0.9491 to 0.9755 | -1.63 to -0.752 | Within |
| standard-tools | p95 | 1.0173 | 0.9278 to 0.9644 | -2.7 to -1.23 | Within |
| standard-tools | p99 | 1.0399 | 0.9229 to 1.0520 | -3.65 to +2.15 | Mixed |
| enhanced-tools | Rate | 1.0124 | 1.0435 to 1.0553 | +5.53 to +6.84 | Within |
| enhanced-tools | CPU | 1.0112 | 0.9477 to 0.9720 | -0.368 to -0.195 | Within |
| enhanced-tools | Peak | 1.0169 | 0.9652 to 0.9862 | -12.9 to -5.08 | Within |
| enhanced-tools | p50 | 1.0159 | 0.9472 to 0.9622 | -1.66 to -1.16 | Within |
| enhanced-tools | p95 | 1.0224 | 0.9368 to 0.9597 | -2.49 to -1.44 | Within |
| enhanced-tools | p99 | 1.0447 | 0.9635 to 0.9802 | -1.65 to -0.91 | Within |
| responses-json | Rate | 1.0217 | 1.1463 to 1.1634 | +53 to +56.9 | Within |
| responses-json | CPU | 1.0215 | 0.8074 to 0.8461 | -0.905 to -0.71 | Within |
| responses-json | Peak | 1.0211 | 0.9914 to 1.0016 | -3.19 to +0.533 | Within |
| responses-json | p50 | 1.0206 | 0.8599 to 0.8736 | -1.48 to -1.33 | Within |
| responses-json | p95 | 1.0046 | 0.8329 to 0.8648 | -2.96 to -2.19 | Within |
| responses-json | p99 | 1.0517 | 0.9261 to 0.9767 | -2.51 to -0.534 | Control failed |
| responses-sse | Rate | 1.0147 | 1.0319 to 1.0587 | +4.1 to +7.36 | Within |
| responses-sse | CPU | 1.0197 | 0.9291 to 0.9810 | -0.49 to -0.124 | Within |
| responses-sse | Peak | 1.0244 | 0.9833 to 0.9946 | -6.14 to -1.88 | Within |
| responses-sse | p50 | 1.0138 | 0.9444 to 0.9652 | -1.77 to -1.07 | Within |
| responses-sse | p95 | 1.0307 | 0.9148 to 0.9545 | -3.13 to -1.6 | Within |
| responses-sse | p99 | 1.0306 | 0.9545 to 1.0047 | -2.01 to +0.193 | Within |
| process | Ready | 1.0011 | 1.0237 to 1.0445 | +35.1 to +66.8 | Within |

</details>

## Correctness and replay

All 10 arms across four jobs validated 92,400 calls each, including
warmups. Each store reconciled fully. Expected recorded cost, logs and
ledger debit agreed at 6.93000000 per arm and 69.30000000 across
924,000 calls. No holds, known indeterminate costs or missing known
charges remained in this workload. Cancellation accounting requires
the separate matrix.

All 168 candidate scrapes before measurement and 168 after reported
five connected event sources, managed memory and processor count.
Runtime CPU, GC heap and HTTP started samples appeared in 121 before
and 144 after. The connected count alone cannot identify each source.

The [index](dotnet11-pooled-mixed-v3.json) preserves every block,
including invalid controls, job and archive links, SHA-256 digests, process
order, per-run values and paired decisions. We checked archive digests,
source and published file bindings and runtime configuration. Replay
reproduced summaries, reconciliation and the recorded decisions. We
also checked process identity, the chronological sequence of warmups
and measurements, request counts, percentiles, rates and server CPU
from the individual windows.

For offline replay keep the original ZIPs and the LF files from
[harness `ba8640fa2`](https://github.com/nickna/Conduit/commit/ba8640fa226633c96ec85fadac4de7d45111f520).
From that checkout run the following with the saved index and one measured
block ZIP. Check the separate assignment ZIPs against the digests under
`processorAssignments` and compare their `processor.json` with each saved
receipt.

```sh
python scripts/qualification/replay_stream.py --index /path/to/dotnet11-pooled-mixed-v3.json BLOCK.zip
```
