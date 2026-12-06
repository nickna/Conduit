# Mixed requests with a private key for the read pool

**Chat JSON throughput cleared the limit on both targets.** Of 86
decisions, 83 were within the working limits. Two ARM64 p99 checks
split and one x64 p99 control failed. All rate and CPU decisions were
within limits. All ARM64 jobs in this study used Neoverse-N2.

The [mixed traffic run](https://github.com/nickna/Conduit/actions/runs/47598505492)
tests the managed Linux [Gateway candidate](https://github.com/nickna/Conduit/commit/4f333a6d6886411af1243c46863d04d9b4b26c32)
with pooled EF contexts for detached spend reads, the combined provider and
credential read, dynamic PGO disabled and the narrower Prometheus filter.

The reference is [Responses-corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097).
SDK and runtime versions are 11.0.100 / 11.0.0 and 10.0.404 / 10.0.15.
Other changes between the two builds include the EF spend projection.
This comparison cannot isolate a single cause. It exercises the online
request catalog. The separate batch paths and migration rollback require
their own evidence.

See the [broader matrix](dotnet11-isolated-matrix.md),
[previous mixed comparisons](dotnet11-pooled-mixed.md)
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
| x64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47598505492/job/145921094691) | Intel(R) Xeon(R) 6975P-C | 1.0129 | 0.9873 | — | — |
| x64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47598505492/job/145921094629) | AMD EPYC 9V45 96-Core Processor | 0.9865 | 1.0137 | — | — |
| x64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47598505492/job/145932856786) | AMD EPYC 9V74 80-Core Processor | 1.0017 | 0.9983 | 1.1749 | 1.1525 |
| x64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47598505492/job/145932856811) | Intel(R) Xeon(R) Platinum 8370C CPU @ 2.80GHz | 1.0102 | 0.9900 | 1.1602 | 1.1690 |
| ARM64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47598505492/job/145921094498) | Neoverse-N2 | 0.9986 | 1.0014 | — | — |
| ARM64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47598505492/job/145921094657) | Neoverse-N2 | 1.0009 | 0.9991 | — | — |
| ARM64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47598505492/job/145933069066) | Neoverse-N2 | 0.9866 | 1.0136 | 1.1321 | 1.1759 |
| ARM64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47598505492/job/145933069077) | Neoverse-N2 | 0.9970 | 1.0030 | 1.1186 | 1.1223 |

The four ratios span 1.1525–1.1749 on x64 and 1.1186–1.1759 on ARM64.
Both x64 comparison hosts gained throughput against both references,
one on AMD EPYC and one on Intel Xeon. Keep the two hosts separate.

## Comparison with the preceding pooled build

The [earlier study](dotnet11-pooled-mixed.md) used the same reference
and 12 rotations. The product now registers the EF read pool under a
private key. Both studies used ordinary processor assignments and ran
on separate hosts. Keep their decisions independent.

Each cell spans four candidate/reference medians. The table includes
all rates and CPU measurements plus any other metric that lacked a
clear result within limits in either study.

