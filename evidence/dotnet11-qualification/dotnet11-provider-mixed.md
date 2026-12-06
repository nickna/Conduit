# Mixed requests with a combined provider read

**All seven throughput comparisons met the limit on both targets.**
Chat JSON recovered against both reference copies, including when the
Gateway had already served several thousand requests. None of the four
repeated misses from the previous trial repeated across both hosts here.
Four other comparisons split and eight lacked reliable controls. Keep
ARM64 CPU and tail latency under review.

The [mixed traffic run](https://github.com/nickna/Conduit/actions/runs/47538594045)
tests the managed Linux [Gateway candidate](https://github.com/nickna/Conduit/commit/aa77c9b3d0bf3834a0657e046908819582873b91)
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
candidate. Each ratio below is the median of six paired ratios on that host.
Both reference directions must be at most 1.05 on each host. The candidate
must reach at least 0.95 against each copy on both comparison hosts.

| Target | Host job | CPU model | Copy / fixed | Fixed / copy | Candidate / fixed | Candidate / copy |
| --- | --- | --- | ---: | ---: | ---: | ---: |
| x64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47538594045/job/145731516259) | Intel(R) Xeon(R) 6975P-C | 1.0089 | 0.9912 | — | — |
| x64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47538594045/job/145731516514) | AMD EPYC 9V74 80-Core Processor | 0.9773 | 1.0233 | — | — |
| x64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47538594045/job/145738075185) | Intel(R) Xeon(R) 6975P-C | 1.0069 | 0.9932 | 1.0917 | 1.0952 |
| x64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47538594045/job/145738075186) | Intel(R) Xeon(R) 6975P-C | 0.9843 | 1.0162 | 1.0841 | 1.0986 |
| ARM64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47538594045/job/145731516443) | Neoverse-N2 | 0.9709 | 1.0301 | — | — |
| ARM64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47538594045/job/145731516409) | Neoverse-N2 | 0.9656 | 1.0358 | — | — |
| ARM64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47538594045/job/145738425497) | Neoverse-V3 | 1.0140 | 0.9862 | 1.0450 | 1.0320 |
| ARM64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47538594045/job/145738425439) | Neoverse-N2 | 0.9690 | 1.0325 | 1.0487 | 1.1793 |

Chat gained 23.2–26.8 requests/s on x64 and 9.43–31.8 on ARM64.
CPU per request fell by 0.257–0.575 ms on x64 and 0.074–1.87 ms on
ARM64. The second ARM64 comparison shows why both copies matter. Its
two rate ratios differ even though the paired copy medians agree within
5%. A median of paired ratios need not equal a ratio of medians.

## Comparison with separate provider reads

The preceding `a846e7697` trial kept dynamic PGO disabled and used the
earlier provider reads. Both trials use the same .NET 10 reference.
Each cell below spans candidate/reference medians across the available
comparisons within one trial. Read the decision alongside the range.
The hosts differ, so subtracting these ratios would not isolate the effect
of the provider change.

