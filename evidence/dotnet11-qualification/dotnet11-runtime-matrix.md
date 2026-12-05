# Managed workloads on native Linux x64 and ARM64

The longer Admin test reproduced a loss in authenticated reads on both
architectures. Reusing EF contexts for detached settings queries brought
throughput and CPU back within the agreed limits on both targets.
Several controlled Gateway results need explicit decisions. **ARM64 used
7.9–12.0% more CPU for a large paced standard stream**, exceeding the 5%
limit against both controls on both comparison VMs. The later broad run
again measured higher CPU. The x64 CPU and peak memory checks for large transfers
remain mixed.

**Responses JSON throughput missed the 95% floor on both targets** in
the final independent comparisons. ARM64 also missed median completion.
**ARM64 standard tool calls missed throughput, p50 and p95**. The x64
tool results are mixed. Review each workload and architecture separately.

See the [release decision](managed-release.md), [managed runbook](../../docs/operations/dotnet11-managed-qualification.md)
and [independent streaming results](dotnet11-streaming-results.md) before
using these measurements. No release exception is granted here.

## What changed

The [initial matrix](https://github.com/nickna/Conduit/actions/runs/47492186541)
at `34bbc520b` predates the stream parser and settings fixes. The
[combined matrix](https://github.com/nickna/Conduit/actions/runs/47496085807)
at `28d4b2e76` includes both. The [final matrix](https://github.com/nickna/Conduit/actions/runs/47499348538)
at `e430f455b` adds the Admin factory correction. Each compares SDK 11.0.100,
runtime 11.0.0 and EF Core 11 to the Responses-corrected `911d7b6bb` control on SDK 10.0.404
and runtime 10.0.15. Keep `f68cb5fae` as a separate failure control. The
[measurement index](dotnet11-runtime-matrix.json) records full source IDs,
job links, hashes and per-workload results.

These are host-published JIT services with default GC, isolated local stores
and synthetic loopback traffic on native Ubuntu 24.04 runners. A ratio compares
the candidate to the corrected control on the *same* VM. Workloads, VMs and
architectures stay separate. Source, dependencies, compiler and runtime
changed together. These results cannot isolate a CLR change or predict
production capacity.

## Authenticated Admin reads

The short broad test gave conflicting signals. The original x64 rate fell
below the 0.95 floor and ARM64 stayed above it. Both used one first request,
100 warmups and 1,000 measured reads per process with eight clients. At about
half a second per measured x64 batch, startup and scheduling can dominate.
Each cell gives the median paired difference and ratio from five process pairs.

| Source | Target | Reads/s | CPU ms/read | Peak MiB | Ready ms |
| --- | --- | ---: | ---: | ---: | ---: |
| `34bbc520b` | x64 | −141 (0.922) | −0.0159 (0.988) | +7.95 (1.034) | +127 (1.058) |
| `34bbc520b` | ARM64 | +26.5 (1.023) | −0.364 (0.849) | +0.328 (1.001) | +131 (1.048) |
| `28d4b2e76` | x64 | +487 (1.288) | −0.344 (0.761) | −1.48 (0.994) | +108 (1.058) |
| `28d4b2e76` | ARM64 | +271 (1.189) | −0.484 (0.734) | −5.85 (0.976) | +104 (1.043) |
| `e430f455b` | x64 | +352 (1.204) | −0.341 (0.759) | −0.848 (0.996) | +138 (1.074) |
| `e430f455b` | ARM64 | +113 (1.084) | −0.349 (0.818) | −2.96 (0.988) | +211 (1.084) |

The [longer test](../../scripts/qualification/AdminCache/README.txt) keeps
the same authenticated request and concurrency. Each VM ran six fresh
processes per variant in balanced order. Throughput and latency cover 20,000
measured reads per process. Server costs include 5,000 warmups, client
lifecycle, observation and background work, divided by 25,000. The separate
first read is outside both windows.

For each metric require identical copies of the corrected control to agree
within 1.05 in **both** directions on two independent control VMs and again
on two comparison VMs. Only call a miss repeatable when both comparisons
against both copies miss the same bound. The maximum control ratio covers all
eight directional medians. Candidate ranges span four medians, one per copy
on each comparison VM. Differences use the units in the metric column.
The index preserves each block and repetition, including inconclusive ones.

| Source and run | Target | Metric | Maximum control | Candidate ratio | Paired difference |
| --- | --- | --- | ---: | ---: | ---: |
| [cf34a1824](https://github.com/nickna/Conduit/actions/runs/47494658352) | x64 | B/read | 1.001 | 1.004–1.008 | +349 to +654 |
| [34bbc520b](https://github.com/nickna/Conduit/actions/runs/47493526671) | x64 | CPU ms/read | 1.012 | 1.089–1.112 | +0.102 to +0.159 |
| [34bbc520b](https://github.com/nickna/Conduit/actions/runs/47493526671) | x64 | reads/s | 1.020 | 0.841–0.876 | −386 to −207 |
| [cf34a1824](https://github.com/nickna/Conduit/actions/runs/47494658352) | ARM64 | B/read | 1.002 | 1.007–1.010 | +594 to +833 |
| [34bbc520b](https://github.com/nickna/Conduit/actions/runs/47493526671) | ARM64 | CPU ms/read | 1.009 | 1.077–1.097 | +0.123 to +0.154 |
| [34bbc520b](https://github.com/nickna/Conduit/actions/runs/47493526671) | ARM64 | reads/s | 1.009 | 0.868–0.889 | −240 to −199 |
| [28d4b2e76](https://github.com/nickna/Conduit/actions/runs/47497249744) | x64 | B/read | 1.001 | 0.381–0.382 | −53,888 to −53,689 |
| [28d4b2e76](https://github.com/nickna/Conduit/actions/runs/47496081612) | x64 | CPU ms/read | 1.044 | 0.798–0.834 | −0.332 to −0.206 |
| [28d4b2e76](https://github.com/nickna/Conduit/actions/runs/47496081612) | x64 | reads/s | 1.033 | 1.034–1.080 | +89.5 to +143 |
| [28d4b2e76](https://github.com/nickna/Conduit/actions/runs/47496084202) | ARM64 | B/read | 1.002 | 0.382–0.384 | −53,358 to −53,138 |
| [28d4b2e76](https://github.com/nickna/Conduit/actions/runs/47496081612) | ARM64 | CPU ms/read | 1.040 | 0.817–0.885 | −0.214 to −0.17 |
| [28d4b2e76](https://github.com/nickna/Conduit/actions/runs/47496081612) | ARM64 | reads/s | 1.049 | 0.980–1.017 | −36.8 to +49.4 |
| [e430f455b](https://github.com/nickna/Conduit/actions/runs/47499313050) | x64 | B/read | 1.001 | 0.381–0.382 | −53,915 to −53,844 |
| [e430f455b](https://github.com/nickna/Conduit/actions/runs/47499308378) | x64 | CPU ms/read | 1.039 | 0.819–0.838 | −0.249 to −0.216 |
| [e430f455b](https://github.com/nickna/Conduit/actions/runs/47499308378) | x64 | reads/s | 1.032 | 1.041–1.077 | +91.4 to +168 |
| [e430f455b](https://github.com/nickna/Conduit/actions/runs/47499313050) | ARM64 | B/read | 1.001 | 0.382–0.382 | −53,426 to −53,272 |
| [e430f455b](https://github.com/nickna/Conduit/actions/runs/47499308378) | ARM64 | CPU ms/read | 1.026 | 0.877–0.891 | −0.194 to −0.168 |
| [e430f455b](https://github.com/nickna/Conduit/actions/runs/47499308378) | ARM64 | reads/s | 1.028 | 0.965–0.992 | −64.3 to −14.1 |

- **Original reads.** Both targets missed rate and CPU repeatedly, even
  after extending warmup. Peak memory, readiness and completion percentiles
  met their limits on both. The allocation run used `cf34a1824`, whose Admin
  and shared application sources match `34bbc520b`.
- **Investigation.** In separate Docker Desktop x64 traces of 40,000 reads,
  inclusive sampled thread time in EF context service initialization rose
  from 5.98 to 7.75 seconds. Samples overlap and include waits. They suggested
  a place to test. In three rotating-order rounds a local 32-context prototype
  exceeded the control rate each time. The [candidate design](../../docs/operations/dotnet11-database-compatibility.md#managed-admin-settings-reads)
  retains up to eight idle contexts and issues fresh SQL on every read.
  Custom factories, writes and Native AOT keep their existing paths.
- **Combined reads.** Throughput, CPU, completion p50/p95/p99, sampled peak
  and readiness met their limits against each copy on each target. All
  identical-copy checks passed for these metrics. Sampled peak memory rose
  by 3.5–4.3% on x64 and 4.6–6.2% on ARM64, within the 10% allowance.
  Separate calibrated allocations fell about 62% per validated read on both.
- **Final reads.** The original override guard could activate a displaced
  factory or resolve a transient replacement twice. The final build compares
  the actual factory passed to the repository against the original instance
  recorded at activation. Both targets met every ordinary and calibrated
  allocation limit again. The short final jobs also met every measurable
  limit on both targets.

### Allocation measurement

The [callback experiment](https://github.com/nickna/Conduit/actions/runs/47493529546)
failed its independent check in all four comparison blocks. Counts reached
only about 95% of the .NET 11 process totals. Preserve those failures.
The separate precise runs require each VM to demonstrate the pinned .NET 10
Server GC omission, restore retired bytes under stable heap inventories and
match independent thread totals within 1%. They use the unmodified precise
process total on .NET 11. See the [counter checks](../../scripts/qualification/retired_heaps.py).
Only the allocation comparison uses these instrumented runs.

The [first combined x64 dispatch](https://github.com/nickna/Conduit/actions/runs/47496084202/job/145599395824)
stopped before candidate measurement. One VM expanded from one to four
active heaps, then kept four throughout all 12 attempts. No heap retired.
That calibration cannot validate the correction. The index preserves the
failure and the other control. The [new x64 dispatch](https://github.com/nickna/Conduit/actions/runs/47497249744)
started over with two new control VMs. All four VMs calibrated successfully
and passed both control directions. ARM64 completed independently in the
first dispatch.

## Pricing, cache ownership and timing collection

The cache probes checked logical fills, local hits, cross-process Redis hits
and caller mutation isolation. Each pricing cell gives control → candidate
median p50 in µs, then median paired difference and ratio. Each state had
1,000 samples in each of five processes.

| Source | Target | Cold fill | Local hit | Redis hit |
| --- | --- | ---: | ---: | ---: |
| `34bbc520b` | x64 | 631.7 → 796.1, +144 (1.233) | 23.6 → 33.5, +8.8 (1.379) | 419.5 → 590.8, +162 (1.385) |
| `34bbc520b` | ARM64 | 733.2 → 967.0, +234 (1.319) | 24.2 → 36.7, +11.8 (1.488) | 465.5 → 558.3, +114 (1.256) |
| `28d4b2e76` | x64 | 511.7 → 698.9, +172 (1.324) | 31.5 → 36.8, +5.1 (1.160) | 414.8 → 602.4, +167 (1.402) |
| `28d4b2e76` | ARM64 | 635.9 → 890.9, +252 (1.401) | 23.9 → 34.5, +10 (1.408) | 396.2 → 686.2, +295 (1.744) |
| `e430f455b` | x64 | 553.1 → 692.6, +159 (1.294) | 33.0 → 36.4, +3.3 (1.095) | 366.8 → 605.0, +236 (1.645) |
| `e430f455b` | ARM64 | 694.1 → 902.8, +218 (1.314) | 23.6 → 36.2, +12.3 (1.528) | 412.4 → 755.8, +320 (1.733) |

All paired median ratios exceed one. Individual final x64 local-hit pairs
went in both directions. A local hit already avoids wire decoding.
The isolated timings do not identify one cause. Retain private caller graphs
under [ADR 0010](../../docs/decisions/0010-gateway-pricing-ownership.md).
In its separate full-request study, copying took less than 0.08% of elapsed
request time for the measured shapes. Recheck that share for different graph
sizes or hit mixes.

The frozen collector probe emulates an older per-chunk snapshot loop.
For 10,000 chunks its median thread-local allocation fell from 1,193,551,440
to 1,040,256 bytes per stream on both targets. Taking only the final snapshot
used 256 bytes on the candidate. Since [#1788](https://github.com/nickna/Conduit/pull/1788)
the endpoint checks a flag and the collector keeps bounded state. Neither
loop measures current network delivery.

## Slow readers

With a 64 KiB receive buffer request (Linux reported 128 KiB), each pair used
one stream per case with 10,000 chunks of 1 KiB each. The paced reader delays
2 ms after reads of up to 4,096 bytes. The table shows how much longer the
provider spent between first content write and last flush under pacing.
Each cell gives median paced/fast ratios for the corrected control / candidate.
Longer spans are consistent with pressure reaching the provider. Buffering
and scheduling can affect these spans. One stream per repetition cannot
estimate tail latency.

| Source | Target | Standard | Enhanced |
| --- | --- | ---: | ---: |
| `34bbc520b` | x64 | 63.9 / 29.7 | 17.4 / 64.6 |
| `34bbc520b` | ARM64 | 27.2 / 27.6 | 13.6 / 22.3 |
| `28d4b2e76` | x64 | 56.1 / 63.7 | 18.0 / 103.6 |
| `28d4b2e76` | ARM64 | 22.7 / 74.2 | 13.9 / 78.7 |
| `e430f455b` | x64 | 57.6 / 74.1 | 18.5 / 88.7 |
| `e430f455b` | ARM64 | 24.6 / 65.4 | 14.0 / 67.6 |

The initial and combined matrices flagged CPU on the paced standard stream for both targets.
The combined medians rose by 463 ms per stream on x64 and 365 ms on ARM64.
The x64 paired ratios ranged from 0.855 to 1.129. ARM64 ranged from 1.003 to
1.089. These runs also flagged sampled peak memory on the paced enhanced
stream on x64. The combined median rose by 37.5 MiB, with ratios of
1.070–1.150. The final matrix again flagged standard paced CPU on both
targets (+470 ms x64, +854 ms ARM64) and enhanced paced peak on both
(+32.8 MiB x64, +34.3 MiB ARM64). ARM64 enhanced peak has no independent
control in this study.
The [smaller slow-reader test](../../scripts/qualification/slowReader.json)
uses 1,000 shorter chunks and eight clients.

### Independent 64 KiB checks

We tested `28d4b2e76` with harness `bdff2202e`. The later factory correction
affects Admin registration and a shared repository overload. Gateway keeps
its ordinary factory and the parser stayed unchanged. Use the final broad
jobs for the later binary. We kept the paced parameters, deadlines and client
on fresh processes with no preceding cases. This isolates a single large
transfer. The broad jobs rotate four cases in each process.
The [protocol](../../scripts/qualification/README.md) selects CPU ms per
standard stream on [both targets](https://github.com/nickna/Conduit/actions/runs/47498870145)
and sampled peak MiB on [x64 enhanced streams](https://github.com/nickna/Conduit/actions/runs/47498874410).
The same 1.05 identical-copy requirement applies to each metric. The
candidate limits are 1.05 for CPU and 1.10 for peak. The table shows each
independent VM with both directional control medians. Candidate cells give
the absolute paired difference and ratio against each copy when measured.

| Target | Metric | Block | Copy / fixed | Fixed / copy | Against fixed | Against copy |
| --- | --- | --- | ---: | ---: | ---: | ---: |
| x64 | CPU ms | [control 1](https://github.com/nickna/Conduit/actions/runs/47498870145/job/145608121636) | 1.0035 | 0.9969 | — | — |
| x64 | CPU ms | [control 2](https://github.com/nickna/Conduit/actions/runs/47498870145/job/145608121582) | 0.9885 | 1.0116 | — | — |
| x64 | CPU ms | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47498870145/job/145610877427) | 0.9755 | 1.0256 | +680 (1.0745) | +456 (1.0451) |
| x64 | CPU ms | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47498870145/job/145610877445) | 1.0329 | 0.9686 | +1,035 (1.1307) | +383 (1.0473) |
| x64 | Peak MiB | [control 1](https://github.com/nickna/Conduit/actions/runs/47498874410/job/145608134432) | 1.0017 | 0.9983 | — | — |
| x64 | Peak MiB | [control 2](https://github.com/nickna/Conduit/actions/runs/47498874410/job/145608134664) | 0.9731 | 1.0279 | — | — |
| x64 | Peak MiB | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47498874410/job/145610695233) | 0.9997 | 1.0003 | +12.1 (1.0372) | +13 (1.0403) |
| x64 | Peak MiB | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47498874410/job/145610695184) | 0.9970 | 1.0030 | +31.2 (1.1003) | +28.3 (1.0874) |
| ARM64 | CPU ms | [control 1](https://github.com/nickna/Conduit/actions/runs/47498870145/job/145608121547) | 1.0160 | 0.9846 | — | — |
| ARM64 | CPU ms | [control 2](https://github.com/nickna/Conduit/actions/runs/47498870145/job/145608121346) | 0.9985 | 1.0015 | — | — |
| ARM64 | CPU ms | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47498870145/job/145610857878) | 0.9855 | 1.0152 | +349 (1.0788) | +381 (1.0838) |
| ARM64 | CPU ms | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47498870145/job/145610857870) | 1.0225 | 0.9781 | +895 (1.1195) | +625 (1.0812) |

- **ARM64 standard CPU repeatedly exceeded 1.05.** All control directions
  met 1.05. The candidate used 349–895 ms more CPU per validated stream
  across the four comparisons. Completion shifted by −7 to +105 ms over
  about 27 seconds. Each stream delivered 12,219,689 bytes through the same
  reported 128 KiB buffer. GC pause differences of −2 to +6 ms are small
  relative to the CPU changes. These are whole-process CPU windows,
  including first-use work and activity while waiting on the reader.
  They cannot attribute the difference to GC, tiering or request code.
  Keep this miss open for a fix and retest or an explicit target-specific
  decision. Similar client completion times alone cannot justify it.
- **x64 standard CPU remains undecided.** Both comparison blocks missed
  against one copy and met the limit against the other, despite passing
  the control check. Preserve the broad signal and retest under relevant
  pacing and process age.
- **x64 enhanced peak remains undecided.** All control directions passed,
  but one candidate comparison reached 1.1003 against the 1.10 ceiling.
  Keep the unrounded result. A one-stream high-water mark after restart
  cannot predict the memory needed for concurrent slow readers.

All focused pressure arms reconciled six charges totaling 0.00045000
per arm in each block. No threshold was relaxed.

### Spend and the smaller receive buffer

Every broad 64 KiB cohort completed all 20 requests per job, drained known spend
and reconciled exactly 0.00150000. The separate fast-reader diagnostic
had a 120-second deadline. It requested 8 KiB (Linux reported 16 KiB) and used one request per cohort.
It omitted spend drain and financial qualification. Completion times in
seconds below do not resolve the [four historical deadline failures](dotnet11-phase2-native-pressure8-v2.json).
Test real network pacing, concurrent readers and deployment deadlines
before inferring capacity.

| Source | Target | Legacy | Corrected | Candidate |
| --- | --- | ---: | ---: | ---: |
| `34bbc520b` | x64 | 1.75 | 1.80 | 1.72 |
| `34bbc520b` | ARM64 | 2.64 | 8.47 | 2.91 |
| `28d4b2e76` | x64 | 2.79 | 2.76 | 2.55 |
| `28d4b2e76` | ARM64 | 2.62 | 2.49 | 2.59 |
| `e430f455b` | x64 | 2.86 | 3.08 | 2.75 |
| `e430f455b` | ARM64 | 2.47 | 2.64 | 2.66 |

## Expanded Responses and tool comparisons

On `e430f455b` harness `360d2410c` ran [independent core checks](../../scripts/qualification/README.md)
with the expanded request shapes, four clients, 100 warmups and 1,000 measured
requests per fresh process. Each process served just Responses JSON (`resp`)
or standard SSE with tool calls (`tool`). In the broad jobs each process served several cases in rotating order.
Each completed arm settled 6,600 calls and 0.49500000 exactly per VM. The
same six-repetition design and 1.05 bidirectional control requirement as Admin
apply here. Rate is primary. Other metrics have separate control checks.

- **Responses JSON.** The candidate fell below 0.95 of each control’s
  rate on both comparison VMs for both targets. It completed
  7.08–11.5 fewer requests/s on x64 and 7.96–11.3 fewer on ARM64. On x64
  the absolute allowance covered the median latency increase. On ARM64
  all four p50 comparisons missed even with that allowance. CPU was mixed
  on both. Keep the rate misses and ARM64 median open for a measured fix
  or a named exception. The lab includes the complete Gateway request
  path and accounting. It cannot attribute the change to serialization,
  pricing or persistence without separate profiling.
- **Standard tools.** On x64 the first comparison VM met the rate and CPU
  limits against both copies. The second missed both. The p99 pattern
  reversed between VMs. ARM64 missed rate, p50 and p95 against both
  controls in both comparisons. Each metric passed its independent
  control checks. Record a fix and retest or an explicit decision for
  each repeated miss. CPU and p99 were mixed on ARM64 too.
- **Tail limits.** The x64 identical copies disagreed by more than 5% on
  Responses p95 and p99 and on tool p95. ARM64 Responses p99 also failed
  that check. More samples inside each process did not remove the need to
  measure variation between identical builds.

The table gives the largest identical-copy ratio, then the range of candidate
comparisons against each copy. Differences are paired medians in requests/s
for rate, MiB for sampled peak and ms for CPU/request, completion or readiness.
A failed control makes the candidate range descriptive. Incomplete and mixed
outcomes stay undecided. The index preserves every comparison and job link.
First content stays descriptive and these runs cannot qualify allocation.

| Target | Run | Metric | Max control | Candidate ratio | Difference | Result |
| --- | --- | --- | ---: | ---: | ---: | --- |
| x64 | [resp](https://github.com/nickna/Conduit/actions/runs/47501517590) | Rate | 1.0068 | 0.9315 to 0.9417 | -11.5 to -7.08 | Miss |
| x64 | [resp](https://github.com/nickna/Conduit/actions/runs/47501517590) | CPU | 1.0092 | 1.0339 to 1.0635 | +0.643 to +0.871 | Mixed |
| x64 | [resp](https://github.com/nickna/Conduit/actions/runs/47501517590) | Peak | 1.0088 | 1.0237 to 1.0325 | +7.7 to +10.7 | Within |
| x64 | [resp](https://github.com/nickna/Conduit/actions/runs/47501517590) | p50 | 1.0079 | 1.0541 to 1.0588 | +1.18 to +1.79 | Within |
| x64 | [resp](https://github.com/nickna/Conduit/actions/runs/47501517590) | p95 | 1.0517 | 1.0204 to 1.0496 | +0.968 to +2.32 | Control failed |
| x64 | [resp](https://github.com/nickna/Conduit/actions/runs/47501517590) | p99 | 1.0585 | 1.0421 to 1.0968 | +2.63 to +6.5 | Control failed |
| x64 | [resp](https://github.com/nickna/Conduit/actions/runs/47501517590) | Ready | 1.0170 | 1.0232 to 1.0580 | +44 to +163 | Within |
| x64 | [tool](https://github.com/nickna/Conduit/actions/runs/47501521084) | Rate | 1.0171 | 0.9440 to 0.9623 | -5.41 to -3.57 | Mixed |
| x64 | [tool](https://github.com/nickna/Conduit/actions/runs/47501521084) | CPU | 1.0218 | 1.0238 to 1.0614 | +0.399 to +1.18 | Mixed |
| x64 | [tool](https://github.com/nickna/Conduit/actions/runs/47501521084) | Peak | 1.0196 | 1.0199 to 1.0378 | +6.61 to +12.4 | Within |
| x64 | [tool](https://github.com/nickna/Conduit/actions/runs/47501521084) | p50 | 1.0198 | 1.0348 to 1.0475 | +1.41 to +1.88 | Within |
| x64 | [tool](https://github.com/nickna/Conduit/actions/runs/47501521084) | p95 | 1.0571 | 1.0037 to 1.0808 | +0.167 to +4.03 | Control failed |
| x64 | [tool](https://github.com/nickna/Conduit/actions/runs/47501521084) | p99 | 1.0320 | 1.0264 to 1.0988 | +2.06 to +6.82 | Mixed |
| x64 | [tool](https://github.com/nickna/Conduit/actions/runs/47501521084) | Ready | 1.0284 | 1.0085 to 1.0250 | +16.2 to +40.2 | Within |
| ARM64 | [resp](https://github.com/nickna/Conduit/actions/runs/47501517590) | Rate | 1.0160 | 0.9144 to 0.9389 | -11.3 to -7.96 | Miss |
| ARM64 | [resp](https://github.com/nickna/Conduit/actions/runs/47501517590) | CPU | 1.0173 | 1.0438 to 1.0805 | +0.793 to +1.42 | Mixed |
| ARM64 | [resp](https://github.com/nickna/Conduit/actions/runs/47501517590) | Peak | 1.0110 | 1.0204 to 1.0284 | +6.83 to +9.51 | Within |
| ARM64 | [resp](https://github.com/nickna/Conduit/actions/runs/47501517590) | p50 | 1.0129 | 1.0657 to 1.0931 | +2.02 to +2.62 | Miss |
| ARM64 | [resp](https://github.com/nickna/Conduit/actions/runs/47501517590) | p95 | 1.0412 | 0.9904 to 1.0742 | -0.393 to +3.02 | Mixed |
| ARM64 | [resp](https://github.com/nickna/Conduit/actions/runs/47501517590) | p99 | 1.0536 | 0.9954 to 1.0270 | -0.347 to +2.03 | Control failed |
| ARM64 | [resp](https://github.com/nickna/Conduit/actions/runs/47501517590) | Ready | 1.0134 | 1.0355 to 1.0475 | +98.9 to +131 | Within |
| ARM64 | [tool](https://github.com/nickna/Conduit/actions/runs/47501521084) | Rate | 1.0187 | 0.9231 to 0.9383 | -6.01 to -4.14 | Miss |
| ARM64 | [tool](https://github.com/nickna/Conduit/actions/runs/47501521084) | CPU | 1.0213 | 1.0495 to 1.0537 | +1.27 to +1.67 | Mixed |
| ARM64 | [tool](https://github.com/nickna/Conduit/actions/runs/47501521084) | Peak | 1.0327 | 1.0121 to 1.0339 | +4.25 to +11.5 | Within |
| ARM64 | [tool](https://github.com/nickna/Conduit/actions/runs/47501521084) | p50 | 1.0200 | 1.0557 to 1.0795 | +3.2 to +3.94 | Miss |
| ARM64 | [tool](https://github.com/nickna/Conduit/actions/runs/47501521084) | p95 | 1.0352 | 1.0559 to 1.0673 | +3.97 to +4.54 | Miss |
| ARM64 | [tool](https://github.com/nickna/Conduit/actions/runs/47501521084) | p99 | 1.0261 | 1.0382 to 1.0745 | +3.65 to +6.93 | Mixed |
| ARM64 | [tool](https://github.com/nickna/Conduit/actions/runs/47501521084) | Ready | 1.0068 | 1.0391 to 1.0556 | +115 to +164 | Within |

## Gateway requests and accounting

Each main job ran 23 cases, then repeated seven core cases at 1,000 requests
per process on the corrected and candidate builds. Each of these two builds
validated 4,770 main and 35,000 expanded observations. Including warmups
each had 44,110 client observations. The separate expanded windows
provide enough requests to inspect p99 on those seven cases.

- **x64.** In the final main test the two-client slow stream used 174 ms
  more CPU per request (1.712) across just ten measured requests per process.
  Chat JSON and Responses SSE p95 rose 10.8 and 11.2 ms. Four clients
  sending 8 MiB audio lost 2.46 requests/s (0.916) and used 8.47 ms more
  CPU per request. In the expanded set, misses clustered in short enhanced
  streams and tool calls. Expanded Responses JSON stayed within limits
  there, despite the repeatable loss when run alone.
- **ARM64.** The two-client slow stream used 130 ms more CPU (1.329).
  The 10,000-chunk standard stream lost 0.281 requests/s (0.880) and
  added 40.4 ms to p50 and 70.2 ms of CPU per request. Each process
  measured only two of those long requests. Four clients sending 8 MiB
  audio lost 1.48 requests/s (0.910) and added 15.4 ms to p50. In the
  expanded set only Responses JSON rate missed (0.942). Standard tools
  missed repeatedly when run alone.

Prioritize relevant misses for deployment-specific checks. Repeat one
workload at a time with independent identical copies and both directions
checked, reporting restarts and sustained traffic separately. See the
[local CPU profiles](dotnet11-jit-diagnostics.md) for measured changes during
warmup and the [streaming results](dotnet11-streaming-results.md) for which
specific variants have controlled evidence.

Both corrected and candidate builds drained known persisted spend on each
target. Expected recorded cost, logs and ledger debit agreed at 3.76443750.
**Full reconciliation remains false.** Preserve the 2.2768000 in holds,
including unresolved after-usage cases. Each job counted 55 cancellations
before usage and 55 after usage per build, with 0.004125 of known indeterminate
cost. A successful drain cannot decide unsettled requests. The legacy build
reproduced five Responses failures and the missing known charge of 0.00037500
per job. Its conservation of recorded amounts does not cover that omission.

## Broad results outside limits

These are investigation signals. The broad jobs lack the independent
identical-copy checks in [#1783](https://github.com/nickna/Conduit/issues/1783),
where earlier comparisons sometimes missed even between identical builds.
Do not waive a bound, identify a regression or transfer a focused result to
another workload on this basis alone.

Each entry is the signed median of five paired candidate-minus-control
differences, followed by the median paired ratio. Rate is validated requests/s,
CPU is server ms/validated request, peak is sampled working set in MiB and
times are ms. The floor is 0.95 for rate. Ceilings are 1.05 for CPU and bytes
and 1.10 for peak. For completion percentiles allow the larger of 5% or 2 ms,
and for readiness the larger of 10% or 50 ms, applying the allowance within
each pair. Require 100 samples per run for p95 and 1,000 for p99. First
content is descriptive. Bounds use unrounded values. Even positive .NET 10 raw Server GC deltas can omit
retired heaps, so broad service allocation remains unavailable. See the
index for all outcomes, sample counts and missing metrics.

<details>
<summary>Every broad comparison outside the working limits, by source and target</summary>

| Source | Target | Workload | Paired difference (ratio) |
| --- | --- | --- | --- |
| `34bbc520b` | x64 | admin-setting-read | rate −141 (0.9221) |
| `34bbc520b` | x64 | chat-json | rate −10.7 (0.9327), CPU +1.01 (1.1163) |
| `34bbc520b` | x64 | enhanced-short | rate −4.38 (0.9493), p50 +2.37 (1.0619), p95 +6.01 (1.1448), CPU +0.758 (1.0693) |
| `34bbc520b` | x64 | standard-tools | p95 +3.5 (1.0622) |
| `34bbc520b` | x64 | enhanced-tools | rate −4.43 (0.9419), p95 +8.01 (1.1661), CPU +1.58 (1.0818) |
| `34bbc520b` | x64 | responses-json | rate −14 (0.9133), p50 +2.61 (1.1240), p95 +3.78 (1.0867), CPU +1.26 (1.0823) |
| `34bbc520b` | x64 | responses-sse | p50 +2.21 (1.0548) |
| `34bbc520b` | x64 | standard-100 | CPU +1.27 (1.0609) |
| `34bbc520b` | x64 | standard-1000 | rate −5.01 (0.8180), p50 +12 (1.1175), CPU +9.64 (1.1201) |
| `34bbc520b` | x64 | standard-10000 | rate −0.947 (0.7662), p50 +90.7 (1.4465), CPU +165 (1.2840) |
| `34bbc520b` | x64 | standard-slow | CPU +128 (1.5928) |
| `34bbc520b` | x64 | enhanced-bursts | CPU +0.744 (1.0698) |
| `34bbc520b` | x64 | cancel-before-usage | CPU +4.41 (1.0565) |
| `34bbc520b` | x64 | audio-8MiB-c1 | p50 +4.27 (1.0804) |
| `34bbc520b` | x64 | audio-1MiB-c4 | rate −5.28 (0.9479), p50 +2.99 (1.1098), CPU +2.37 (1.1201) |
| `34bbc520b` | x64 | audio-8MiB-c4 | CPU +4.16 (1.0596) |
| `34bbc520b` | x64 | core chat-json | p99 +2.09 (1.0658) |
| `34bbc520b` | x64 | core standard-short | CPU +0.456 (1.0527) |
| `34bbc520b` | x64 | core enhanced-short | rate −5.77 (0.9488), p95 +2.67 (1.0746), CPU +2.13 (1.1129) |
| `34bbc520b` | x64 | core standard-tools | rate −4.84 (0.9488), p95 +2.82 (1.0529), CPU +1.45 (1.0750) |
| `34bbc520b` | x64 | core enhanced-tools | p99 +2.8 (1.0596), CPU +1.38 (1.0749) |
| `34bbc520b` | x64 | core responses-json | rate −17 (0.9404), p95 +2.54 (1.1190), p99 +3.41 (1.1005), CPU +0.456 (1.0709) |
| `34bbc520b` | x64 | core responses-sse | rate −7.13 (0.9443), p95 +3.16 (1.0880), p99 +3.32 (1.0749), CPU +0.572 (1.0658) |
| `34bbc520b` | x64 | pressure-standard-paced | CPU +652 (1.1032) |
| `34bbc520b` | x64 | pressure-enhanced-paced | peak +42.6 (1.1384) |
| `34bbc520b` | ARM64 | chat-json | rate −16.8 (0.8916), p50 +2.35 (1.1204), p95 +2.02 (1.0546), CPU +1.31 (1.1163), peak +43.4 (1.1070) |
| `34bbc520b` | ARM64 | standard-short | rate −5.66 (0.9397), p50 +2.1 (1.0527) |
| `34bbc520b` | ARM64 | enhanced-short | rate −6.02 (0.9157), CPU +2.01 (1.0748) |
| `34bbc520b` | ARM64 | standard-tools | rate −6.27 (0.9133), p50 +4.5 (1.0893), CPU +1.82 (1.0606) |
| `34bbc520b` | ARM64 | enhanced-tools | rate −7.42 (0.8933), p50 +5.45 (1.1024), p95 +15.1 (1.2361) |
| `34bbc520b` | ARM64 | responses-json | rate −12.6 (0.8967), p50 +4.67 (1.1641), CPU +2.18 (1.1222) |
| `34bbc520b` | ARM64 | responses-sse | rate −7.57 (0.9013), p50 +6.31 (1.1353), p95 +4.13 (1.0593), CPU +2.99 (1.1154) |
| `34bbc520b` | ARM64 | standard-100 | rate −8.89 (0.8807), p50 +7.97 (1.2644), CPU +3.11 (1.1067) |
| `34bbc520b` | ARM64 | standard-1000 | rate −5.01 (0.7913), p50 +38.8 (1.2766), CPU +47.5 (1.6471) |
| `34bbc520b` | ARM64 | standard-10000 | rate −1.2 (0.5663), p50 +217 (1.7159), CPU +467 (1.5005) |
| `34bbc520b` | ARM64 | standard-bursts | rate −3.26 (0.9297), p50 +4.29 (1.0549), CPU +4.61 (1.1151) |
| `34bbc520b` | ARM64 | standard-slow | CPU +133 (1.3320) |
| `34bbc520b` | ARM64 | enhanced-100 | rate −5.36 (0.9474), p50 +2.1 (1.0817) |
| `34bbc520b` | ARM64 | audio-1MiB-c4 | peak +40.5 (1.1013) |
| `34bbc520b` | ARM64 | core chat-json | rate −12.2 (0.9317), p99 +2.15 (1.0529) |
| `34bbc520b` | ARM64 | core enhanced-short | rate −4.53 (0.9492), p50 +2.28 (1.0560), CPU +1.85 (1.1011) |
| `34bbc520b` | ARM64 | core standard-tools | rate −4.81 (0.9495) |
| `34bbc520b` | ARM64 | pressure-standard-fast | rate −0.0698 (0.9485), p50 +28.6 (1.0545), CPU +56.4 (1.0791) |
| `34bbc520b` | ARM64 | pressure-standard-paced | CPU +528 (1.0712) |
| `34bbc520b` | ARM64 | pressure-enhanced-paced | peak +33.5 (1.1028) |
| `28d4b2e76` | x64 | chat-json | rate −25.8 (0.8884), p95 +6.11 (1.2894), CPU +0.869 (1.1339) |
| `28d4b2e76` | x64 | standard-tools | rate −5.87 (0.9391), p50 +2.12 (1.0548), p95 +3.93 (1.0851) |
| `28d4b2e76` | x64 | enhanced-tools | p50 +3.22 (1.0855), p95 +8.73 (1.1535) |
| `28d4b2e76` | x64 | responses-json | rate −14.6 (0.9164), p95 +2.63 (1.0902) |
| `28d4b2e76` | x64 | responses-sse | p95 +5.01 (1.1020) |
| `28d4b2e76` | x64 | standard-100 | rate −15.3 (0.8638), p50 +3.14 (1.1494), CPU +3.11 (1.1884) |
| `28d4b2e76` | x64 | standard-1000 | rate −2 (0.9439) |
| `28d4b2e76` | x64 | standard-10000 | rate −0.93 (0.8431), p50 +27.9 (1.1685), CPU +43.8 (1.0887) |
| `28d4b2e76` | x64 | standard-bursts | rate −3.82 (0.9343), p50 +4.48 (1.0766), CPU +3.05 (1.1513) |
| `28d4b2e76` | x64 | standard-slow | CPU +112 (1.5493) |
| `28d4b2e76` | x64 | enhanced-100 | rate −12.8 (0.9208) |
| `28d4b2e76` | x64 | audio-8MiB-c1 | peak +48 (1.1271) |
| `28d4b2e76` | x64 | audio-1MiB-c4 | rate −9.09 (0.9117), CPU +2.56 (1.1761), peak +50.1 (1.1332) |
| `28d4b2e76` | x64 | audio-8MiB-c4 | rate −0.968 (0.9376) |
| `28d4b2e76` | x64 | core chat-json | rate −12.2 (0.9360) |
| `28d4b2e76` | x64 | core standard-short | p99 +3.09 (1.0730) |
| `28d4b2e76` | x64 | core standard-tools | rate −8.71 (0.9239), p95 +6.5 (1.1274), CPU +0.523 (1.0610) |
| `28d4b2e76` | x64 | core enhanced-tools | CPU +0.642 (1.0787) |
| `28d4b2e76` | x64 | core responses-json | rate −29.2 (0.8916), p95 +2.69 (1.1116), p99 +5.65 (1.1544), CPU +1.04 (1.1359) |
| `28d4b2e76` | x64 | core responses-sse | p95 +2.42 (1.0596) |
| `28d4b2e76` | x64 | pressure-standard-paced | CPU +463 (1.0801) |
| `28d4b2e76` | x64 | pressure-enhanced-paced | peak +37.5 (1.1211) |
| `28d4b2e76` | ARM64 | chat-json | p95 +3.43 (1.1058) |
| `28d4b2e76` | ARM64 | standard-short | p95 +17.9 (1.3288) |
| `28d4b2e76` | ARM64 | enhanced-short | rate −5.26 (0.9351), p50 +2.88 (1.0693) |
| `28d4b2e76` | ARM64 | standard-tools | p50 +4.37 (1.0757) |
| `28d4b2e76` | ARM64 | responses-json | rate −14 (0.8812), p50 +3.11 (1.1066), CPU +1.15 (1.0579) |
| `28d4b2e76` | ARM64 | responses-sse | rate −7.14 (0.9091), p50 +4.7 (1.1005), p95 +9.35 (1.1670), CPU +1.94 (1.0743) |
| `28d4b2e76` | ARM64 | standard-100 | rate −6.05 (0.9184) |
| `28d4b2e76` | ARM64 | standard-1000 | rate −3.83 (0.8494), CPU +17.8 (1.2349) |
| `28d4b2e76` | ARM64 | standard-10000 | rate −0.562 (0.7898), p50 +91.4 (1.2281), CPU +179 (1.2242) |
| `28d4b2e76` | ARM64 | standard-bursts | rate −3.46 (0.9307), p50 +5.88 (1.0820) |
| `28d4b2e76` | ARM64 | standard-slow | CPU +161 (1.3757) |
| `28d4b2e76` | ARM64 | audio-8MiB-c1 | CPU +10 (1.0681), peak +41.9 (1.1004) |
| `28d4b2e76` | ARM64 | audio-1MiB-c4 | rate −4.76 (0.9372), CPU +2.71 (1.1191), peak +42 (1.1130) |
| `28d4b2e76` | ARM64 | audio-8MiB-c4 | p50 +12.7 (1.0698) |
| `28d4b2e76` | ARM64 | core chat-json | rate −11.8 (0.9351) |
| `28d4b2e76` | ARM64 | core standard-short | rate −4.92 (0.9323), p50 +3.26 (1.0602), p95 +3.51 (1.0529), p99 +6.46 (1.1091) |
| `28d4b2e76` | ARM64 | core enhanced-short | rate −5.56 (0.9309), p50 +3.05 (1.0675), p95 +4.7 (1.0897), p99 +7.79 (1.1248), CPU +1.39 (1.0900) |
| `28d4b2e76` | ARM64 | core standard-tools | p99 +3.88 (1.0653) |
| `28d4b2e76` | ARM64 | core enhanced-tools | p95 +3.66 (1.0763) |
| `28d4b2e76` | ARM64 | core responses-json | rate −12.3 (0.9311) |
| `28d4b2e76` | ARM64 | pressure-standard-paced | CPU +365 (1.0774) |
| `e430f455b` | x64 | chat-json | rate −16.4 (0.9224), p95 +10.8 (1.5212), CPU +1.14 (1.1121) |
| `e430f455b` | x64 | standard-short | p95 +7.2 (1.1286) |
| `e430f455b` | x64 | enhanced-short | p95 +8.67 (1.2076), CPU +0.477 (1.0532) |
| `e430f455b` | x64 | enhanced-tools | p95 +9.3 (1.1653), CPU +3.47 (1.1846) |
| `e430f455b` | x64 | responses-json | rate −12.5 (0.9190), p50 +2.04 (1.0890), p95 +5.17 (1.1447), CPU +1.55 (1.1108) |
| `e430f455b` | x64 | responses-sse | rate −8.36 (0.9082), p50 +4.57 (1.1150), p95 +11.2 (1.2284), CPU +1.59 (1.0756) |
| `e430f455b` | x64 | standard-100 | rate −5.54 (0.9363), p50 +2.21 (1.0624) |
| `e430f455b` | x64 | standard-1000 | rate −1.92 (0.9270) |
| `e430f455b` | x64 | standard-10000 | peak +33.6 (1.1048) |
| `e430f455b` | x64 | standard-bursts | p50 +3.37 (1.0557) |
| `e430f455b` | x64 | standard-slow | CPU +174 (1.7116) |
| `e430f455b` | x64 | enhanced-100 | p50 +3.23 (1.1865), CPU +0.72 (1.0576) |
| `e430f455b` | x64 | cancel-before-usage | CPU +5.25 (1.0642) |
| `e430f455b` | x64 | audio-1MiB-c1 | CPU +2.56 (1.1296) |
| `e430f455b` | x64 | audio-8MiB-c1 | p50 +2.97 (1.0529), CPU +6.69 (1.0698) |
| `e430f455b` | x64 | audio-1MiB-c4 | rate −5.84 (0.9398), CPU +1.31 (1.0761) |
| `e430f455b` | x64 | audio-8MiB-c4 | rate −2.46 (0.9159), CPU +8.47 (1.1276) |
| `e430f455b` | x64 | core enhanced-short | p99 +2.78 (1.0511), CPU +0.571 (1.0649) |
| `e430f455b` | x64 | core standard-tools | p95 +2.89 (1.0721), p99 +4.38 (1.0918) |
| `e430f455b` | x64 | core enhanced-tools | p95 +3.02 (1.0563), p99 +4.17 (1.0540), CPU +1.39 (1.0713) |
| `e430f455b` | x64 | pressure-standard-paced | CPU +470 (1.0942) |
| `e430f455b` | x64 | pressure-enhanced-paced | peak +32.8 (1.1006) |
| `e430f455b` | ARM64 | chat-json | rate −10.5 (0.9357), p95 +7.92 (1.1175), CPU +0.781 (1.0751) |
| `e430f455b` | ARM64 | standard-short | p95 +3.95 (1.0721) |
| `e430f455b` | ARM64 | standard-tools | p95 +8.13 (1.1366) |
| `e430f455b` | ARM64 | enhanced-tools | rate −3.85 (0.9481), p50 +4.56 (1.0796) |
| `e430f455b` | ARM64 | responses-json | rate −11.3 (0.9103), p50 +2.7 (1.0975) |
| `e430f455b` | ARM64 | responses-sse | p50 +2.95 (1.0608), p95 +6.55 (1.1105), CPU +1.6 (1.0674) |
| `e430f455b` | ARM64 | standard-100 | rate −4.02 (0.9479), p50 +5.76 (1.1707), CPU +3.1 (1.1070) |
| `e430f455b` | ARM64 | standard-1000 | rate −2.45 (0.8945), p50 +19.4 (1.1616) |
| `e430f455b` | ARM64 | standard-10000 | rate −0.281 (0.8797), p50 +40.4 (1.1201), CPU +70.2 (1.0964) |
| `e430f455b` | ARM64 | standard-bursts | p50 +4.41 (1.0616) |
| `e430f455b` | ARM64 | standard-slow | CPU +130 (1.3286) |
| `e430f455b` | ARM64 | audio-1MiB-c4 | p50 +2.55 (1.0629), CPU +1.05 (1.0518) |
| `e430f455b` | ARM64 | audio-8MiB-c4 | rate −1.48 (0.9097), p50 +15.4 (1.0772) |
| `e430f455b` | ARM64 | core responses-json | rate −11.4 (0.9424) |
| `e430f455b` | ARM64 | pressure-standard-paced | CPU +854 (1.1170) |
| `e430f455b` | ARM64 | pressure-enhanced-paced | peak +34.3 (1.1064) |

</details>

## Verification

Check each linked job ZIP against its recorded SHA-256. For the broad jobs
we checked each cohort source tar and every bound published file,
then replayed [Gateway summaries and reconciliation](../../scripts/qualification/README-analysis.md)
and [Admin summaries](../../scripts/qualification/AdminCache/README.txt) using
the archived analyzers. Results matched after normalizing local paths and
platform metadata. For complete focused Admin blocks we verified bound
published files, replayed each comparison including rejected profiler checks
and checked unchanged log, ledger and group snapshots. For the final
Admin archives use `thread_cpu.py` from the recorded checkout alongside
the archived Python files. The shared analyzer imports this module even
when the run collects no per-thread diagnostics. Keep raw archives
separately for future replay beyond CI retention. For each focused Gateway
ZIP we also verified the bound files and replayed the block, including
the control decision. From the repository root run
`python scripts/qualification/replay_stream.py --index evidence/dotnet11-qualification/dotnet11-runtime-matrix.json BLOCK.zip`.
The index retains hashes and results, with broad values rounded only after classification.