| Target | Case | Metric | Earlier pool | Private key |
| --- | --- | --- | --- | --- |
| x64 | chat-json | Rate | 1.1172 to 1.1901, within | 1.1525 to 1.1749, within |
| x64 | chat-json | CPU | 0.7999 to 0.8731, within | 0.7207 to 0.8262, within |
| x64 | chat-json | p99 | 0.9443 to 0.9999, control failed | 0.9723 to 1.0266, within |
| x64 | standard-short | Rate | 1.0347 to 1.0776, within | 1.0665 to 1.1017, within |
| x64 | standard-short | CPU | 0.8562 to 0.8901, within | 0.6955 to 0.8387, within |
| x64 | enhanced-short | Rate | 1.0624 to 1.0828, within | 1.0724 to 1.0993, within |
| x64 | enhanced-short | CPU | 0.7757 to 0.7956, within | 0.6668 to 0.7626, within |
| x64 | standard-tools | Rate | 1.0460 to 1.0709, within | 1.0610 to 1.0896, within |
| x64 | standard-tools | CPU | 0.8453 to 0.9094, within | 0.7000 to 0.8346, within |
| x64 | enhanced-tools | Rate | 1.0388 to 1.0585, within | 1.0849 to 1.1058, within |
| x64 | enhanced-tools | CPU | 0.8326 to 0.8817, within | 0.6894 to 0.7630, within |
| x64 | responses-json | Rate | 1.1932 to 1.2611, within | 1.2085 to 1.2912, within |
| x64 | responses-json | CPU | 0.7130 to 0.7761, within | 0.6639 to 0.7175, within |
| x64 | responses-json | p99 | 0.8953 to 0.9493, within | 0.9108 to 0.9750, control failed |
| x64 | responses-sse | Rate | 1.0468 to 1.0683, within | 1.0692 to 1.1007, within |
| x64 | responses-sse | CPU | 0.9097 to 0.9193, within | 0.7303 to 0.8039, within |
| ARM64 | chat-json | Rate | 1.1148 to 1.1618, within | 1.1186 to 1.1759, within |
| ARM64 | chat-json | CPU | 0.7982 to 0.8338, within | 0.7802 to 0.8316, within |
| ARM64 | chat-json | p99 | 0.9675 to 1.0533, mixed | 0.9729 to 1.0552, mixed |
| ARM64 | standard-short | Rate | 1.0483 to 1.0918, within | 1.0717 to 1.0837, within |
| ARM64 | standard-short | CPU | 0.8270 to 0.8611, within | 0.8056 to 0.8495, within |
| ARM64 | enhanced-short | Rate | 1.0646 to 1.0897, within | 1.0677 to 1.0884, within |
| ARM64 | enhanced-short | CPU | 0.8036 to 0.8190, within | 0.7897 to 0.8439, within |
| ARM64 | standard-tools | Rate | 1.0476 to 1.0762, within | 1.0464 to 1.0757, within |
| ARM64 | standard-tools | CPU | 0.8280 to 0.8580, within | 0.8061 to 0.8666, within |
| ARM64 | standard-tools | p99 | 0.9415 to 0.9948, control failed | 0.9651 to 1.0007, within |
| ARM64 | enhanced-tools | Rate | 1.0674 to 1.0824, within | 1.0626 to 1.0771, within |
| ARM64 | enhanced-tools | CPU | 0.8337 to 0.8511, within | 0.8418 to 0.8695, within |
| ARM64 | responses-json | Rate | 1.1545 to 1.1701, within | 1.1420 to 1.2181, within |
| ARM64 | responses-json | CPU | 0.7771 to 0.7965, within | 0.6961 to 0.7969, within |
| ARM64 | responses-json | p99 | 0.9834 to 1.0390, within | 0.9637 to 1.0706, mixed |
| ARM64 | responses-sse | Rate | 1.0624 to 1.0947, within | 1.0761 to 1.0879, within |
| ARM64 | responses-sse | CPU | 0.8075 to 0.8584, within | 0.8337 to 0.8654, within |
| ARM64 | responses-sse | p99 | 0.9675 to 1.0103, control failed | 0.9602 to 1.0082, within |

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
| x64 | 1 | fixed | 1 | 1.4348 | 1.4084 | 1.0441 to 1.1837 | 0.5801 | 0.5164 | 0.7057 to 0.8811 |
| x64 | 1 | fixed | 2 | 1.4064 | 1.3225 | 1.0892 to 1.1904 | 0.5794 | 0.5310 | 0.7014 to 0.7914 |
| x64 | 1 | copy | 1 | 1.4002 | 1.4650 | 1.0505 to 1.1839 | 0.5988 | 0.5099 | 0.6940 to 0.8680 |
| x64 | 1 | copy | 2 | 1.3931 | 1.3432 | 1.0142 to 1.1346 | 0.5691 | 0.5255 | 0.7303 to 0.8237 |
| x64 | 2 | fixed | 1 | 1.4131 | 1.4325 | 1.0549 to 1.1628 | 0.5998 | 0.5307 | 0.8515 to 0.9488 |
| x64 | 2 | fixed | 2 | 1.4679 | 1.4287 | 1.1309 to 1.1922 | 0.5800 | 0.5520 | 0.8183 to 0.8331 |
| x64 | 2 | copy | 1 | 1.4126 | 1.4308 | 1.0299 to 1.1845 | 0.5964 | 0.5427 | 0.8227 to 0.9858 |
| x64 | 2 | copy | 2 | 1.4251 | 1.3838 | 1.1123 to 1.1989 | 0.5975 | 0.5570 | 0.8191 to 0.8682 |
| ARM64 | 1 | fixed | 1 | 1.3823 | 1.1755 | 1.0672 to 1.2703 | 0.5960 | 0.7790 | 0.7213 to 0.8890 |
| ARM64 | 1 | fixed | 2 | 1.3828 | 1.2094 | 1.0548 to 1.0887 | 0.6032 | 0.6579 | 0.8250 to 0.9079 |
| ARM64 | 1 | copy | 1 | 1.3841 | 1.1747 | 1.1430 to 1.3156 | 0.5909 | 0.7703 | 0.7012 to 0.8196 |
| ARM64 | 1 | copy | 2 | 1.4139 | 1.1795 | 0.9098 to 1.1578 | 0.5813 | 0.7087 | 0.8192 to 1.0723 |
| ARM64 | 2 | fixed | 1 | 1.3426 | 1.1624 | 1.0842 to 1.1410 | 0.6179 | 0.6849 | 0.7937 to 0.8675 |
| ARM64 | 2 | fixed | 2 | 1.4225 | 1.1499 | 1.0786 to 1.1310 | 0.5761 | 0.7280 | 0.8266 to 0.8516 |
| ARM64 | 2 | copy | 1 | 1.3536 | 1.1772 | 1.0621 to 1.1520 | 0.6107 | 0.6527 | 0.8308 to 0.8732 |
| ARM64 | 2 | copy | 2 | 1.4250 | 1.1548 | 1.0624 to 1.1383 | 0.5759 | 0.7180 | 0.8174 to 0.8606 |