| Target | Case | Metric | Previous | Combined read |
| --- | --- | --- | --- | --- |
| x64 | chat-json | Rate | 0.9357 to 0.9463, miss | 1.0841 to 1.0986, within |
| x64 | chat-json | CPU | 0.9895 to 1.0888, mixed | 0.9117 to 0.9585, within |
| x64 | standard-short | Rate | 0.9646 to 0.9853, within | 1.0255 to 1.0415, within |
| x64 | standard-short | CPU | 0.8706 to 1.0821, mixed | 0.8819 to 0.9395, within |
| x64 | enhanced-short | Rate | 0.9909 to 1.0191, within | 1.0480 to 1.0630, within |
| x64 | enhanced-short | CPU | 0.8104 to 0.9520, within | 0.8433 to 0.8712, within |
| x64 | standard-tools | Rate | 0.9643 to 0.9907, within | 1.0111 to 1.0410, within |
| x64 | standard-tools | CPU | 0.8560 to 1.0263, within | 0.8936 to 0.9809, within |
| x64 | enhanced-tools | Rate | 0.9743 to 1.0037, within | 1.0224 to 1.0492, within |
| x64 | enhanced-tools | CPU | 0.8277 to 1.0320, within | 0.9163 to 0.9467, within |
| x64 | responses-json | Rate | 0.9768 to 1.0279, within | 1.1312 to 1.1844, within |
| x64 | responses-json | CPU | 0.8097 to 0.9930, within | 0.8226 to 0.8591, within |
| x64 | responses-sse | Rate | 0.9752 to 0.9878, within | 1.0082 to 1.0540, within |
| x64 | responses-sse | CPU | 0.9306 to 1.1000, mixed | 0.9820 to 1.0071, within |
| ARM64 | chat-json | Rate | 0.9083 to 0.9342, miss | 1.0320 to 1.1793, within |
| ARM64 | chat-json | CPU | 1.0711 to 1.1035, miss | 0.8136 to 0.9851, within |
| ARM64 | standard-short | Rate | 0.9646 to 0.9719, within | 0.9971 to 1.0896, within |
| ARM64 | standard-short | CPU | 1.0136 to 1.0477, within | 0.8624 to 1.0502, mixed |
| ARM64 | enhanced-short | Rate | 0.9684 to 0.9798, within | 1.0245 to 1.0623, within |
| ARM64 | enhanced-short | CPU | 0.9373 to 1.0037, within | 0.8629 to 1.0022, within |
| ARM64 | standard-tools | Rate | 0.9617 to 0.9750, within | 1.0048 to 1.0758, within |
| ARM64 | standard-tools | CPU | 0.9809 to 1.0205, within | 0.8683 to 1.0801, control failed |
| ARM64 | enhanced-tools | Rate | 0.9648 to 0.9934, within | 1.0035 to 1.0715, within |
| ARM64 | enhanced-tools | CPU | 0.9729 to 1.0319, within | 0.8634 to 1.1230, mixed |
| ARM64 | responses-json | Rate | 0.9156 to 0.9843, mixed | 1.0437 to 1.1614, within |
| ARM64 | responses-json | CPU | 0.9722 to 1.0515, mixed | 0.8379 to 0.9480, within |
| ARM64 | responses-sse | Rate | 0.9597 to 0.9891, within | 1.0099 to 1.0964, within |
| ARM64 | responses-sse | CPU | 1.0048 to 1.0630, mixed | 0.8707 to 1.0842, mixed |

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
| x64 | 1 | fixed | 1.3476 | 1.2576 | 1.0389 to 1.1057 | 0.6774 | 0.6593 | 0.8905 to 1.0211 |
| x64 | 1 | copy | 1.3146 | 1.2680 | 1.0295 to 1.1177 | 0.7012 | 0.6351 | 0.9340 to 1.0151 |
| x64 | 2 | fixed | 1.3552 | 1.3121 | 1.0363 to 1.0848 | 0.6832 | 0.6548 | 0.9077 to 1.0265 |
| x64 | 2 | copy | 1.3573 | 1.3560 | 1.0417 to 1.1240 | 0.6820 | 0.6044 | 0.8756 to 1.0152 |
| ARM64 | 1 | fixed | 1.2764 | 1.1997 | 0.9778 to 1.0729 | 0.7033 | 0.6982 | 0.9341 to 1.0703 |
| ARM64 | 1 | copy | 1.2250 | 1.1915 | 0.9717 to 1.0592 | 0.7360 | 0.7138 | 0.9400 to 1.0691 |
| ARM64 | 2 | fixed | 1.3755 | 1.1139 | 1.0098 to 1.0696 | 0.6347 | 0.7910 | 0.9515 to 0.9948 |
| ARM64 | 2 | copy | 1.2789 | 1.1755 | 0.9596 to 1.3658 | 0.6983 | 0.7737 | 0.7382 to 1.0427 |

The largest consistent gain came when Chat ran first. Positions 4–7
still cleared the rate floor against both copies in every rotation.
CPU was closer to the reference in those positions. On the first
ARM64 host it reached 1.0703 and one last-quarter rate ratio fell to
0.941. A favorable overall median leaves room for slower intervals.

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
| ARM64 | 34 | 0 | 3 | 6 | 0 |

