# Mixed requests with a 300-call tier promotion threshold

**All seven cases met the throughput and CPU limits on both targets.**
ARM64 also met every other measured limit. On x64, disagreement between
identical copies left five metrics undecided. This study covers mixed
requests. Before adopting this setting, check long streams, slow readers
and resource use on this build.

The [mixed traffic run](https://github.com/nickna/Conduit/actions/runs/47542628064)
tests the managed Linux [Gateway candidate](https://github.com/nickna/Conduit/commit/3677705a74138ac6d741428d92475c9e6bda6f2c)
with dynamic PGO at the runtime default and a 300-call tier promotion
threshold. It keeps the combined provider and credential read.
The reference is [Responses-corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097).
SDK and runtime versions are 11.0.100 / 11.0.0 and 10.0.404 / 10.0.15.
Other changes between the two builds include the EF spend projection.
This comparison cannot isolate a single cause.

See the [previous provider study](dotnet11-provider-mixed.md),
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
| x64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47542628064/job/145744099871) | Intel(R) Xeon(R) 6975P-C | 1.0074 | 0.9926 | — | — |
| x64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47542628064/job/145744099714) | AMD EPYC 9V74 80-Core Processor | 0.9588 | 1.0431 | — | — |
| x64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47542628064/job/145750693543) | Intel(R) Xeon(R) 6975P-C | 0.9971 | 1.0031 | 1.1301 | 1.1217 |
| x64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47542628064/job/145750693569) | Intel(R) Xeon(R) 6975P-C | 1.0056 | 0.9945 | 1.0877 | 1.0977 |
| ARM64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47542628064/job/145744099692) | Neoverse-N2 | 1.0058 | 0.9942 | — | — |
| ARM64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47542628064/job/145744099812) | Neoverse-N2 | 1.0213 | 0.9799 | — | — |
| ARM64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47542628064/job/145750955777) | Neoverse-N2 | 0.9903 | 1.0098 | 1.0856 | 1.0975 |
| ARM64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47542628064/job/145750955788) | Neoverse-V3 | 1.0191 | 0.9813 | 1.0978 | 1.0736 |

Chat gained 19.2–35.4 requests/s on x64 and 15.8–31.4 on ARM64. CPU
per request fell by 0.649–0.780 ms and 0.398–1.28 ms respectively.
Both x64 candidate comparisons ran on the same Xeon model. The EPYC
control contributes no candidate measurement.

## Comparison with dynamic PGO disabled

The preceding `aa77c9b3d` trial disabled dynamic PGO. Both trials use the
combined provider read and the same .NET 10 reference. The current build
also adds a contract type forwarder. Its published Gateway configuration
sets `System.Runtime.TieredCompilation.CallCountThreshold` to 300 and
omits `System.Runtime.TieredPGO`. This checks the published options.
The jobs do not record individual method promotions.
Each cell below spans candidate/reference medians across the available
comparisons within one trial. Read the decision alongside the range.
The hosts and settings differ, so the ratios cannot isolate the effect
of the threshold alone.