Chat rate improved by at least 34% at position 1 on both targets.
Later observations varied. On the first N2 host, the eighth rotation
served Chat last. Against the second reference copy, rate was 0.9098
and CPU was 1.0723. All other individual Chat pairs stayed inside
the rate and CPU bounds. Only the full medians determine the decisions.
CPU savings for the three streaming cases below narrowed later in the
process on both targets.

Earlier provider trials raised questions about CPU on ARM64. For tools and
Responses SSE, split the observations by process position to see what
the full median combines. Each cell spans two descriptive medians, one
against each copy on that host. Positions 1–3 have at most 2,300 earlier
requests and positions 4–7 have at least 3,400. Each case visits six of
the seven positions twice. These subsets have no separate control or
decision rule.

| Target | Host | Case | CPU 1–3 | CPU 4–7 | Rate 1–3 | Rate 4–7 |
| --- | ---: | --- | --- | --- | --- | --- |
| x64 | 1 | standard-tools | 0.5804 to 0.6014 | 0.7618 to 0.7702 | 1.1729 to 1.2102 | 1.0529 to 1.0659 |
| x64 | 1 | enhanced-tools | 0.5895 to 0.6035 | 0.7569 to 0.7655 | 1.1506 to 1.1599 | 1.0631 to 1.0847 |
| x64 | 1 | responses-sse | 0.5362 to 0.5421 | 0.7481 to 0.7544 | 1.1742 to 1.2039 | 1.0523 to 1.0700 |
| x64 | 2 | standard-tools | 0.6121 to 0.6204 | 0.8689 to 0.8835 | 1.2136 to 1.2424 | 1.0555 to 1.0567 |
| x64 | 2 | enhanced-tools | 0.6293 to 0.6531 | 0.8302 to 0.8349 | 1.1804 to 1.2040 | 1.0674 to 1.0721 |
| x64 | 2 | responses-sse | 0.5853 to 0.5868 | 0.8507 to 0.8703 | 1.1936 to 1.2188 | 1.0581 to 1.0653 |
| ARM64 | 1 | standard-tools | 0.6605 to 0.6607 | 0.8505 to 0.8621 | 1.1192 to 1.1302 | 1.0483 to 1.0586 |
| ARM64 | 1 | enhanced-tools | 0.6346 to 0.6410 | 0.8589 to 0.8759 | 1.1445 to 1.1488 | 1.0417 to 1.0517 |
| ARM64 | 1 | responses-sse | 0.6264 to 0.6607 | 0.8476 to 0.8759 | 1.1456 to 1.1795 | 1.0618 to 1.0647 |
| ARM64 | 2 | standard-tools | 0.6514 to 0.6552 | 0.8785 to 0.8847 | 1.1370 to 1.1378 | 1.0302 to 1.0627 |
| ARM64 | 2 | enhanced-tools | 0.6569 to 0.6739 | 0.8892 to 0.8976 | 1.1043 to 1.1197 | 1.0390 to 1.0589 |
| ARM64 | 2 | responses-sse | 0.6748 to 0.6850 | 0.8712 to 0.8782 | 1.1150 to 1.1240 | 1.0774 to 1.0811 |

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
| [Pooled, PGO off, twelve](dotnet11-pooled-mixed-v3.md) | [1](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145901830479) | 0.9247–0.9544 | 0.9553–0.9600 | 0.9722–0.9810 |
| [Pooled, PGO off, twelve](dotnet11-pooled-mixed-v3.md) | [2](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145920653520) | 0.9637–0.9853 | 0.9477–0.9720 | 0.9291–0.9613 |

