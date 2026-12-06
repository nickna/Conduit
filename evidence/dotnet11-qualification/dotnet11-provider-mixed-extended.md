# Twelve rotations of mixed Gateway traffic

**Both targets met all seven throughput limits across 12 rotations.**
There were no repeated misses across both comparison hosts. On ARM64,
standard tools and Responses SSE still warrant CPU checks under sustained
traffic. Three timing measures lacked reliable controls. Preserve the
earlier six-rotation results alongside this extension.

The [mixed traffic run](https://github.com/nickna/Conduit/actions/runs/47544454593)
tests the managed Linux [Gateway candidate](https://github.com/nickna/Conduit/commit/3db56e803c7b3d2898f32ee41c520f4c28a63cba)
with dynamic PGO disabled and a combined provider and credential read.
The reference is [Responses-corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097).
SDK and runtime versions are 11.0.100 / 11.0.0 and 10.0.404 / 10.0.15.
Other changes between the two builds include the EF spend projection.
This comparison cannot isolate a single cause.

See the [broader matrix](dotnet11-provider-matrix.md),
[previous mixed comparisons](dotnet11-tiered-pgo-mixed.md)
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
| x64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47544454593/job/145749821185) | AMD EPYC 9V74 80-Core Processor | 1.0123 | 0.9879 | — | — |
| x64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47544454593/job/145749820996) | AMD EPYC 9V74 80-Core Processor | 0.9930 | 1.0070 | — | — |
| x64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47544454593/job/145763757742) | AMD EPYC 9V74 80-Core Processor | 1.0116 | 0.9885 | 1.0908 | 1.0872 |
| x64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47544454593/job/145763757687) | AMD EPYC 7763 64-Core Processor | 0.9756 | 1.0250 | 1.0888 | 1.0914 |
| ARM64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47544454593/job/145749821130) | Neoverse-V3 | 1.0004 | 0.9996 | — | — |
| ARM64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47544454593/job/145749821234) | Neoverse-N2 | 1.0025 | 0.9975 | — | — |
| ARM64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47544454593/job/145763788876) | Neoverse-N2 | 0.9879 | 1.0122 | 1.0519 | 1.0570 |
| ARM64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47544454593/job/145763788872) | Neoverse-V3 | 1.0116 | 0.9885 | 1.0784 | 1.0347 |

Chat gained 17.8–21.6 requests/s on x64 and 10.9–26.0 on ARM64.
CPU fell by 1.03–1.21 ms and 0.073–0.481 ms per request respectively.
The x64 comparisons now cover two EPYC models. The earlier study used
Xeon comparison hosts. The ARM64 trials each included N2 and V3.

## Comparison with six rotations

