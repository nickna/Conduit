# Seven request types in one Gateway process

**Chat JSON throughput missed on both architectures.** On ARM64, Chat
also used more CPU and short standard streams exceeded the completion
p99 limit. These four misses repeated against both reference copies on
both comparison hosts for the affected target. Keep them open for a
measured change or explicit workload decisions.

The [mixed traffic run](https://github.com/nickna/Conduit/actions/runs/47537398243)
tests the managed Linux [Gateway candidate](https://github.com/nickna/Conduit/commit/a846e7697daf7ccc55ee5fc5ddd8b283de279fbc)
with dynamic PGO disabled. The reference is Responses-corrected
[.NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097).
SDK and runtime versions are 11.0.100 / 11.0.0 and 10.0.404 / 10.0.15.
Other changes between the two builds include the EF spend projection.
This comparison cannot isolate a single cause.

See the [earlier mixed observations](dotnet11-tiered-pgo-matrix.md),
[isolated Responses and tool runs](dotnet11-tiered-pgo-core.md)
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
| x64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47537398243/job/145727792651) | Intel(R) Xeon(R) 6975P-C | 1.0037 | 0.9963 | — | — |
| x64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47537398243/job/145727792910) | Intel(R) Xeon(R) 6975P-C | 1.0120 | 0.9881 | — | — |
| x64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47537398243/job/145734148295) | AMD EPYC 7763 64-Core Processor | 0.9853 | 1.0150 | 0.9409 | 0.9463 |
| x64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47537398243/job/145734148314) | Intel(R) Xeon(R) 6975P-C | 0.9903 | 1.0098 | 0.9357 | 0.9358 |
| ARM64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47537398243/job/145727792956) | Neoverse-N2 | 0.9918 | 1.0083 | — | — |
| ARM64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47537398243/job/145727793005) | Neoverse-N2 | 1.0248 | 0.9760 | — | — |
| ARM64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47537398243/job/145734631285) | Neoverse-N2 | 1.0002 | 0.9998 | 0.9342 | 0.9226 |
| ARM64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47537398243/job/145734631237) | Neoverse-N2 | 0.9777 | 1.0229 | 0.9083 | 0.9170 |

On x64 the candidate completed 10.2–18.3 fewer Chat requests/s
(0.9357–0.9463 of reference). Both EPYC 7763 and Xeon 6975P-C missed.
On ARM64 the loss was 12.8–16.7 requests/s (0.9083–0.9342).
Both ARM64 comparison hosts used Neoverse-N2. The largest two-way
control median was 1.0150 on x64 and 1.0248 on ARM64.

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
| x64 | 1 | fixed | 1.1669 | 1.0853 | 0.9022 to 0.9550 | 0.7413 | 0.6938 | 0.9886 to 1.0700 |
| x64 | 1 | copy | 1.2106 | 1.1115 | 0.9167 to 0.9552 | 0.7080 | 0.6957 | 0.9826 to 1.0372 |
| x64 | 2 | fixed | 1.1800 | 1.0832 | 0.8985 to 0.9557 | 0.7735 | 0.7668 | 1.0348 to 1.1654 |
| x64 | 2 | copy | 1.1838 | 1.1355 | 0.8946 to 0.9410 | 0.7795 | 0.7226 | 1.0512 to 1.1598 |
| ARM64 | 1 | fixed | 1.1810 | 0.9420 | 0.9058 to 0.9545 | 0.7279 | 0.9960 | 1.0523 to 1.1036 |
| ARM64 | 1 | copy | 1.1904 | 0.9501 | 0.9026 to 0.9266 | 0.7307 | 0.9428 | 1.0606 to 1.1038 |
| ARM64 | 2 | fixed | 1.3224 | 0.9752 | 0.8417 to 0.9104 | 0.6734 | 0.9752 | 1.0972 to 1.1450 |
| ARM64 | 2 | copy | 1.3409 | 0.8956 | 0.8652 to 1.0807 | 0.6607 | 1.1166 | 0.9435 to 1.1315 |