| Target | Case | Metric | Previous | 300 calls |
| --- | --- | --- | --- | --- |
| x64 | chat-json | Rate | 1.0841 to 1.0986, within | 1.0877 to 1.1301, within |
| x64 | chat-json | CPU | 0.9117 to 0.9585, within | 0.8964 to 0.9195, within |
| x64 | standard-short | Rate | 1.0255 to 1.0415, within | 1.0154 to 1.0289, within |
| x64 | standard-short | CPU | 0.8819 to 0.9395, within | 0.9443 to 0.9532, within |
| x64 | enhanced-short | Rate | 1.0480 to 1.0630, within | 1.0195 to 1.0356, within |
| x64 | enhanced-short | CPU | 0.8433 to 0.8712, within | 0.9398 to 0.9548, within |
| x64 | standard-tools | Rate | 1.0111 to 1.0410, within | 1.0152 to 1.0354, within |
| x64 | standard-tools | CPU | 0.8936 to 0.9809, within | 0.9405 to 0.9817, within |
| x64 | enhanced-tools | Rate | 1.0224 to 1.0492, within | 1.0059 to 1.0406, within |
| x64 | enhanced-tools | CPU | 0.9163 to 0.9467, within | 0.9149 to 0.9373, within |
| x64 | responses-json | Rate | 1.1312 to 1.1844, within | 1.1047 to 1.1404, within |
| x64 | responses-json | CPU | 0.8226 to 0.8591, within | 0.8956 to 0.9119, within |
| x64 | responses-sse | Rate | 1.0082 to 1.0540, within | 1.0288 to 1.0383, within |
| x64 | responses-sse | CPU | 0.9820 to 1.0071, within | 0.9270 to 0.9840, within |
| ARM64 | chat-json | Rate | 1.0320 to 1.1793, within | 1.0736 to 1.0978, within |
| ARM64 | chat-json | CPU | 0.8136 to 0.9851, within | 0.8775 to 0.9194, within |
| ARM64 | standard-short | Rate | 0.9971 to 1.0896, within | 1.0142 to 1.0454, within |
| ARM64 | standard-short | CPU | 0.8624 to 1.0502, mixed | 0.8906 to 1.0268, within |
| ARM64 | enhanced-short | Rate | 1.0245 to 1.0623, within | 1.0193 to 1.0360, within |
| ARM64 | enhanced-short | CPU | 0.8629 to 1.0022, within | 0.8820 to 1.0064, within |
| ARM64 | standard-tools | Rate | 1.0048 to 1.0758, within | 1.0197 to 1.0481, within |
| ARM64 | standard-tools | CPU | 0.8683 to 1.0801, control failed | 0.8897 to 1.0151, within |
| ARM64 | enhanced-tools | Rate | 1.0035 to 1.0715, within | 1.0104 to 1.0600, within |
| ARM64 | enhanced-tools | CPU | 0.8634 to 1.1230, mixed | 0.8870 to 1.0045, within |
| ARM64 | responses-json | Rate | 1.0437 to 1.1614, within | 1.0529 to 1.0913, within |
| ARM64 | responses-json | CPU | 0.8379 to 0.9480, within | 0.8787 to 0.9434, within |
| ARM64 | responses-sse | Rate | 1.0099 to 1.0964, within | 1.0465 to 1.0570, within |
| ARM64 | responses-sse | CPU | 0.8707 to 1.0842, mixed | 0.8887 to 1.0469, within |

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
| x64 | 1 | fixed | 1.1303 | 1.0437 | 1.1050 to 1.1461 | 0.8750 | 0.9222 | 0.8762 to 0.9181 |
| x64 | 1 | copy | 1.1159 | 1.0671 | 1.1198 to 1.1499 | 0.8999 | 0.9045 | 0.8844 to 0.9277 |
| x64 | 2 | fixed | 1.0893 | 1.0309 | 1.0494 to 1.2167 | 0.9215 | 0.9922 | 0.8381 to 0.9405 |
| x64 | 2 | copy | 1.0922 | 1.0435 | 1.0713 to 1.1719 | 0.9184 | 0.9777 | 0.8623 to 0.9494 |
| ARM64 | 1 | fixed | 1.0655 | 1.0302 | 1.0820 to 1.1276 | 0.9233 | 1.1139 | 0.8542 to 0.8842 |
| ARM64 | 1 | copy | 1.0899 | 1.0467 | 1.0623 to 1.1317 | 0.9051 | 1.1123 | 0.8520 to 0.9044 |
| ARM64 | 2 | fixed | 1.0943 | 1.1206 | 1.0331 to 1.1397 | 0.8861 | 0.9140 | 0.8831 to 0.9566 |
| ARM64 | 2 | copy | 1.0729 | 1.1152 | 1.0147 to 1.0897 | 0.9104 | 0.9243 | 0.9019 to 0.9619 |

Chat ran faster than both copies at every observed position on both
targets. With dynamic PGO disabled in the preceding trial, gains were
especially large in first position. Here the improvement often persisted
or grew in positions 4–7. CPU ratios were below one throughout those
later positions. At position 3, however, the N2 used about 11% more CPU
than each copy in its single observation.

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
| x64 | 38 | 0 | 0 | 5 | 0 |
| ARM64 | 43 | 0 | 0 | 0 | 0 |