The V3 rows are historical. With dynamic PGO off, all six Responses
SSE ratios on the three earlier V3 hosts without pooled spend reads
exceeded 1.05. All four ratios on the first two pooled V3 hosts were
within limits. This N2 study cannot confirm that result on V3 after
the private key change.

See the [independent V3 study](dotnet11-isolated-mixed-v3.md) on this
same checkout. It selects the CPU model before measurement.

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
| ARM64 | 41 | 0 | 2 | 0 | 0 |

ARM64 Chat p99 split here, in the [first integrated study](dotnet11-integrated-mixed.md)
and in the preceding pooled study.
The first comparison host met the allowance against both copies. The
second missed against both (+2.16 and +2.08 ms). ARM64 Responses JSON
p99 also split, with one excess on the second host (+2.62 ms). Check
both tails on the intended deployment hardware.

The x64 Chat p99 control passed this time, and all four comparisons
were within limits. This does not settle the separate 100-request p95
signal in the [broader matrix](dotnet11-isolated-matrix.md). For x64
Responses JSON p99 the identical references disagreed (1.0652).
That metric remains open despite lower candidate medians. The earlier
ARM64 standard tools and Responses SSE p99 controls now pass, with
all corresponding candidate comparisons within limits.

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
| chat-json | Rate | 1.0137 | 1.1525 to 1.1749 | +30.2 to +42.9 | Within |
| chat-json | CPU | 1.0249 | 0.7207 to 0.8262 | -1.89 to -1.48 | Within |
| chat-json | Peak | 1.0118 | 0.9761 to 1.0038 | -8.62 to +1.22 | Within |
| chat-json | p50 | 1.0115 | 0.8381 to 0.8455 | -3.13 to -2.26 | Within |
| chat-json | p95 | 1.0367 | 0.8442 to 0.9037 | -3.88 to -3.43 | Within |
| chat-json | p99 | 1.0336 | 0.9723 to 1.0266 | -1.48 to +1.31 | Within |
| standard-short | Rate | 1.0220 | 1.0665 to 1.1017 | +7.14 to +11.4 | Within |
| standard-short | CPU | 1.0135 | 0.6955 to 0.8387 | -3.22 to -2 | Within |
| standard-short | Peak | 1.0173 | 0.9678 to 0.9808 | -11.8 to -6.86 | Within |
| standard-short | p50 | 1.0233 | 0.9099 to 0.9378 | -3.12 to -2.04 | Within |
| standard-short | p95 | 1.0264 | 0.8818 to 0.9072 | -5.95 to -3.74 | Within |
| standard-short | p99 | 1.0240 | 0.9186 to 1.0061 | -5.65 to +0.406 | Within |
| enhanced-short | Rate | 1.0168 | 1.0724 to 1.0993 | +8.26 to +11.2 | Within |
| enhanced-short | CPU | 1.0092 | 0.6668 to 0.7626 | -4.78 to -3.61 | Within |
| enhanced-short | Peak | 1.0050 | 0.9648 to 0.9826 | -12.4 to -6.14 | Within |
| enhanced-short | p50 | 1.0174 | 0.9108 to 0.9368 | -3.48 to -2.12 | Within |
| enhanced-short | p95 | 1.0165 | 0.8586 to 0.9209 | -7.25 to -3.64 | Within |
| enhanced-short | p99 | 1.0364 | 0.9298 to 0.9831 | -4.6 to -0.921 | Within |
| standard-tools | Rate | 1.0104 | 1.0610 to 1.0896 | +7.16 to +9.54 | Within |
| standard-tools | CPU | 1.0228 | 0.7000 to 0.8346 | -3.27 to -2.13 | Within |
| standard-tools | Peak | 1.0132 | 0.9661 to 0.9796 | -12 to -7.17 | Within |
| standard-tools | p50 | 1.0093 | 0.9255 to 0.9457 | -3.01 to -1.82 | Within |
| standard-tools | p95 | 1.0309 | 0.9030 to 0.9171 | -4.69 to -3.51 | Within |
| standard-tools | p99 | 1.0420 | 0.9440 to 0.9841 | -3.96 to -0.84 | Within |
| enhanced-tools | Rate | 1.0130 | 1.0849 to 1.1058 | +8.2 to +12 | Within |
| enhanced-tools | CPU | 1.0251 | 0.6894 to 0.7630 | -3.5 to -2.75 | Within |
| enhanced-tools | Peak | 1.0216 | 0.9630 to 0.9939 | -12.9 to -2.14 | Within |
| enhanced-tools | p50 | 1.0211 | 0.9049 to 0.9244 | -3.55 to -2.53 | Within |
| enhanced-tools | p95 | 1.0124 | 0.8512 to 0.8985 | -6.44 to -4.44 | Within |
| enhanced-tools | p99 | 1.0279 | 0.9583 to 0.9856 | -3.01 to -1.02 | Within |
| responses-json | Rate | 1.0373 | 1.2085 to 1.2912 | +42.4 to +54 | Within |
| responses-json | CPU | 1.0343 | 0.6639 to 0.7175 | -3.29 to -2.32 | Within |
| responses-json | Peak | 1.0094 | 0.9573 to 0.9874 | -14.7 to -4.52 | Within |
| responses-json | p50 | 1.0299 | 0.7706 to 0.8340 | -4.67 to -2.41 | Within |
| responses-json | p95 | 1.0386 | 0.7623 to 0.8349 | -7.75 to -3.62 | Within |
| responses-json | p99 | 1.0652 | 0.9108 to 0.9750 | -4.38 to -1.28 | Control failed |
| responses-sse | Rate | 1.0139 | 1.0692 to 1.1007 | +8.07 to +9.92 | Within |
| responses-sse | CPU | 1.0078 | 0.7303 to 0.8039 | -2.59 to -2.3 | Within |
| responses-sse | Peak | 1.0171 | 0.9442 to 0.9853 | -20.5 to -5.27 | Within |
| responses-sse | p50 | 1.0094 | 0.9110 to 0.9313 | -3.47 to -2.3 | Within |
| responses-sse | p95 | 1.0198 | 0.8899 to 0.9201 | -5.27 to -3.5 | Within |
| responses-sse | p99 | 1.0461 | 0.9534 to 0.9758 | -2.58 to -1.59 | Within |
| process | Ready | 1.0053 | 1.0020 to 1.0209 | +5.44 to +46.4 | Within |