On x64, Responses SSE p99 was within its allowance on the first host
and outside against both copies on the second, by up to 2.89 ms over
the reference. Copy disagreement prevents a decision on Chat and
Responses JSON p99.

On ARM64, standard short p99 was within its allowance in all four
comparisons. CPU tells a different story. On Neoverse-V3, enhanced tools
and Responses SSE exceeded the CPU limit against both copies, by up to
0.856 and 0.566 ms over the reference. Standard short CPU narrowly
exceeded it against one copy. All three were within on Neoverse-N2.
Standard tools CPU also rose on V3, but a control reached 1.0512. Five
tail measures had invalid controls. One host per model cannot establish
a hardware cause. Repeat on the target fleet.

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
| chat-json | Rate | 1.0233 | 1.0841 to 1.0986 | +23.2 to +26.8 | Within |
| chat-json | CPU | 1.0279 | 0.9117 to 0.9585 | -0.575 to -0.257 | Within |
| chat-json | Peak | 1.0062 | 0.9637 to 0.9731 | -12.3 to -9.53 | Within |
| chat-json | p50 | 1.0209 | 0.8930 to 0.9149 | -1.46 to -1.12 | Within |
| chat-json | p95 | 1.0343 | 0.8712 to 0.9180 | -2.83 to -2.09 | Within |
| chat-json | p99 | 1.0949 | 0.9576 to 0.9869 | -1.48 to -0.402 | Control failed |
| standard-short | Rate | 1.0134 | 1.0255 to 1.0415 | +3.22 to +5.07 | Within |
| standard-short | CPU | 1.0253 | 0.8819 to 0.9395 | -1.32 to -0.646 | Within |
| standard-short | Peak | 1.0274 | 0.9521 to 0.9962 | -16.9 to -1.33 | Within |
| standard-short | p50 | 1.0125 | 0.9692 to 0.9822 | -0.975 to -0.545 | Within |
| standard-short | p95 | 1.0249 | 0.9300 to 0.9553 | -3.27 to -1.63 | Within |
| standard-short | p99 | 1.0240 | 0.9702 to 1.0145 | -1.41 to +0.623 | Within |
| enhanced-short | Rate | 1.0290 | 1.0480 to 1.0630 | +5.63 to +7.4 | Within |
| enhanced-short | CPU | 1.0416 | 0.8433 to 0.8712 | -2.68 to -1.97 | Within |
| enhanced-short | Peak | 1.0190 | 0.9555 to 0.9974 | -16.1 to -0.842 | Within |
| enhanced-short | p50 | 1.0224 | 0.9441 to 0.9646 | -1.84 to -1.17 | Within |
| enhanced-short | p95 | 1.0157 | 0.9149 to 0.9512 | -3.59 to -2.22 | Within |
| enhanced-short | p99 | 1.0448 | 0.9348 to 1.0055 | -3.31 to -0.00441 | Within |
| standard-tools | Rate | 1.0244 | 1.0111 to 1.0410 | +1.38 to +5.01 | Within |
| standard-tools | CPU | 1.0101 | 0.8936 to 0.9809 | -1.19 to -0.184 | Within |
| standard-tools | Peak | 1.0296 | 0.9305 to 1.0009 | -24.7 to +0.248 | Within |
| standard-tools | p50 | 1.0181 | 0.9692 to 0.9908 | -0.975 to -0.284 | Within |
| standard-tools | p95 | 1.0346 | 0.9164 to 0.9807 | -3.24 to -0.711 | Within |
| standard-tools | p99 | 1.0338 | 0.9697 to 1.0225 | -1.48 to +1.05 | Within |
| enhanced-tools | Rate | 1.0154 | 1.0224 to 1.0492 | +2.68 to +5.93 | Within |
| enhanced-tools | CPU | 1.0260 | 0.9163 to 0.9467 | -0.891 to -0.506 | Within |
| enhanced-tools | Peak | 1.0316 | 0.9305 to 0.9870 | -25 to -4.44 | Within |
| enhanced-tools | p50 | 1.0154 | 0.9530 to 0.9843 | -1.53 to -0.504 | Within |
| enhanced-tools | p95 | 1.0415 | 0.9249 to 0.9740 | -2.87 to -1.12 | Within |
| enhanced-tools | p99 | 1.0402 | 0.9578 to 1.0164 | -2.04 to +0.716 | Within |
| responses-json | Rate | 1.0165 | 1.1312 to 1.1844 | +35.4 to +38 | Within |
| responses-json | CPU | 1.0111 | 0.8226 to 0.8591 | -1.73 to -0.995 | Within |
| responses-json | Peak | 1.0222 | 0.9546 to 1.0298 | -15.7 to +10.2 | Within |
| responses-json | p50 | 1.0167 | 0.8273 to 0.8745 | -2.66 to -1.72 | Within |
| responses-json | p95 | 1.0414 | 0.8651 to 0.8734 | -3.79 to -2.65 | Within |
| responses-json | p99 | 1.0585 | 0.7908 to 0.9399 | -10.6 to -2.01 | Control failed |
| responses-sse | Rate | 1.0083 | 1.0082 to 1.0540 | +1.04 to +6.59 | Within |
| responses-sse | CPU | 1.0142 | 0.9820 to 1.0071 | -0.158 to +0.0629 | Within |
| responses-sse | Peak | 1.0332 | 0.9402 to 1.0058 | -21 to +1.98 | Within |
| responses-sse | p50 | 1.0148 | 0.9523 to 0.9890 | -1.52 to -0.338 | Within |
| responses-sse | p95 | 1.0338 | 0.9149 to 0.9950 | -3.24 to -0.177 | Within |
| responses-sse | p99 | 1.0144 | 0.9627 to 1.0556 | -1.7 to +2.89 | Mixed |
| process | Ready | 1.0228 | 0.9446 to 0.9523 | -106 to -90.8 | Within |