The earlier ARM64 splits for standard short, enhanced tools and Responses
SSE CPU did not recur. The narrowest CPU margin was Responses SSE on
Neoverse-V3, up to 1.0469 or 0.337 ms more than the reference. Check
headroom on deployment hardware.

On x64 the five failed controls cover Chat p95 and p99, Responses JSON
p50, and Responses SSE peak working set and p99. In particular the
earlier split for Responses SSE p99 remains unresolved even though all
four observed ratios fell below one in this trial.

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
| chat-json | Rate | 1.0431 | 1.0877 to 1.1301 | +19.2 to +35.4 | Within |
| chat-json | CPU | 1.0377 | 0.8964 to 0.9195 | -0.78 to -0.649 | Within |
| chat-json | Peak | 1.0117 | 1.0021 to 1.0390 | +0.758 to +13.3 | Within |
| chat-json | p50 | 1.0328 | 0.8644 to 0.8904 | -1.97 to -1.65 | Within |
| chat-json | p95 | 1.0727 | 0.9036 to 0.9667 | -1.87 to -0.699 | Control failed |
| chat-json | p99 | 1.0653 | 0.9524 to 1.0476 | -1.54 to +1.53 | Control failed |
| standard-short | Rate | 1.0145 | 1.0154 to 1.0289 | +1.6 to +3.44 | Within |
| standard-short | CPU | 1.0128 | 0.9443 to 0.9532 | -0.728 to -0.409 | Within |
| standard-short | Peak | 1.0197 | 1.0189 to 1.0446 | +6.7 to +14.8 | Within |
| standard-short | p50 | 1.0195 | 0.9668 to 0.9851 | -1.15 to -0.559 | Within |
| standard-short | p95 | 1.0137 | 0.9647 to 0.9786 | -1.44 to -0.795 | Within |
| standard-short | p99 | 1.0413 | 0.9926 to 1.0290 | -0.328 to +1.97 | Within |
| enhanced-short | Rate | 1.0152 | 1.0195 to 1.0356 | +2.33 to +3.84 | Within |
| enhanced-short | CPU | 1.0316 | 0.9398 to 0.9548 | -0.692 to -0.537 | Within |
| enhanced-short | Peak | 1.0316 | 1.0139 to 1.0327 | +4.75 to +11.1 | Within |
| enhanced-short | p50 | 1.0113 | 0.9625 to 0.9812 | -1.16 to -0.639 | Within |
| enhanced-short | p95 | 1.0239 | 0.9683 to 0.9798 | -1.53 to -0.726 | Within |
| enhanced-short | p99 | 1.0403 | 0.9608 to 1.0203 | -2.43 to +1.26 | Within |
| standard-tools | Rate | 1.0324 | 1.0152 to 1.0354 | +1.81 to +3.66 | Within |
| standard-tools | CPU | 1.0482 | 0.9405 to 0.9817 | -0.657 to -0.239 | Within |
| standard-tools | Peak | 1.0117 | 1.0154 to 1.0515 | +5.46 to +17.6 | Within |
| standard-tools | p50 | 1.0361 | 0.9643 to 0.9720 | -1.39 to -0.955 | Within |
| standard-tools | p95 | 1.0427 | 0.9852 to 1.0160 | -0.709 to +0.607 | Within |
| standard-tools | p99 | 1.0354 | 0.9725 to 1.0446 | -1.6 to +2.64 | Within |
| enhanced-tools | Rate | 1.0107 | 1.0059 to 1.0406 | +0.717 to +4.83 | Within |
| enhanced-tools | CPU | 1.0223 | 0.9149 to 0.9373 | -1.04 to -0.681 | Within |
| enhanced-tools | Peak | 1.0180 | 1.0034 to 1.0470 | +1.19 to +15.8 | Within |
| enhanced-tools | p50 | 1.0254 | 0.9662 to 0.9879 | -1.03 to -0.489 | Within |
| enhanced-tools | p95 | 1.0217 | 0.9654 to 1.0238 | -1.47 to +0.924 | Within |
| enhanced-tools | p99 | 1.0243 | 0.9597 to 0.9900 | -2.49 to -0.488 | Within |
| responses-json | Rate | 1.0376 | 1.1047 to 1.1404 | +27.6 to +33.4 | Within |
| responses-json | CPU | 1.0472 | 0.8956 to 0.9119 | -0.768 to -0.547 | Within |
| responses-json | Peak | 1.0179 | 1.0271 to 1.0471 | +9.61 to +16.5 | Within |
| responses-json | p50 | 1.0501 | 0.8620 to 0.8870 | -1.9 to -1.54 | Control failed |
| responses-json | p95 | 1.0330 | 0.9220 to 0.9783 | -1.81 to -0.423 | Within |
| responses-json | p99 | 1.0272 | 0.9280 to 1.0062 | -2.33 to +0.145 | Within |
| responses-sse | Rate | 1.0255 | 1.0288 to 1.0383 | +3.3 to +4.81 | Within |
| responses-sse | CPU | 1.0162 | 0.9270 to 0.9840 | -0.64 to -0.131 | Within |
| responses-sse | Peak | 1.0553 | 0.9839 to 1.0421 | -5.74 to +14.2 | Control failed |
| responses-sse | p50 | 1.0325 | 0.9582 to 0.9638 | -1.26 to -1.14 | Within |
| responses-sse | p95 | 1.0250 | 0.9541 to 0.9927 | -1.86 to -0.265 | Within |
| responses-sse | p99 | 1.0679 | 0.9447 to 0.9858 | -2.69 to -0.652 | Control failed |
| process | Ready | 1.0192 | 1.0125 to 1.0464 | +23.7 to +84.7 | Within |