Chat was faster than both copies when it ran first on every host.
At positions 4–7 it was slower in every x64 comparison and all but one
ARM64 comparison. Both builds could improve in absolute terms as the
process handled more requests. For example, on the first ARM64 host the
candidate rose from 153.7 requests/s in position 1 to 182.9 in position 7.
The fixed reference rose from 130.2 to 197.4. Testing only Chat at startup
would miss the change in relative throughput.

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
| x64 | 32 | 1 | 5 | 5 | 0 |
| ARM64 | 30 | 3 | 8 | 2 | 0 |

- **Chat CPU.** ARM64 added 0.618–0.958 ms per validated request
  (1.0711–1.1035). The x64 result varied across hosts. Chat p99 controls
  failed on both architectures.
- **Short standard streams.** ARM64 added 3.16–4.27 ms to p99
  (1.0546–1.0734). The largest directional control ratio was 1.0348.
- **Responses and tools.** ARM64 Responses JSON rate and CPU were mixed,
  even though the isolated request test met both limits. Standard tool
  rate and CPU met their limits on both targets. Keep the mixed and
  invalid tail results below separate from the isolated study.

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
| chat-json | Rate | 1.0150 | 0.9357 to 0.9463 | -18.3 to -10.2 | Miss |
| chat-json | CPU | 1.0211 | 0.9895 to 1.0888 | -0.091 to +0.537 | Mixed |
| chat-json | Peak | 1.0094 | 0.9467 to 0.9647 | -19.3 to -12.1 | Within |
| chat-json | p50 | 1.0174 | 1.0571 to 1.0748 | +0.828 to +1.29 | Within |
| chat-json | p95 | 1.0774 | 1.0071 to 1.0537 | +0.204 to +0.819 | Control failed |
| chat-json | p99 | 1.0917 | 0.9956 to 1.0820 | -0.169 to +4.21 | Control failed |
| standard-short | Rate | 1.0244 | 0.9646 to 0.9853 | -4.52 to -1.43 | Within |
| standard-short | CPU | 1.0205 | 0.8706 to 1.0821 | -1.76 to +0.74 | Mixed |
| standard-short | Peak | 1.0137 | 0.9716 to 0.9877 | -9.97 to -4.53 | Within |
| standard-short | p50 | 1.0208 | 1.0185 to 1.0357 | +0.723 to +1.09 | Within |
| standard-short | p95 | 1.0252 | 0.9760 to 1.0395 | -1.18 to +1.4 | Within |
| standard-short | p99 | 1.0213 | 0.9916 to 1.0224 | -0.695 to +1.53 | Within |
| enhanced-short | Rate | 1.0095 | 0.9909 to 1.0191 | -1.26 to +1.79 | Within |
| enhanced-short | CPU | 1.0119 | 0.8104 to 0.9520 | -3.63 to -1.06 | Within |
| enhanced-short | Peak | 1.0263 | 0.9816 to 0.9939 | -6.38 to -2.11 | Within |
| enhanced-short | p50 | 1.0122 | 0.9898 to 1.0209 | -0.424 to +0.635 | Within |
| enhanced-short | p95 | 1.0123 | 0.9530 to 0.9984 | -2.83 to -0.387 | Within |
| enhanced-short | p99 | 1.0486 | 0.9381 to 1.0260 | -6.37 to +1.07 | Within |
| standard-tools | Rate | 1.0202 | 0.9643 to 0.9907 | -3.76 to -0.928 | Within |
| standard-tools | CPU | 1.0396 | 0.8560 to 1.0263 | -1.98 to +0.208 | Within |
| standard-tools | Peak | 1.0160 | 0.9675 to 1.0022 | -11.4 to +0.691 | Within |
| standard-tools | p50 | 1.0142 | 1.0065 to 1.0339 | +0.259 to +1.32 | Within |
| standard-tools | p95 | 1.0192 | 1.0097 to 1.0170 | +0.464 to +0.816 | Within |
| standard-tools | p99 | 1.0497 | 1.0003 to 1.0330 | -0.015 to +1.45 | Within |
| enhanced-tools | Rate | 1.0150 | 0.9743 to 1.0037 | -3.26 to +0.347 | Within |
| enhanced-tools | CPU | 1.0178 | 0.8277 to 1.0320 | -2.6 to +0.282 | Within |
| enhanced-tools | Peak | 1.0561 | 0.9811 to 1.0059 | -6.58 to +2.07 | Control failed |
| enhanced-tools | p50 | 1.0203 | 1.0085 to 1.0303 | +0.332 to +0.929 | Within |
| enhanced-tools | p95 | 1.0217 | 0.9912 to 1.0172 | -0.443 to +0.602 | Within |
| enhanced-tools | p99 | 1.0520 | 1.0011 to 1.0567 | +0.076 to +3.07 | Control failed |
| responses-json | Rate | 1.0299 | 0.9768 to 1.0279 | -6.98 to +4.64 | Within |
| responses-json | CPU | 1.0410 | 0.8097 to 0.9930 | -2.22 to -0.0972 | Within |
| responses-json | Peak | 1.0192 | 0.9444 to 0.9973 | -20.2 to -1.06 | Within |
| responses-json | p50 | 1.0217 | 0.9678 to 1.0150 | -0.691 to +0.17 | Within |
| responses-json | p95 | 1.0591 | 0.9544 to 1.0013 | -1.73 to +0.146 | Control failed |
| responses-json | p99 | 1.0414 | 1.0126 to 1.0968 | +0.085 to +3.58 | Mixed |
| responses-sse | Rate | 1.0092 | 0.9752 to 0.9878 | -3.11 to -1.26 | Within |
| responses-sse | CPU | 1.0231 | 0.9306 to 1.1000 | -0.842 to +0.879 | Mixed |
| responses-sse | Peak | 1.0349 | 0.9518 to 0.9972 | -17.3 to -1.01 | Within |
| responses-sse | p50 | 1.0086 | 1.0117 to 1.0244 | +0.442 to +0.935 | Within |
| responses-sse | p95 | 1.0258 | 0.9982 to 1.0232 | -0.114 to +0.817 | Within |
| responses-sse | p99 | 1.0494 | 1.0403 to 1.0620 | +1.8 to +3.94 | Mixed |
| process | Ready | 1.0050 | 0.9730 to 0.9975 | -50.6 to -7.38 | Within |

