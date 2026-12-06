# Native workloads after narrowing spend reads

**Responses JSON met the working limits on both targets.** On ARM64,
standard tool calls had mixed throughput and median latency. **ARM64 still
missed the CPU limit on large paced standard streams**, using 9.0–10.3%
more CPU per stream. Keep that miss open for a measured fix or an explicit
decision for this traffic. Tail uncertainty remains on both targets.

The [candidate](https://github.com/nickna/Conduit/commit/bd5ae502ac47358e69bb68513de308d18553b084)
reads the group ID and balance through the [EF spend projection](spend-projection.md).
The [earlier matrix](dotnet11-runtime-matrix.md) records the wider read and stays
tied to its original versions. Both studies used Responses-corrected `911d7b6bb`
as the reference. They used separate hosts. Changes between studies cannot
measure the effect of the projection alone.

See the [streaming trials](dotnet11-projection-streaming.md),
[database checks](../../docs/operations/dotnet11-database-compatibility.md)
and [release decision](managed-release-bd5ae502a.md). This study grants no exception.

## Independent comparisons

These are host-published JIT builds on native Linux x64 and ARM64, with
synthetic loopback clients and isolated local stores. Compare SDK 11.0.100
and runtime 11.0.0 against SDK 10.0.404 and runtime 10.0.15. Each metric
needs two independent control jobs and two comparison jobs per target.
Each job measures two identical copies of the reference. Comparisons add
the candidate. Each variant gets six fresh processes in balanced order.

The [protocol](../../scripts/qualification/README.md) requires the median ratio
between copies to stay within 1.05 in both directions on all four hosts.
Check that separately for each metric. Against each copy on each comparison
host, require rate at least 0.95, CPU at most 1.05 and peak at most 1.10.
Allow the larger of 5% or 2 ms for completion and 10% or 50 ms for readiness,
applied within each pair. Four successes with valid controls count as within.
Four misses with valid controls count as a repeatable miss. Mixed comparisons
and invalid controls stay open. Bounds use unrounded values.

### Responses JSON and standard tool calls

Each process served one case with four clients, 100 warmups and 1,000
measured requests. Rate is primary. The table shows the largest directional
control median, then the range of four candidate medians against the copies.
Differences are paired candidate minus reference in requests/s for rate,
MiB for sampled peak and ms for CPU per validated request, completion or
readiness. First content stays descriptive.

- **Responses JSON.** All seven metrics met their limits with valid controls
  on both targets. The earlier rate misses did not recur. ARM64 still
  completed 2.91–3.81 fewer requests/s and added 0.24–0.80 ms to p50.
- **Standard tools on x64.** Rate, CPU, p50, peak and readiness met their
  limits. The copies disagreed on p95. Candidate p99 was mixed even
  with valid controls.
- **Standard tools on ARM64.** Rate and p50 missed against one copy on
  the second comparison host. That comparison reached 0.9494 for rate
  and 1.0506 for p50 (+2.58 ms). The other three met both limits.
  Keep both results open. The previous p95 miss did not recur, but the
  copies disagreed on p99.

Both ARM64 comparison hosts for each of these workloads reported
Neoverse-N2. Repeat on relevant deployment CPUs before extrapolating.

| Target | Run | Metric | Max control | Candidate ratio | Difference | Result |
| --- | --- | --- | ---: | --- | --- | --- |
| x64 | [resp](https://github.com/nickna/Conduit/actions/runs/47506469771) | Rate | 1.0161 | 1.0053 to 1.0278 | +0.797 to +4.52 | Within |
| x64 | [resp](https://github.com/nickna/Conduit/actions/runs/47506469771) | CPU | 1.0247 | 0.9273 to 0.9591 | -1.07 to -0.574 | Within |
| x64 | [resp](https://github.com/nickna/Conduit/actions/runs/47506469771) | Peak | 1.0082 | 1.0195 to 1.0231 | +6.41 to +7.51 | Within |
| x64 | [resp](https://github.com/nickna/Conduit/actions/runs/47506469771) | p50 | 1.0098 | 0.9561 to 0.9833 | -0.994 to -0.413 | Within |
| x64 | [resp](https://github.com/nickna/Conduit/actions/runs/47506469771) | p95 | 1.0362 | 0.9480 to 1.0147 | -2.11 to +0.512 | Within |
| x64 | [resp](https://github.com/nickna/Conduit/actions/runs/47506469771) | p99 | 1.0296 | 0.9398 to 1.0174 | -4.37 to +1.05 | Within |
| x64 | [resp](https://github.com/nickna/Conduit/actions/runs/47506469771) | Ready | 1.0188 | 1.0046 to 1.0296 | +9.01 to +57 | Within |
| x64 | [tool](https://github.com/nickna/Conduit/actions/runs/47506472546) | Rate | 1.0114 | 0.9924 to 1.0043 | -0.684 to +0.395 | Within |
| x64 | [tool](https://github.com/nickna/Conduit/actions/runs/47506472546) | CPU | 1.0110 | 0.9789 to 0.9896 | -0.436 to -0.208 | Within |
| x64 | [tool](https://github.com/nickna/Conduit/actions/runs/47506472546) | Peak | 1.0129 | 1.0313 to 1.0399 | +10.3 to +13.1 | Within |
| x64 | [tool](https://github.com/nickna/Conduit/actions/runs/47506472546) | p50 | 1.0077 | 0.9918 to 1.0033 | -0.337 to +0.143 | Within |
| x64 | [tool](https://github.com/nickna/Conduit/actions/runs/47506472546) | p95 | 1.0634 | 0.9567 to 1.0149 | -2.51 to +0.824 | Control failed |
| x64 | [tool](https://github.com/nickna/Conduit/actions/runs/47506472546) | p99 | 1.0405 | 0.9984 to 1.0582 | -0.0885 to +4.6 | Mixed |
| x64 | [tool](https://github.com/nickna/Conduit/actions/runs/47506472546) | Ready | 1.0098 | 1.0065 to 1.0133 | +12.5 to +26.7 | Within |
| ARM64 | [resp](https://github.com/nickna/Conduit/actions/runs/47506469771) | Rate | 1.0133 | 0.9704 to 0.9774 | -3.81 to -2.91 | Within |
| ARM64 | [resp](https://github.com/nickna/Conduit/actions/runs/47506469771) | CPU | 1.0167 | 0.9923 to 1.0008 | -0.14 to +0.0149 | Within |
| ARM64 | [resp](https://github.com/nickna/Conduit/actions/runs/47506469771) | Peak | 1.0254 | 1.0047 to 1.0297 | +1.65 to +9.95 | Within |
| ARM64 | [resp](https://github.com/nickna/Conduit/actions/runs/47506469771) | p50 | 1.0232 | 1.0083 to 1.0279 | +0.241 to +0.804 | Within |
| ARM64 | [resp](https://github.com/nickna/Conduit/actions/runs/47506469771) | p95 | 1.0258 | 1.0037 to 1.0409 | +0.16 to +1.66 | Within |
| ARM64 | [resp](https://github.com/nickna/Conduit/actions/runs/47506469771) | p99 | 1.0417 | 0.9818 to 1.0440 | -1.33 to +3.29 | Within |
| ARM64 | [resp](https://github.com/nickna/Conduit/actions/runs/47506469771) | Ready | 1.0219 | 1.0364 to 1.0600 | +101 to +157 | Within |
| ARM64 | [tool](https://github.com/nickna/Conduit/actions/runs/47506472546) | Rate | 1.0206 | 0.9494 to 0.9658 | -3.96 to -2.53 | Mixed |
| ARM64 | [tool](https://github.com/nickna/Conduit/actions/runs/47506472546) | CPU | 1.0211 | 0.9928 to 1.0104 | -0.196 to +0.267 | Within |
| ARM64 | [tool](https://github.com/nickna/Conduit/actions/runs/47506472546) | Peak | 1.0078 | 1.0259 to 1.0374 | +8.88 to +12.7 | Within |
| ARM64 | [tool](https://github.com/nickna/Conduit/actions/runs/47506472546) | p50 | 1.0235 | 1.0275 to 1.0506 | +1.44 to +2.58 | Mixed |
| ARM64 | [tool](https://github.com/nickna/Conduit/actions/runs/47506472546) | p95 | 1.0170 | 0.9864 to 1.0193 | -0.907 to +1.22 | Within |
| ARM64 | [tool](https://github.com/nickna/Conduit/actions/runs/47506472546) | p99 | 1.0566 | 1.0241 to 1.0822 | +2.32 to +7.82 | Control failed |
| ARM64 | [tool](https://github.com/nickna/Conduit/actions/runs/47506472546) | Ready | 1.0106 | 1.0306 to 1.0531 | +85.7 to +139 | Within |

### Large paced standard stream on ARM64

The [pressure trial](https://github.com/nickna/Conduit/actions/runs/47506522845)
kept one 10,000-chunk transfer per process. The reader requested a 64 KiB
receive buffer and delayed 2 ms after reads of up to 4,096 bytes. Linux
reported 128 KiB. The primary metric includes process CPU while waiting
and first-use costs. Each candidate cell gives the paired difference in ms
and ratio. The last two columns compare to each identical reference.

| Target | Metric | Block | Copy / fixed | Fixed / copy | Against fixed | Against copy |
| --- | --- | --- | ---: | ---: | ---: | ---: |
| ARM64 | CPU ms | [control 1](https://github.com/nickna/Conduit/actions/runs/47506522845/job/145631936058) | 1.0367 | 0.9646 | — | — |
| ARM64 | CPU ms | [control 2](https://github.com/nickna/Conduit/actions/runs/47506522845/job/145631936161) | 1.0284 | 0.9724 | — | — |
| ARM64 | CPU ms | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47506522845/job/145634624603) | 0.9797 | 1.0207 | +848 (1.0948) | +748 (1.0903) |
| ARM64 | CPU ms | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47506522845/job/145634624527) | 0.9892 | 1.0109 | +441 (1.1034) | +399 (1.0904) |

The limit is 1.05. The largest directional control median was 1.0367.
Both comparisons missed against both copies. The Neoverse-N2
host used 748–848 ms more CPU per stream. The Neoverse-V3 host used
399–441 ms more. On both, client completion rose just 47–61 ms over about
27 seconds for the same 12,219,689 bytes. GC pause differences ranged from
−4.75 to +1.80 ms. These windows cannot attribute the extra CPU to any
particular runtime or request operation. Similar client timing under
reader pacing does not remove the server cost.

## Broader checks

The [eight jobs](https://github.com/nickna/Conduit/actions/runs/47507678888)
rotated cases and variants, with five paired repetitions per host. They
lack independent identical-copy controls. Treat misses as signals for
investigation. They cannot establish a repeatable regression or override
the independent results. The broad service allocation comparison remains
unavailable because .NET 10 can omit retired Server GC heaps.

The expanded main cases had one miss on each target. On x64 (EPYC 7763),
Responses JSON p99 rose 2.96 ms (1.0620). That tail met its limit in the
independent single-case runs. On ARM64 (Neoverse-N2), short standard SSE
p95 rose 2.70 ms (1.0570). Process history and host variation remain
possible contributors. The independent comparisons cannot establish
tails in mixed traffic.

Three signals in the shorter catalog deserve deployment checks.

- The x64 10,000-chunk standard stream lost 0.231 requests/s (0.8508),
  added 116 ms to p50 and used 175 ms more CPU. Each process measured only
  two requests. Check sustained long responses.
- With two slow clients and ten measured requests per process, CPU rose
  211 ms on x64 and 118 ms on ARM64. Keep these results separate from
  the independent eight-client stream and the single large transfer.
- Four-client audio uploads lost 4.91 requests/s for 1 MiB on x64 and
  1.79 requests/s for 8 MiB on ARM64. Check relevant sizes and concurrency.
  The complete list below also includes latency and sampled peak misses.

### Admin and cache

The short authenticated Admin test met the measurable limits on both
targets. It used eight clients, 100 warmups and
1,000 measured reads per process. Each entry gives the paired median
difference and ratio. Keep the earlier independent, longer Admin results
tied to the earlier source.

| Target | Reads/s | CPU ms/read | Peak MiB | Ready ms |
| --- | ---: | ---: | ---: | ---: |
| x64 | +290 (1.157) | −0.29 (0.797) | +3.07 (1.013) | +153 (1.082) |
| ARM64 | +166 (1.125) | −0.5 (0.772) | −0.852 (0.997) | +229 (1.086) |

The pricing probe reports reference → candidate p50 in µs, then the paired
difference and ratio. Each state used 1,000 samples per process. The probe
checks mutation isolation. Preserve [private caller graphs](../../docs/decisions/0010-gateway-pricing-ownership.md).

| Target | Cold fill | Local hit | Redis hit |
| --- | ---: | ---: | ---: |
| x64 | 540.3 → 721.9, +182 (1.335) | 32.1 → 37.4, +4.8 (1.139) | 440.1 → 604.4, +164 (1.373) |
| ARM64 | 714.7 → 953.7, +239 (1.334) | 23.3 → 37.0, +13.7 (1.588) | 446.7 → 605.4, +159 (1.355) |

All three states took longer in every pair. This includes the local hit,
which avoids Redis decoding. The largest relative shift was the ARM64
local hit (+13.7 µs, 1.588). Measure the frequency and cost of these
lookups under the deployment’s pricing graph and request mix.

### Receiver pacing

Each entry gives the median paced/fast ratio for the provider’s first write
to last flush, first for the reference and then the candidate. Each process
served all four combinations of pacing and protocol. Longer spans suggest
pressure reaching the provider. Scheduling and buffering also affect them.

| Target | Standard | Enhanced |
| --- | ---: | ---: |
| x64 | 30.6 / 71.2 | 16.6 / 75.3 |
| ARM64 | 25.6 / 76.5 | 13.6 / 87.7 |

The broad ARM64 standard paced CPU miss (+493 ms, 1.0614) agrees in
direction with the independent result. The broad x64 enhanced paced peak
rose 38.5 MiB (1.1209). The earlier independent peak comparison on a
different candidate was mixed. Check peak under concurrent readers on the
intended deployment.

The separate 8 KiB fast-reader probe completed once per build and target.
Times below are seconds. It omitted spend drain and financial checks.
Keep the [earlier deadline failures](dotnet11-phase2-native-pressure8-v2.json).

| Target | Legacy | Corrected | Candidate |
| --- | ---: | ---: | ---: |
| x64 | 2.74 | 2.67 | 2.69 |
| ARM64 | 2.63 | 2.53 | 3.01 |

### Accounting

All focused arms reconciled exactly per host. Each Responses or tools arm
settled 6,600 charges totaling 0.49500000 and each pressure arm settled
six totaling 0.00045000. In each broad 64 KiB job every build settled
20 charges totaling 0.00150000.

In each broad main job the corrected and candidate builds each recorded
44,110 client observations including warmups. Expected recorded cost, logs
and ledger debit agreed at 3.76443750. Known persisted spend drained.
**Full reconciliation remains false.** Each build retained 2.2768000 in
holds. There were 55 cancellations before usage and 55 after usage, with
0.004125 known indeterminate cost. Legacy `f68cb5fae` reproduced the five
Responses failures and the 0.00037500 missing charge.

<details>
<summary>Broad misses by target and workload</summary>

Each entry gives the median paired difference and ratio. Units and limits
match the independent comparisons. Require 100 observations per process
for p95 and 1,000 for p99. The core rows repeat seven cases with the larger
sample. See the index for counts and unavailable metrics.

| Target | Workload | Paired difference (ratio) |
| --- | --- | --- |
| x64 | chat-json | p95 +3.28 (1.0894) |
| x64 | enhanced-short | p95 +5.16 (1.0998) |
| x64 | responses-sse | p95 +6.65 (1.0916) |
| x64 | standard-10000 | rate −0.231 (0.8508), p50 +116 (1.2007), CPU +175 (1.1093) |
| x64 | standard-bursts | p50 +4.09 (1.0582) |
| x64 | standard-slow | CPU +211 (1.5525) |
| x64 | audio-1MiB-c4 | rate −4.91 (0.9333), CPU +4.33 (1.1542) |
| x64 | audio-8MiB-c4 | p50 +7.92 (1.0515) |
| x64 | core responses-json | p99 +2.96 (1.0620) |
| x64 | pressure-enhanced-paced | peak +38.5 (1.1209) |
| ARM64 | chat-json | CPU +0.727 (1.0686) |
| ARM64 | standard-slow | CPU +118 (1.2670) |
| ARM64 | enhanced-bursts | peak +39 (1.1207) |
| ARM64 | audio-8MiB-c1 | CPU +9.51 (1.0616) |
| ARM64 | audio-1MiB-c4 | p50 +5.21 (1.1455) |
| ARM64 | audio-8MiB-c4 | rate −1.79 (0.9030), p50 +10.8 (1.0623) |
| ARM64 | core standard-short | p95 +2.7 (1.0570) |
| ARM64 | pressure-standard-paced | CPU +493 (1.0614) |

</details>

## Verification

The [index](dotnet11-billing-trial.json) retains source IDs, job links,
archive hashes, controls, comparisons and accounting. We verified all
28 ZIP digests, bound source archives and published files. The broad
summaries and accounting matched replay with the archived analyzers after
normalizing local paths and platform metadata. The 8 KiB probe uses
request validation only. Keep the raw archives beyond CI retention for
independent replay. For a focused archive run
`python scripts/qualification/replay_stream.py --index evidence/dotnet11-qualification/dotnet11-billing-trial.json BLOCK.zip`.