</details>

<details>
<summary>ARM64 measurements</summary>

| Case | Metric | Max control | Candidate ratio | Difference | Decision |
| --- | --- | ---: | --- | --- | --- |
| chat-json | Rate | 1.0213 | 1.0736 to 1.0978 | +15.8 to +31.4 | Within |
| chat-json | CPU | 1.0163 | 0.8775 to 0.9194 | -1.28 to -0.398 | Within |
| chat-json | Peak | 1.0106 | 1.0273 to 1.0373 | +10.2 to +13.2 | Within |
| chat-json | p50 | 1.0209 | 0.8909 to 0.9177 | -2.22 to -0.977 | Within |
| chat-json | p95 | 1.0215 | 0.9158 to 0.9429 | -2.34 to -0.843 | Within |
| chat-json | p99 | 1.0482 | 0.9402 to 1.0287 | -2.43 to +0.671 | Within |
| standard-short | Rate | 1.0108 | 1.0142 to 1.0454 | +1.8 to +4.03 | Within |
| standard-short | CPU | 1.0135 | 0.8906 to 1.0268 | -1.78 to +0.278 | Within |
| standard-short | Peak | 1.0272 | 0.9783 to 1.0297 | -7.97 to +11.1 | Within |
| standard-short | p50 | 1.0129 | 0.9528 to 0.9833 | -1.93 to -0.534 | Within |
| standard-short | p95 | 1.0175 | 0.9410 to 1.0007 | -2.74 to +0.0288 | Within |
| standard-short | p99 | 1.0274 | 0.9589 to 1.0231 | -2.96 to +1.08 | Within |
| enhanced-short | Rate | 1.0124 | 1.0193 to 1.0360 | +2.15 to +3.47 | Within |
| enhanced-short | CPU | 1.0057 | 0.8820 to 1.0064 | -1.61 to +0.0358 | Within |
| enhanced-short | Peak | 1.0334 | 1.0066 to 1.0271 | +2.44 to +9.62 | Within |
| enhanced-short | p50 | 1.0091 | 0.9601 to 0.9814 | -1.62 to -0.578 | Within |
| enhanced-short | p95 | 1.0117 | 0.9733 to 0.9840 | -1.27 to -0.691 | Within |
| enhanced-short | p99 | 1.0222 | 0.9415 to 1.0186 | -3.53 to +0.97 | Within |
| standard-tools | Rate | 1.0099 | 1.0197 to 1.0481 | +2.51 to +4.57 | Within |
| standard-tools | CPU | 1.0152 | 0.8897 to 1.0151 | -1.67 to +0.148 | Within |
| standard-tools | Peak | 1.0246 | 1.0157 to 1.0637 | +5.61 to +22.3 | Within |
| standard-tools | p50 | 1.0123 | 0.9536 to 0.9849 | -1.97 to -0.467 | Within |
| standard-tools | p95 | 1.0162 | 0.9578 to 0.9814 | -2.24 to -0.66 | Within |
| standard-tools | p99 | 1.0174 | 0.9571 to 1.0003 | -2 to +0.0115 | Within |
| enhanced-tools | Rate | 1.0092 | 1.0104 to 1.0600 | +1.32 to +5.84 | Within |
| enhanced-tools | CPU | 1.0162 | 0.8870 to 1.0045 | -2.01 to +0.0305 | Within |
| enhanced-tools | Peak | 1.0199 | 1.0049 to 1.0291 | +1.49 to +10.3 | Within |
| enhanced-tools | p50 | 1.0107 | 0.9420 to 0.9961 | -2.34 to -0.116 | Within |
| enhanced-tools | p95 | 1.0154 | 0.9553 to 0.9879 | -2.44 to -0.408 | Within |
| enhanced-tools | p99 | 1.0461 | 0.9548 to 0.9800 | -2.14 to -1.18 | Within |
| responses-json | Rate | 1.0180 | 1.0529 to 1.0913 | +14.2 to +27.7 | Within |
| responses-json | CPU | 1.0105 | 0.8787 to 0.9434 | -1.22 to -0.336 | Within |
| responses-json | Peak | 1.0211 | 1.0098 to 1.0241 | +3.58 to +8.5 | Within |
| responses-json | p50 | 1.0207 | 0.9114 to 0.9522 | -1.89 to -0.487 | Within |
| responses-json | p95 | 1.0429 | 0.9257 to 0.9603 | -2.19 to -0.716 | Within |
| responses-json | p99 | 1.0305 | 0.9434 to 1.0370 | -2.89 to +1.1 | Within |
| responses-sse | Rate | 1.0107 | 1.0465 to 1.0570 | +5.34 to +6.05 | Within |
| responses-sse | CPU | 1.0187 | 0.8887 to 1.0469 | -1.45 to +0.337 | Within |
| responses-sse | Peak | 1.0248 | 0.9983 to 1.0222 | -0.65 to +8.03 | Within |
| responses-sse | p50 | 1.0079 | 0.9440 to 0.9538 | -2.22 to -1.42 | Within |
| responses-sse | p95 | 1.0136 | 0.9484 to 0.9530 | -2.39 to -1.92 | Within |
| responses-sse | p99 | 1.0107 | 0.9376 to 0.9691 | -3.02 to -1.8 | Within |
| process | Ready | 1.0034 | 1.0452 to 1.0686 | +102 to +128 | Within |

</details>

## Correctness and replay

All eight jobs validated every request and fully reconciled their stores.
Counting reference copies separately gives 20 arms of 46,200 requests
including warmups. Expected recorded cost, logs and ledger debit agreed
at 3.46500000 per arm. The total was 69.30000000 across 924,000 calls.
There were no remaining holds, known indeterminate costs or missing known
charges. The mixed cases do not test cancellation accounting.

The [index](dotnet11-mixed-tiering.json) preserves every block,
including invalid controls, job and archive links, SHA-256 digests, process
order, per-run values and paired decisions. We checked archive digests,
source and published file bindings and runtime configuration. Replay
reproduced summaries, reconciliation and the recorded decisions. We
also checked process identity, the chronological sequence of warmups
and measurements, request counts, percentiles, rates and server CPU
from the individual windows.

For offline replay keep the original ZIPs and the LF files from
[harness `3677705a7`](https://github.com/nickna/Conduit/commit/3677705a74138ac6d741428d92475c9e6bda6f2c).
From that checkout run the following with the saved index and one archive.

```sh
python scripts/qualification/replay_stream.py --index /path/to/dotnet11-mixed-tiering.json BLOCK.zip
```