The [earlier study](dotnet11-provider-mixed.md) used the same reference
and the combined provider read with dynamic PGO disabled. The only product
change since then is a contract type forwarder. Product sources match
[`923e387f1`](https://github.com/nickna/Conduit/commit/923e387f14f61927b8432c0ab68936db013e2943).
The test and qualification files also changed since the earlier study.
The trial uses new hosts and longer blocks. Keep both sets of decisions.
Each cell spans candidate/reference medians within its own study.

| Target | Case | Metric | Six rotations | Twelve rotations |
| --- | --- | --- | --- | --- |
| x64 | chat-json | Rate | 1.0841 to 1.0986, within | 1.0872 to 1.0914, within |
| x64 | chat-json | CPU | 0.9117 to 0.9585, within | 0.8357 to 0.8711, within |
| x64 | standard-short | Rate | 1.0255 to 1.0415, within | 1.0319 to 1.0659, within |
| x64 | standard-short | CPU | 0.8819 to 0.9395, within | 0.7865 to 0.8107, within |
| x64 | enhanced-short | Rate | 1.0480 to 1.0630, within | 1.0406 to 1.0865, within |
| x64 | enhanced-short | CPU | 0.8433 to 0.8712, within | 0.7143 to 0.7654, within |
| x64 | standard-tools | Rate | 1.0111 to 1.0410, within | 1.0481 to 1.0713, within |
| x64 | standard-tools | CPU | 0.8936 to 0.9809, within | 0.7673 to 0.7966, within |
| x64 | enhanced-tools | Rate | 1.0224 to 1.0492, within | 1.0344 to 1.0686, within |
| x64 | enhanced-tools | CPU | 0.9163 to 0.9467, within | 0.7564 to 0.8124, within |
| x64 | responses-json | Rate | 1.1312 to 1.1844, within | 1.1337 to 1.2002, within |
| x64 | responses-json | CPU | 0.8226 to 0.8591, within | 0.7393 to 0.7754, within |
| x64 | responses-sse | Rate | 1.0082 to 1.0540, within | 1.0419 to 1.0443, within |
| x64 | responses-sse | CPU | 0.9820 to 1.0071, within | 0.8175 to 0.8418, within |
| ARM64 | chat-json | Rate | 1.0320 to 1.1793, within | 1.0347 to 1.0784, within |
| ARM64 | chat-json | CPU | 0.8136 to 0.9851, within | 0.9402 to 0.9842, within |
| ARM64 | standard-short | Rate | 0.9971 to 1.0896, within | 1.0072 to 1.0420, within |
| ARM64 | standard-short | CPU | 0.8624 to 1.0502, mixed | 0.9346 to 1.0452, within |
| ARM64 | enhanced-short | Rate | 1.0245 to 1.0623, within | 1.0245 to 1.0347, within |
| ARM64 | enhanced-short | CPU | 0.8629 to 1.0022, within | 0.8952 to 1.0419, within |
| ARM64 | standard-tools | Rate | 1.0048 to 1.0758, within | 1.0180 to 1.0295, within |
| ARM64 | standard-tools | CPU | 0.8683 to 1.0801, control failed | 0.9365 to 1.0505, mixed |
| ARM64 | enhanced-tools | Rate | 1.0035 to 1.0715, within | 0.9987 to 1.0277, within |
| ARM64 | enhanced-tools | CPU | 0.8634 to 1.1230, mixed | 0.9279 to 1.0398, within |
| ARM64 | responses-json | Rate | 1.0437 to 1.1614, within | 1.0475 to 1.0804, within |
| ARM64 | responses-json | CPU | 0.8379 to 0.9480, within | 0.8833 to 0.9448, within |
| ARM64 | responses-sse | Rate | 1.0099 to 1.0964, within | 1.0230 to 1.0364, within |
| ARM64 | responses-sse | CPU | 0.8707 to 1.0842, mixed | 0.9329 to 1.0582, mixed |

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
| x64 | 1 | fixed | 1 | 1.3600 | 1.2587 | 1.0217 to 1.1142 | 0.6272 | 0.5999 | 0.8198 to 0.9335 |
| x64 | 1 | fixed | 2 | 1.0728 | 1.3441 | 0.9395 to 1.1199 | 0.7806 | 0.5672 | 0.8610 to 1.0323 |
| x64 | 1 | copy | 1 | 1.3010 | 1.4550 | 1.0190 to 1.1490 | 0.6589 | 0.5110 | 0.7822 to 0.9293 |
| x64 | 1 | copy | 2 | 1.0631 | 1.2735 | 0.8990 to 1.1200 | 0.7932 | 0.5926 | 0.8181 to 1.0431 |
| x64 | 2 | fixed | 1 | 1.1826 | 1.2485 | 0.9901 to 1.0921 | 0.7380 | 0.6265 | 0.8354 to 0.9995 |
| x64 | 2 | fixed | 2 | 1.3308 | 1.1937 | 1.0453 to 1.1042 | 0.6392 | 0.6641 | 0.8595 to 0.9099 |
| x64 | 2 | copy | 1 | 1.2141 | 1.3006 | 1.0138 to 1.0933 | 0.7090 | 0.6001 | 0.8701 to 0.9581 |
| x64 | 2 | copy | 2 | 1.3291 | 1.2687 | 1.0726 to 1.0937 | 0.6377 | 0.6327 | 0.8387 to 0.9161 |
| ARM64 | 1 | fixed | 1 | 1.2693 | 1.1191 | 1.0192 to 1.0571 | 0.6877 | 0.7393 | 0.9419 to 0.9533 |
| ARM64 | 1 | fixed | 2 | 1.3219 | 1.0931 | 1.0160 to 1.0938 | 0.6656 | 0.8227 | 0.8919 to 1.0059 |
| ARM64 | 1 | copy | 1 | 1.2842 | 1.0999 | 1.0207 to 1.0624 | 0.6823 | 0.7660 | 0.9163 to 0.9522 |
| ARM64 | 1 | copy | 2 | 1.3450 | 1.1149 | 0.9990 to 1.0442 | 0.6520 | 0.7785 | 0.9516 to 0.9870 |
| ARM64 | 2 | fixed | 1 | 1.3045 | 1.1573 | 0.9888 to 1.0885 | 0.6957 | 0.7086 | 0.8927 to 1.0395 |
| ARM64 | 2 | fixed | 2 | 1.2623 | 1.2934 | 0.9861 to 1.0784 | 0.7401 | 0.6476 | 1.0044 to 1.0434 |
| ARM64 | 2 | copy | 1 | 1.3123 | 1.1496 | 0.9968 to 1.0339 | 0.6923 | 0.7119 | 0.9681 to 1.0420 |
| ARM64 | 2 | copy | 2 | 1.2718 | 1.1685 | 1.0075 to 1.0426 | 0.7539 | 0.7065 | 0.9821 to 1.0385 |

Chat was faster than both copies in positions 1 and 3 on every host
in both cycles. Gains were smaller after more traffic. In cycle 2 on
the first x64 host, Chat in position 7 fell below the floor relative
to each copy, reaching 0.899. The decision includes that observation.

The previous study raised questions about CPU on ARM64. For tools and
Responses SSE, split the observations by process position to see what
the full median combines. Each cell spans two descriptive medians, one
against each copy on that host. Positions 1–3 have at most 2,300 earlier
requests and positions 4–7 have at least 3,400. Each case visits six of
the seven positions twice. These subsets have no separate control or
decision rule.

| Target | Host | Case | CPU 1–3 | CPU 4–7 | Rate 1–3 | Rate 4–7 |
| --- | ---: | --- | --- | --- | --- | --- |
| x64 | 1 | standard-tools | 0.6322 to 0.6392 | 0.8168 to 0.8353 | 1.1487 to 1.1659 | 1.0378 to 1.0558 |
| x64 | 1 | enhanced-tools | 0.6627 to 0.6944 | 0.8345 to 0.8753 | 1.1294 to 1.1380 | 0.9927 to 1.0524 |
| x64 | 1 | responses-sse | 0.5800 to 0.5929 | 0.8563 to 0.8709 | 1.1568 to 1.1811 | 1.0247 to 1.0294 |
| x64 | 2 | standard-tools | 0.6410 to 0.6543 | 0.8556 to 0.8597 | 1.1515 to 1.1722 | 1.0110 to 1.0160 |
| x64 | 2 | enhanced-tools | 0.6327 to 0.6443 | 0.8365 to 0.8469 | 1.1593 to 1.1780 | 1.0025 to 1.0098 |
| x64 | 2 | responses-sse | 0.5818 to 0.5898 | 0.8423 to 0.8529 | 1.1411 to 1.1746 | 1.0337 to 1.0370 |
| ARM64 | 1 | standard-tools | 0.7255 to 0.7387 | 0.9444 to 0.9534 | 1.0884 to 1.0912 | 1.0119 to 1.0221 |
| ARM64 | 1 | enhanced-tools | 0.7045 to 0.7211 | 0.9337 to 0.9400 | 1.0990 to 1.1261 | 1.0130 to 1.0149 |
| ARM64 | 1 | responses-sse | 0.7379 to 0.7400 | 0.9495 to 0.9505 | 1.0687 to 1.0962 | 1.0267 to 1.0321 |
| ARM64 | 2 | standard-tools | 0.7362 to 0.7489 | 1.0655 to 1.0675 | 1.0530 to 1.0706 | 0.9972 to 1.0020 |
| ARM64 | 2 | enhanced-tools | 0.7427 to 0.7433 | 1.0578 to 1.0654 | 1.0598 to 1.0625 | 0.9842 to 0.9994 |
| ARM64 | 2 | responses-sse | 0.6965 to 0.7088 | 1.0901 to 1.0906 | 1.0759 to 1.0788 | 1.0082 to 1.0100 |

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
| x64 | 42 | 0 | 0 | 1 | 0 |
| ARM64 | 39 | 0 | 2 | 2 | 0 |

On x64 the earlier split for Responses SSE p99 did not repeat and
Chat p99 now has valid controls. Responses JSON p99 remains undecided.
On ARM64 the earlier standard short and enhanced tools CPU splits are
within here. Chat p95 still lacks valid controls, as does Responses SSE
p99 in this study.

The two remaining CPU splits are concentrated on V3. Standard tools
reached 1.0505 against one copy and 1.0456 against the other. Responses
SSE exceeded the limit against both, at 1.0539–1.0582. Both cases were
within against both copies on N2.

The position breakdown helps explain why a longer deployment test is
useful. On V3 in positions 4–7, median CPU per request rose about 6–7%
for both tool cases and 9% for Responses SSE, while rates stayed close
to the reference. The same subsets on N2 used less CPU than the reference.
Each model has only one comparison host and traffic history changes
with position. Verify the affected workloads on the intended hosts.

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
| chat-json | Rate | 1.0250 | 1.0872 to 1.0914 | +17.8 to +21.6 | Within |
| chat-json | CPU | 1.0133 | 0.8357 to 0.8711 | -1.21 to -1.03 | Within |
| chat-json | Peak | 1.0168 | 0.9705 to 0.9783 | -10.7 to -7.52 | Within |
| chat-json | p50 | 1.0195 | 0.9025 to 0.9180 | -1.67 to -1.5 | Within |
| chat-json | p95 | 1.0388 | 0.8946 to 0.9345 | -2.84 to -1.46 | Within |
| chat-json | p99 | 1.0258 | 0.9519 to 0.9990 | -2.53 to -0.0806 | Within |
| standard-short | Rate | 1.0091 | 1.0319 to 1.0659 | +3.43 to +6.11 | Within |
| standard-short | CPU | 1.0181 | 0.7865 to 0.8107 | -2.7 to -1.96 | Within |
| standard-short | Peak | 1.0256 | 0.9583 to 1.0012 | -15 to +0.449 | Within |
| standard-short | p50 | 1.0071 | 0.9418 to 0.9703 | -2.22 to -1.07 | Within |
| standard-short | p95 | 1.0252 | 0.9411 to 0.9640 | -2.62 to -1.53 | Within |
| standard-short | p99 | 1.0246 | 0.9883 to 1.0359 | -0.765 to +2.31 | Within |
| enhanced-short | Rate | 1.0217 | 1.0406 to 1.0865 | +4.31 to +8.77 | Within |
| enhanced-short | CPU | 1.0204 | 0.7143 to 0.7654 | -4.08 to -3.49 | Within |
| enhanced-short | Peak | 1.0066 | 0.9607 to 0.9700 | -14.1 to -10.5 | Within |
| enhanced-short | p50 | 1.0151 | 0.9296 to 0.9689 | -2.6 to -1.12 | Within |
| enhanced-short | p95 | 1.0191 | 0.9027 to 0.9456 | -5.17 to -2.36 | Within |
| enhanced-short | p99 | 1.0287 | 0.9267 to 1.0004 | -4.56 to +0.000843 | Within |
| standard-tools | Rate | 1.0129 | 1.0481 to 1.0713 | +4.85 to +7.63 | Within |
| standard-tools | CPU | 1.0070 | 0.7673 to 0.7966 | -3.19 to -2.19 | Within |
| standard-tools | Peak | 1.0200 | 0.9419 to 0.9694 | -21.2 to -10.9 | Within |
| standard-tools | p50 | 1.0189 | 0.9371 to 0.9627 | -2.28 to -1.35 | Within |
| standard-tools | p95 | 1.0099 | 0.9140 to 0.9329 | -4.9 to -3.3 | Within |
| standard-tools | p99 | 1.0195 | 0.9628 to 0.9954 | -2.63 to -0.317 | Within |
| enhanced-tools | Rate | 1.0132 | 1.0344 to 1.0686 | +3.65 to +7.34 | Within |
| enhanced-tools | CPU | 1.0430 | 0.7564 to 0.8124 | -3.36 to -2.09 | Within |
| enhanced-tools | Peak | 1.0095 | 0.9565 to 0.9755 | -15.8 to -8.71 | Within |
| enhanced-tools | p50 | 1.0161 | 0.9360 to 0.9687 | -2.38 to -1.14 | Within |
| enhanced-tools | p95 | 1.0342 | 0.9428 to 0.9558 | -3.03 to -1.98 | Within |
| enhanced-tools | p99 | 1.0193 | 0.9613 to 1.0217 | -2.64 to +1.43 | Within |
| responses-json | Rate | 1.0223 | 1.1337 to 1.2002 | +30.6 to +38.3 | Within |
| responses-json | CPU | 1.0301 | 0.7393 to 0.7754 | -3.03 to -1.84 | Within |
| responses-json | Peak | 1.0154 | 0.9596 to 0.9763 | -14.5 to -8.1 | Within |
| responses-json | p50 | 1.0224 | 0.8338 to 0.8775 | -3.5 to -1.94 | Within |
| responses-json | p95 | 1.0425 | 0.8300 to 0.8623 | -5.52 to -3.28 | Within |
| responses-json | p99 | 1.0591 | 0.9250 to 1.0249 | -3.32 to +1.3 | Control failed |
| responses-sse | Rate | 1.0089 | 1.0419 to 1.0443 | +4.45 to +4.82 | Within |
| responses-sse | CPU | 1.0207 | 0.8175 to 0.8418 | -2.08 to -1.58 | Within |
| responses-sse | Peak | 1.0203 | 0.9588 to 0.9756 | -14.5 to -8.71 | Within |
| responses-sse | p50 | 1.0072 | 0.9505 to 0.9651 | -1.82 to -1.26 | Within |
| responses-sse | p95 | 1.0109 | 0.9490 to 0.9554 | -2.21 to -1.91 | Within |
| responses-sse | p99 | 1.0231 | 0.9421 to 1.0084 | -3.46 to +0.531 | Within |
| process | Ready | 1.0190 | 0.9684 to 1.0020 | -88.8 to +4.57 | Within |

</details>

<details>
<summary>ARM64 measurements</summary>

| Case | Metric | Max control | Candidate ratio | Difference | Decision |
| --- | --- | ---: | --- | --- | --- |
| chat-json | Rate | 1.0122 | 1.0347 to 1.0784 | +10.9 to +26 | Within |
| chat-json | CPU | 1.0080 | 0.9402 to 0.9842 | -0.481 to -0.0733 | Within |
| chat-json | Peak | 1.0128 | 0.9569 to 0.9637 | -15.5 to -13 | Within |
| chat-json | p50 | 1.0140 | 0.9383 to 0.9674 | -0.906 to -0.347 | Within |
| chat-json | p95 | 1.0514 | 0.9248 to 0.9548 | -1.63 to -0.736 | Control failed |
| chat-json | p99 | 1.0251 | 0.9906 to 1.0325 | -0.231 to +1.18 | Within |
| standard-short | Rate | 1.0090 | 1.0072 to 1.0420 | +0.906 to +4.41 | Within |
| standard-short | CPU | 1.0094 | 0.9346 to 1.0452 | -0.787 to +0.312 | Within |
| standard-short | Peak | 1.0101 | 0.9617 to 0.9971 | -14.3 to -1.05 | Within |
| standard-short | p50 | 1.0081 | 0.9551 to 0.9899 | -1.65 to -0.315 | Within |
| standard-short | p95 | 1.0133 | 0.9531 to 1.0010 | -2.07 to +0.0375 | Within |
| standard-short | p99 | 1.0381 | 0.9827 to 1.0380 | -0.984 to +1.93 | Within |
| enhanced-short | Rate | 1.0135 | 1.0245 to 1.0347 | +3.03 to +4.3 | Within |
| enhanced-short | CPU | 1.0194 | 0.8952 to 1.0419 | -1.36 to +0.3 | Within |
| enhanced-short | Peak | 1.0256 | 0.9470 to 0.9727 | -19.8 to -9.7 | Within |
| enhanced-short | p50 | 1.0073 | 0.9667 to 0.9754 | -1.25 to -0.774 | Within |
| enhanced-short | p95 | 1.0050 | 0.9603 to 0.9646 | -1.85 to -1.38 | Within |
| enhanced-short | p99 | 1.0396 | 0.9771 to 1.0316 | -1.18 to +1.76 | Within |
| standard-tools | Rate | 1.0064 | 1.0180 to 1.0295 | +2.24 to +3.05 | Within |
| standard-tools | CPU | 1.0092 | 0.9365 to 1.0505 | -0.789 to +0.354 | Mixed |
| standard-tools | Peak | 1.0210 | 0.9574 to 0.9744 | -15.6 to -9.33 | Within |
| standard-tools | p50 | 1.0096 | 0.9677 to 0.9806 | -1.22 to -0.615 | Within |
| standard-tools | p95 | 1.0030 | 0.9606 to 0.9836 | -1.74 to -0.578 | Within |
| standard-tools | p99 | 1.0191 | 0.9670 to 1.0092 | -1.48 to +0.473 | Within |
| enhanced-tools | Rate | 1.0173 | 0.9987 to 1.0277 | -0.155 to +2.97 | Within |
| enhanced-tools | CPU | 1.0123 | 0.9279 to 1.0398 | -0.866 to +0.296 | Within |
| enhanced-tools | Peak | 1.0184 | 0.9333 to 0.9690 | -24.4 to -11 | Within |
| enhanced-tools | p50 | 1.0174 | 0.9735 to 1.0027 | -0.964 to +0.0826 | Within |
| enhanced-tools | p95 | 1.0171 | 0.9668 to 0.9729 | -1.42 to -0.98 | Within |
| enhanced-tools | p99 | 1.0224 | 1.0061 to 1.0187 | +0.348 to +1.06 | Within |
| responses-json | Rate | 1.0107 | 1.0475 to 1.0804 | +16.3 to +21.1 | Within |
| responses-json | CPU | 1.0113 | 0.8833 to 0.9448 | -0.931 to -0.253 | Within |
| responses-json | Peak | 1.0149 | 0.9573 to 0.9774 | -15.7 to -8.13 | Within |
| responses-json | p50 | 1.0169 | 0.9209 to 0.9581 | -1.4 to -0.432 | Within |
| responses-json | p95 | 1.0196 | 0.9003 to 0.9340 | -2.17 to -1.02 | Within |
| responses-json | p99 | 1.0459 | 0.9607 to 1.0356 | -0.972 to +1.29 | Within |
| responses-sse | Rate | 1.0019 | 1.0230 to 1.0364 | +2.87 to +3.93 | Within |
| responses-sse | CPU | 1.0089 | 0.9329 to 1.0582 | -0.777 to +0.392 | Mixed |
| responses-sse | Peak | 1.0227 | 0.9371 to 0.9759 | -23.8 to -8.78 | Within |
| responses-sse | p50 | 1.0030 | 0.9643 to 0.9799 | -1.29 to -0.629 | Within |
| responses-sse | p95 | 1.0114 | 0.9606 to 0.9814 | -1.63 to -0.665 | Within |
| responses-sse | p99 | 1.0632 | 0.9792 to 1.0523 | -0.926 to +2.81 | Control failed |
| process | Ready | 1.0039 | 0.9841 to 0.9986 | -40 to -3.62 | Within |

</details>

## Correctness and replay

All 20 arms across eight jobs validated 92,400 calls each, including
warmups. Each store reconciled fully. Expected recorded cost, logs and
ledger debit agreed at 6.93000000 per arm and 138.60000000 across
1,848,000 calls. No holds, known indeterminate costs or missing known
charges remained in this workload. Cancellation accounting requires
the separate matrix.

The [index](dotnet11-provider-mixed-extended.json) preserves every block,
including invalid controls, job and archive links, SHA-256 digests, process
order, per-run values and paired decisions. We checked archive digests,
source and published file bindings and runtime configuration. Replay
reproduced summaries, reconciliation and the recorded decisions. We
also checked process identity, the chronological sequence of warmups
and measurements, request counts, percentiles, rates and server CPU
from the individual windows.

For offline replay keep the original ZIPs and the LF files from
[harness `7b13a4e52`](https://github.com/nickna/Conduit/commit/7b13a4e52c8c71d84efe20406aac4f4f25a72924).
From that checkout run the following with the saved index and one archive.

```sh
python scripts/qualification/replay_stream.py --index /path/to/dotnet11-provider-mixed-extended.json BLOCK.zip
```