</details>

<details>
<summary>ARM64 measurements</summary>

| Case | Metric | Max control | Candidate ratio | Difference | Decision |
| --- | --- | ---: | --- | --- | --- |
| chat-json | Rate | 1.0136 | 1.1186 to 1.1759 | +22.3 to +31.5 | Within |
| chat-json | CPU | 1.0217 | 0.7802 to 0.8316 | -2.06 to -1.39 | Within |
| chat-json | Peak | 1.0137 | 0.9715 to 0.9870 | -10.5 to -4.71 | Within |
| chat-json | p50 | 1.0149 | 0.8595 to 0.8858 | -2.8 to -2.14 | Within |
| chat-json | p95 | 1.0248 | 0.8227 to 0.8875 | -4.84 to -2.88 | Within |
| chat-json | p99 | 1.0160 | 0.9729 to 1.0552 | -1.17 to +2.16 | Mixed |
| standard-short | Rate | 1.0070 | 1.0717 to 1.0837 | +7.24 to +8.42 | Within |
| standard-short | CPU | 1.0045 | 0.8056 to 0.8495 | -2.56 to -1.85 | Within |
| standard-short | Peak | 1.0150 | 0.9587 to 1.0041 | -15.1 to +1.49 | Within |
| standard-short | p50 | 1.0103 | 0.9222 to 0.9316 | -3.02 to -2.63 | Within |
| standard-short | p95 | 1.0102 | 0.9228 to 0.9282 | -3.44 to -3.21 | Within |
| standard-short | p99 | 1.0217 | 0.9545 to 0.9967 | -2.88 to -0.181 | Within |
| enhanced-short | Rate | 1.0040 | 1.0677 to 1.0884 | +6.97 to +8.41 | Within |
| enhanced-short | CPU | 1.0108 | 0.7897 to 0.8439 | -3.12 to -1.93 | Within |
| enhanced-short | Peak | 1.0102 | 0.9584 to 0.9710 | -15.6 to -10.5 | Within |
| enhanced-short | p50 | 1.0028 | 0.9235 to 0.9371 | -3.13 to -2.37 | Within |
| enhanced-short | p95 | 1.0054 | 0.9021 to 0.9165 | -4.51 to -3.72 | Within |
| enhanced-short | p99 | 1.0237 | 0.9400 to 0.9920 | -3.59 to -0.442 | Within |
| standard-tools | Rate | 1.0074 | 1.0464 to 1.0757 | +4.85 to +7.5 | Within |
| standard-tools | CPU | 1.0140 | 0.8061 to 0.8666 | -2.91 to -1.63 | Within |
| standard-tools | Peak | 1.0166 | 0.9747 to 0.9970 | -9.33 to -1.08 | Within |
| standard-tools | p50 | 1.0132 | 0.9351 to 0.9593 | -2.67 to -1.49 | Within |
| standard-tools | p95 | 1.0218 | 0.9074 to 0.9348 | -4.17 to -2.88 | Within |
| standard-tools | p99 | 1.0095 | 0.9651 to 1.0007 | -2.13 to +0.0402 | Within |
| enhanced-tools | Rate | 1.0069 | 1.0626 to 1.0771 | +6.51 to +7.92 | Within |
| enhanced-tools | CPU | 1.0086 | 0.8418 to 0.8695 | -2.24 to -1.6 | Within |
| enhanced-tools | Peak | 1.0179 | 0.9514 to 0.9862 | -18.1 to -4.94 | Within |
| enhanced-tools | p50 | 1.0047 | 0.9270 to 0.9409 | -2.8 to -2.22 | Within |
| enhanced-tools | p95 | 1.0195 | 0.9095 to 0.9447 | -4.02 to -2.55 | Within |
| enhanced-tools | p99 | 1.0267 | 0.9611 to 1.0065 | -2.3 to +0.411 | Within |
| responses-json | Rate | 1.0150 | 1.1420 to 1.2181 | +28.7 to +38.1 | Within |
| responses-json | CPU | 1.0142 | 0.6961 to 0.7969 | -3.22 to -1.77 | Within |
| responses-json | Peak | 1.0167 | 0.9685 to 0.9938 | -11.9 to -2.24 | Within |
| responses-json | p50 | 1.0123 | 0.8282 to 0.8746 | -3.45 to -2.24 | Within |
| responses-json | p95 | 1.0252 | 0.7985 to 0.8327 | -6.48 to -4.38 | Within |
| responses-json | p99 | 1.0231 | 0.9637 to 1.0706 | -2.12 to +2.62 | Mixed |
| responses-sse | Rate | 1.0057 | 1.0761 to 1.0879 | +7.78 to +9.25 | Within |
| responses-sse | CPU | 1.0204 | 0.8337 to 0.8654 | -2.17 to -1.59 | Within |
| responses-sse | Peak | 1.0162 | 0.9593 to 0.9792 | -15.1 to -7.57 | Within |
| responses-sse | p50 | 1.0095 | 0.9170 to 0.9278 | -3.06 to -2.76 | Within |
| responses-sse | p95 | 1.0125 | 0.9054 to 0.9321 | -4.13 to -3.06 | Within |
| responses-sse | p99 | 1.0210 | 0.9602 to 1.0082 | -2.27 to +0.491 | Within |
| process | Ready | 1.0173 | 1.0192 to 1.0376 | +51 to +95.9 | Within |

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
Runtime CPU, GC heap and HTTP started samples appeared in 272 before
and 316 after. The connected count alone cannot identify each source.

The [index](dotnet11-isolated-mixed.json) preserves every block,
including invalid controls, job and archive links, SHA-256 digests, process
order, per-run values and paired decisions. We checked archive digests,
source and published file bindings and runtime configuration. Replay
reproduced summaries, reconciliation and the recorded decisions. We
also checked process identity, the chronological sequence of warmups
and measurements, request counts, percentiles, rates and server CPU
from the individual windows.

For offline replay keep the original ZIPs and the LF files from
[harness `4f333a6d6`](https://github.com/nickna/Conduit/commit/4f333a6d6886411af1243c46863d04d9b4b26c32).
From that checkout run the following with the saved index and one archive.

```sh
python scripts/qualification/replay_stream.py --index /path/to/dotnet11-isolated-mixed.json BLOCK.zip
```