</details>

<details>
<summary>ARM64 measurements</summary>

| Case | Metric | Max control | Candidate ratio | Difference | Decision |
| --- | --- | ---: | --- | --- | --- |
| chat-json | Rate | 1.0248 | 0.9083 to 0.9342 | -16.7 to -12.8 | Miss |
| chat-json | CPU | 1.0300 | 1.0711 to 1.1035 | +0.618 to +0.958 | Miss |
| chat-json | Peak | 1.0183 | 0.9591 to 0.9845 | -15.1 to -5.66 | Within |
| chat-json | p50 | 1.0232 | 1.0783 to 1.1096 | +1.52 to +2.34 | Mixed |
| chat-json | p95 | 1.0377 | 1.0079 to 1.0621 | +0.221 to +1.76 | Within |
| chat-json | p99 | 1.0615 | 1.0286 to 1.1321 | +1.3 to +5.3 | Control failed |
| standard-short | Rate | 1.0135 | 0.9646 to 0.9719 | -3.62 to -2.68 | Within |
| standard-short | CPU | 1.0064 | 1.0136 to 1.0477 | +0.196 to +0.646 | Within |
| standard-short | Peak | 1.0195 | 0.9560 to 0.9814 | -16 to -6.87 | Within |
| standard-short | p50 | 1.0175 | 1.0295 to 1.0418 | +1.23 to +1.71 | Within |
| standard-short | p95 | 1.0178 | 0.9948 to 1.0322 | -0.474 to +1.55 | Within |
| standard-short | p99 | 1.0348 | 1.0546 to 1.0734 | +3.16 to +4.27 | Miss |
| enhanced-short | Rate | 1.0148 | 0.9684 to 0.9798 | -3.23 to -2 | Within |
| enhanced-short | CPU | 1.0308 | 0.9373 to 1.0037 | -1.16 to +0.019 | Within |
| enhanced-short | Peak | 1.0141 | 0.9450 to 0.9821 | -20.5 to -6.72 | Within |
| enhanced-short | p50 | 1.0146 | 1.0219 to 1.0329 | +0.848 to +1.26 | Within |
| enhanced-short | p95 | 1.0212 | 0.9926 to 1.0406 | -0.375 to +1.81 | Within |
| enhanced-short | p99 | 1.0328 | 1.0096 to 1.0634 | +0.459 to +3.49 | Mixed |
| standard-tools | Rate | 1.0086 | 0.9617 to 0.9750 | -3.88 to -2.38 | Within |
| standard-tools | CPU | 1.0195 | 0.9809 to 1.0205 | -0.467 to +0.26 | Within |
| standard-tools | Peak | 1.0402 | 0.9410 to 0.9611 | -21.5 to -14.2 | Within |
| standard-tools | p50 | 1.0088 | 1.0269 to 1.0405 | +1.12 to +1.57 | Within |
| standard-tools | p95 | 1.0261 | 1.0125 to 1.0306 | +0.488 to +1.55 | Within |
| standard-tools | p99 | 1.0272 | 0.9826 to 1.0646 | -1.19 to +4.01 | Mixed |
| enhanced-tools | Rate | 1.0250 | 0.9648 to 0.9934 | -3.57 to -0.603 | Within |
| enhanced-tools | CPU | 1.0369 | 0.9729 to 1.0319 | -0.535 to +0.399 | Within |
| enhanced-tools | Peak | 1.0329 | 0.9401 to 0.9522 | -22.2 to -17.3 | Within |
| enhanced-tools | p50 | 1.0239 | 1.0136 to 1.0397 | +0.582 to +1.59 | Within |
| enhanced-tools | p95 | 1.0186 | 0.9734 to 1.0222 | -1.44 to +0.99 | Within |
| enhanced-tools | p99 | 1.0271 | 1.0254 to 1.0856 | +1.71 to +5.02 | Mixed |
| responses-json | Rate | 1.0233 | 0.9156 to 0.9843 | -17.4 to -3.82 | Mixed |
| responses-json | CPU | 1.0302 | 0.9722 to 1.0515 | -0.344 to +0.434 | Mixed |
| responses-json | Peak | 1.0115 | 0.9659 to 0.9794 | -12.5 to -7.75 | Within |
| responses-json | p50 | 1.0217 | 1.0291 to 1.0991 | +0.513 to +1.82 | Within |
| responses-json | p95 | 1.0466 | 1.0149 to 1.0452 | +0.23 to +1.15 | Within |
| responses-json | p99 | 1.0684 | 0.9547 to 1.0979 | -2.22 to +3.71 | Control failed |
| responses-sse | Rate | 1.0114 | 0.9597 to 0.9891 | -3.87 to -1.12 | Within |
| responses-sse | CPU | 1.0212 | 1.0048 to 1.0630 | +0.0192 to +0.755 | Mixed |
| responses-sse | Peak | 1.0362 | 0.9365 to 0.9642 | -23.8 to -13.2 | Within |
| responses-sse | p50 | 1.0092 | 1.0133 to 1.0418 | +0.503 to +1.7 | Within |
| responses-sse | p95 | 1.0103 | 0.9941 to 1.0393 | -0.267 to +1.84 | Within |
| responses-sse | p99 | 1.0475 | 1.0385 to 1.0691 | +2.21 to +4.21 | Mixed |
| process | Ready | 1.0133 | 0.9865 to 1.0071 | -35.7 to +19.7 | Within |

</details>

## Correctness and replay

All 20 measured arms, including reference copies, reconciled 46,200 calls
and 3.46500000 each. This covers 924,000 calls and 69.30000000 across
isolated stores. No holds or known indeterminate charges remained in
these workloads. Cancellation and wider financial coverage belong to
the separate broad matrix.

The [index](dotnet11-tiered-pgo-mixed.json) preserves every block,
including invalid controls, job and archive links, SHA-256 digests, process
order, per-run values and paired decisions. We checked archive digests,
source and published file bindings and runtime configuration. Replay
reproduced summaries, reconciliation and the recorded decisions. We
also checked process identity, the chronological sequence of warmups
and measurements, request counts, percentiles, rates and server CPU
from the individual windows.

For offline replay keep the original ZIPs and the LF files from
[harness `c10921c2b`](https://github.com/nickna/Conduit/commit/c10921c2bad82228edb1e877dcc6c204e9234d2c).
From that checkout run the following with the saved index and one archive.

```sh
python scripts/qualification/replay_stream.py --index /path/to/dotnet11-tiered-pgo-mixed.json BLOCK.zip
```