</details>

<details>
<summary>ARM64 measurements</summary>

| Case | Metric | Max control | Candidate ratio | Difference | Decision |
| --- | --- | ---: | --- | --- | --- |
| chat-json | Rate | 1.0358 | 1.0320 to 1.1793 | +9.43 to +31.8 | Within |
| chat-json | CPU | 1.0261 | 0.8136 to 0.9851 | -1.87 to -0.0744 | Within |
| chat-json | Peak | 1.0210 | 0.9539 to 0.9855 | -17.3 to -5.25 | Within |
| chat-json | p50 | 1.0436 | 0.8506 to 0.9789 | -3.17 to -0.218 | Within |
| chat-json | p95 | 1.0553 | 0.8406 to 0.9644 | -4.77 to -0.968 | Control failed |
| chat-json | p99 | 1.0651 | 0.8943 to 1.0997 | -4.97 to +3.77 | Control failed |
| standard-short | Rate | 1.0173 | 0.9971 to 1.0896 | -0.401 to +8.45 | Within |
| standard-short | CPU | 1.0436 | 0.8624 to 1.0502 | -1.94 to +0.358 | Mixed |
| standard-short | Peak | 1.0293 | 0.9564 to 1.0047 | -16.4 to +1.64 | Within |
| standard-short | p50 | 1.0167 | 0.9150 to 1.0030 | -3.54 to +0.0866 | Within |
| standard-short | p95 | 1.0455 | 0.9282 to 1.0037 | -3.37 to +0.118 | Within |
| standard-short | p99 | 1.0476 | 0.8861 to 1.0155 | -6.38 to +0.587 | Within |
| enhanced-short | Rate | 1.0108 | 1.0245 to 1.0623 | +3.31 to +5.37 | Within |
| enhanced-short | CPU | 1.0323 | 0.8629 to 1.0022 | -1.94 to -0.0809 | Within |
| enhanced-short | Peak | 1.0110 | 0.9518 to 0.9702 | -17.7 to -10.9 | Within |
| enhanced-short | p50 | 1.0088 | 0.9388 to 0.9815 | -2.77 to -0.535 | Within |
| enhanced-short | p95 | 1.0264 | 0.9305 to 0.9648 | -2.34 to -1.98 | Within |
| enhanced-short | p99 | 1.0517 | 0.9208 to 0.9884 | -3.54 to -0.697 | Control failed |
| standard-tools | Rate | 1.0253 | 1.0048 to 1.0758 | +0.649 to +7.05 | Within |
| standard-tools | CPU | 1.0512 | 0.8683 to 1.0801 | -1.88 to +0.564 | Control failed |
| standard-tools | Peak | 1.0252 | 0.9682 to 1.0020 | -11.3 to +0.619 | Within |
| standard-tools | p50 | 1.0234 | 0.9303 to 0.9947 | -2.93 to -0.152 | Within |
| standard-tools | p95 | 1.0326 | 0.9299 to 0.9984 | -3.37 to -0.0539 | Within |
| standard-tools | p99 | 1.0278 | 0.9530 to 1.0121 | -2.58 to +0.469 | Within |
| enhanced-tools | Rate | 1.0063 | 1.0035 to 1.0715 | +0.484 to +6.75 | Within |
| enhanced-tools | CPU | 1.0192 | 0.8634 to 1.1230 | -1.92 to +0.856 | Mixed |
| enhanced-tools | Peak | 1.0483 | 0.9527 to 0.9897 | -17.8 to -3.72 | Within |
| enhanced-tools | p50 | 1.0061 | 0.9383 to 0.9964 | -2.54 to -0.101 | Within |
| enhanced-tools | p95 | 1.0082 | 0.9149 to 0.9842 | -4.07 to -0.51 | Within |
| enhanced-tools | p99 | 1.0139 | 0.9767 to 1.0014 | -1.41 to +0.0573 | Within |
| responses-json | Rate | 1.0273 | 1.0437 to 1.1614 | +16.5 to +28.8 | Within |
| responses-json | CPU | 1.0422 | 0.8379 to 0.9480 | -1.57 to -0.239 | Within |
| responses-json | Peak | 1.0173 | 0.9609 to 1.0185 | -14.1 to +6.49 | Within |
| responses-json | p50 | 1.0306 | 0.8503 to 0.9607 | -3.06 to -0.389 | Within |
| responses-json | p95 | 1.0561 | 0.8650 to 0.9398 | -3.9 to -0.87 | Control failed |
| responses-json | p99 | 1.0577 | 0.9469 to 1.0915 | -1.29 to +1.93 | Control failed |
| responses-sse | Rate | 1.0334 | 1.0099 to 1.0964 | +1.39 to +9.07 | Within |
| responses-sse | CPU | 1.0376 | 0.8707 to 1.0842 | -1.72 to +0.566 | Mixed |
| responses-sse | Peak | 1.0476 | 0.9209 to 0.9877 | -28.9 to -4.45 | Within |
| responses-sse | p50 | 1.0357 | 0.9157 to 0.9910 | -3.49 to -0.252 | Within |
| responses-sse | p95 | 1.0335 | 0.8996 to 0.9854 | -4.96 to -0.459 | Within |
| responses-sse | p99 | 1.0284 | 0.9524 to 1.0388 | -2.86 to +1.46 | Within |
| process | Ready | 1.0040 | 0.9417 to 1.0016 | -85.7 to +4.51 | Within |

</details>

## Correctness and replay

Across eight jobs the 20 arms, counting reference copies separately,
validated all 924,000 requests including warmups. Each isolated store
reconciled 46,200 calls. Expected recorded cost, logs and ledger debit
agreed at 3.46500000 per arm and 69.30000000 overall. No holds, known
indeterminate costs or missing known charges remained. This traffic
does not exercise the broader cancellation cases.

The [index](dotnet11-provider-mixed.json) preserves every block,
including invalid controls, job and archive links, SHA-256 digests, process
order, per-run values and paired decisions. We checked archive digests,
source and published file bindings and runtime configuration. Replay
reproduced summaries, reconciliation and the recorded decisions. We
also checked process identity, the chronological sequence of warmups
and measurements, request counts, percentiles, rates and server CPU
from the individual windows.

For offline replay keep the original ZIPs and the LF files from
[harness `aa77c9b3d`](https://github.com/nickna/Conduit/commit/aa77c9b3d0bf3834a0657e046908819582873b91).
From that checkout run the following with the saved index and one archive.

```sh
python scripts/qualification/replay_stream.py --index /path/to/dotnet11-provider-mixed.json BLOCK.zip
```
