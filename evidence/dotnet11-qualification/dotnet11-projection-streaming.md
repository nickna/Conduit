# Native streaming after narrowing spend reads

These jobs compare the [spend projection](spend-projection.md) at
[`bd5ae502a`](https://github.com/nickna/Conduit/commit/bd5ae502ac47358e69bb68513de308d18553b084)
with Responses-corrected .NET 10 at `911d7b6bb`. The candidate uses SDK 11.0.100
and runtime 11.0.0. The reference uses SDK 10.0.404 and runtime 10.0.15.
The [earlier results](dotnet11-streaming-results.md) remain tied to their original
revisions. Use the [release decision](managed-release-bd5ae502a.md) and
[wider matrix](dotnet11-billing-trial.md) for other workloads and open risks.

## Interpretation

**Slow readers on ARM64 repeatedly exceeded the CPU limit.** After 16 warmups,
the next 80 streams used **7.06–12.89% more CPU**, or **9.53–10.83 ms more
per completed stream**, across all four comparisons on Neoverse-N2 and V3.
All controls passed. Client pacing kept throughput and median completion
near the reference values. Readiness and sampled peak working set also stayed
within budget. The extra CPU still consumes capacity and needs a release decision.
Keep this 1,000-chunk case separate from the larger constrained-buffer transfers
in the wider matrix.

The **short paced x64** result was mixed after eight warmups. The EPYC 9V45
comparison used 5.45–21.49 fewer CPU ms per stream. On Xeon 6975P-C the
candidate used **32.12–34.96 more CPU ms** per stream, exceeding both references
by 7.47–8.03%. All controls and secondary candidate checks passed. The earlier
Xeon comparisons also exceeded the CPU limit. A single comparison per CPU
model here cannot isolate the effect of the processor. Recheck early traffic
on the deployment hardware, especially when hosts restart frequently.

The **extended paced x64** case showed the same split over 48 requests after
32 warmups. The EPYC comparison saved 28.17–29.58 CPU ms per stream. On the Xeon,
the candidate used **12.62–12.77 additional ms**, still 6.14–6.29% above the
references. All controls and secondary candidate checks passed. The larger window
reduced the observed Xeon penalty while leaving x64 inconclusive across hosts.

The **sustained 10,000-chunk burst** met every measured limit with valid controls
on both architectures. After 320 warmups the next 96 streams used 27.8–29.9%
less CPU on x64 and 18.1–33.9% less on ARM64. Validated throughput increased
15.6–19.5% and 12.1–23.8% respectively. These sustained measurements do not
qualify the first requests after a restart.

**Both allocation workloads met the limit on both architectures.** The candidate
allocated 13.3–13.8% fewer managed bytes per paced stream and 28.6–28.8% fewer
per short burst stream. The inactive contribution stayed constant across the
endpoints of all 192 checked .NET 10 service windows. Every job separately
demonstrated and accounted for the missing bytes in calibration. These results
cover only the two measured shapes on the pinned runtime builds.

## How to read the comparisons

Follow the [standard streaming procedure](../../docs/operations/dotnet11-streaming-qualification.md).
Each job runs on a separate native Linux host. A and B are byte-identical .NET 10
copies. C is the .NET 11 candidate. Only comparison jobs launch C. Every ratio
is a median of six matched ratios on one host. Every absolute difference is a
median of six matched differences on that host. The candidate must meet the
limit against both references in both comparisons. A miss against all four
with valid controls is repeatable. A mixed outcome or failed control stays open.
No job grants a release exception.

For CPU or managed bytes per validated stream the ceiling is 1.05. Require
both identical-copy ratios to be at most 1.05 in all four blocks. Review the
same two-way control limit separately for the additional timing and memory
measures. Candidate throughput must reach 0.95 of its reference. Completion
p50 allows the larger of 5% or 2 ms, readiness the larger of 10% or 50 ms,
and sampled peak working set 10%. First content remains descriptive. These
windows cannot qualify p95 or p99. Compare ordinary timing separately from
the [calibrated allocation runs](../../scripts/qualification/Allocation/README.md).

## Native measurements

The primary result applies only to the named workload and architecture. Each additional column counts missed candidate limits out of four on ordinary runs. A dash means unavailable or outside this run’s scope.

| Workload | Target | Primary | C/reference range | Rate | p50 | Ready | Peak |
| --- | --- | --- | --- | ---: | ---: | ---: | ---: |
| [Paced CPU](https://github.com/nickna/Conduit/actions/runs/47506515813) | X64 | Mixed | 0.9522–1.0803 | 0 | 0 | 0 | 0 |
| [Extended paced CPU](https://github.com/nickna/Conduit/actions/runs/47506518073) | X64 | Mixed | 0.8757–1.0629 | 0 | 0 | 0 | 0 |
| [Slow reader CPU](https://github.com/nickna/Conduit/actions/runs/47506520501) | Arm64 | Miss | 1.0706–1.1289 | 0 | 0 | 0 | 0 |
| [Sustained burst CPU](https://github.com/nickna/Conduit/actions/runs/47507686532) | X64 | Within | 0.7014–0.7220 | 0 | 0 | 0 | 0 |
| [Sustained burst CPU](https://github.com/nickna/Conduit/actions/runs/47507686532) | Arm64 | Within | 0.6611–0.8195 | 0 | 0 | 0 | 0 |
| [Paced bytes](https://github.com/nickna/Conduit/actions/runs/47507681754) | X64 | Within | 0.8615–0.8641 | — | — | — | — |
| [Paced bytes](https://github.com/nickna/Conduit/actions/runs/47507681754) | Arm64 | Within | 0.8619–0.8666 | — | — | — | — |
| [Burst bytes](https://github.com/nickna/Conduit/actions/runs/47507684468) | X64 | Within | 0.7121–0.7126 | — | — | — | — |
| [Burst bytes](https://github.com/nickna/Conduit/actions/runs/47507684468) | Arm64 | Within | 0.7119–0.7144 | — | — | — | — |

### Block archives

Links identify the original ZIP files. The ratios and final column use A then B as candidate references. Differences are CPU ms or managed bytes per validated stream. The control column checks the primary metric only.

| Workload | CPU model | Stage | ZIP | B/A, A/B | Controls | C/A, C/B | C−A, C−B |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Paced CPU | Xeon 6975P-C | Control | [1](https://github.com/nickna/Conduit/actions/runs/47506515813/artifacts/15927058511) | 0.9999 / 1.0011 | Pass | — | — |
| Paced CPU | EPYC 7763 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47506515813/artifacts/15927411329) | 1.0164 / 0.9849 | Pass | — | — |
| Paced CPU | EPYC 9V45 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47506515813/artifacts/15927981156) | 0.9571 / 1.0448 | Pass | 0.9872 / 0.9522 | -5.45 / -21.49 |
| Paced CPU | Xeon 6975P-C | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47506515813/artifacts/15927213843) | 0.9956 / 1.0045 | Pass | 1.0803 / 1.0747 | +34.96 / +32.12 |
| Extended paced CPU | Xeon 6975P-C | Control | [1](https://github.com/nickna/Conduit/actions/runs/47506518073/artifacts/15927492399) | 1.0057 / 0.9943 | Pass | — | — |
| Extended paced CPU | EPYC 9V74 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47506518073/artifacts/15927796044) | 1.0001 / 0.9999 | Pass | — | — |
| Extended paced CPU | EPYC 9V45 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47506518073/artifacts/15928855259) | 1.0071 / 0.9930 | Pass | 0.8757 / 0.8799 | -29.58 / -28.17 |
| Extended paced CPU | Xeon 6975P-C | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47506518073/artifacts/15928775363) | 1.0003 / 0.9997 | Pass | 1.0614 / 1.0629 | +12.62 / +12.77 |
| Slow reader CPU | Neoverse-N2 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47506520501/artifacts/15927731418) | 1.0018 / 0.9984 | Pass | — | — |
| Slow reader CPU | Neoverse-N2 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47506520501/artifacts/15926999947) | 1.0177 / 0.9831 | Pass | — | — |
| Slow reader CPU | Neoverse-V3 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47506520501/artifacts/15927754892) | 0.9852 / 1.0151 | Pass | 1.1289 / 1.1255 | +10.83 / +10.64 |
| Slow reader CPU | Neoverse-N2 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47506520501/artifacts/15928233310) | 1.0076 / 0.9925 | Pass | 1.0706 / 1.0751 | +9.53 / +10.17 |
| Sustained burst CPU | Xeon Platinum 8573C | Control | [1](https://github.com/nickna/Conduit/actions/runs/47507686532/artifacts/15927564277) | 1.0162 / 0.9841 | Pass | — | — |
| Sustained burst CPU | EPYC 9V74 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47507686532/artifacts/15928231468) | 0.9809 / 1.0199 | Pass | — | — |
| Sustained burst CPU | Xeon 6975P-C | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47507686532/artifacts/15928917568) | 1.0277 / 0.9730 | Pass | 0.7014 / 0.7100 | -38.69 / -36.21 |
| Sustained burst CPU | Xeon 6975P-C | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47507686532/artifacts/15928756780) | 1.0050 / 0.9950 | Pass | 0.7083 / 0.7220 | -37.07 / -34.67 |
| Sustained burst CPU | Neoverse-V3 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47507686532/artifacts/15927613104) | 1.0351 / 0.9661 | Pass | — | — |
| Sustained burst CPU | Neoverse-N2 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47507686532/artifacts/15927689162) | 1.0066 / 0.9944 | Pass | — | — |
| Sustained burst CPU | Neoverse-V3 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47507686532/artifacts/15928124166) | 0.9660 / 1.0352 | Pass | 0.6868 / 0.6611 | -29.35 / -32.37 |
| Sustained burst CPU | Neoverse-N2 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47507686532/artifacts/15929326181) | 0.9681 / 1.0370 | Pass | 0.8195 / 0.8016 | -29.14 / -36.65 |
| Paced bytes | Xeon 6975P-C | Control | [1](https://github.com/nickna/Conduit/actions/runs/47507681754/artifacts/15927039150) | 1.0001 / 0.9999 | Pass | — | — |
| Paced bytes | EPYC 7763 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47507681754/artifacts/15927278752) | 1.0024 / 0.9976 | Pass | — | — |
| Paced bytes | EPYC 9V45 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47507681754/artifacts/15927424472) | 0.9968 / 1.0032 | Pass | 0.8632 / 0.8631 | -1,093,503 / -1,096,367 |
| Paced bytes | EPYC 7763 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47507681754/artifacts/15928680995) | 0.9978 / 1.0022 | Pass | 0.8641 / 0.8615 | -1,089,010 / -1,111,203 |
| Paced bytes | Neoverse-N2 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47507681754/artifacts/15928135891) | 1.0017 / 0.9983 | Pass | — | — |
| Paced bytes | Neoverse-N2 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47507681754/artifacts/15928150897) | 1.0005 / 0.9995 | Pass | — | — |
| Paced bytes | Neoverse-N2 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47507681754/artifacts/15928585637) | 0.9987 / 1.0013 | Pass | 0.8627 / 0.8619 | -1,097,919 / -1,105,445 |
| Paced bytes | Neoverse-N2 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47507681754/artifacts/15928551193) | 1.0001 / 0.9999 | Pass | 0.8666 / 0.8661 | -1,065,771 / -1,069,432 |
| Burst bytes | EPYC 7763 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47507684468/artifacts/15927683081) | 1.0002 / 0.9998 | Pass | — | — |
| Burst bytes | Xeon 6975P-C | Control | [2](https://github.com/nickna/Conduit/actions/runs/47507684468/artifacts/15928175693) | 0.9998 / 1.0002 | Pass | — | — |
| Burst bytes | Xeon 6975P-C | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47507684468/artifacts/15928446373) | 1.0003 / 0.9997 | Pass | 0.7124 / 0.7126 | -17,239,298 / -17,223,479 |
| Burst bytes | Xeon 6975P-C | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47507684468/artifacts/15928825112) | 1.0000 / 1.0000 | Pass | 0.7122 / 0.7121 | -17,254,632 / -17,262,694 |
| Burst bytes | Neoverse-N2 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47507684468/artifacts/15928215115) | 1.0002 / 0.9998 | Pass | — | — |
| Burst bytes | Neoverse-N2 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47507684468/artifacts/15927253828) | 0.9999 / 1.0001 | Pass | — | — |
| Burst bytes | Neoverse-N2 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47507684468/artifacts/15928565718) | 0.9998 / 1.0002 | Pass | 0.7121 / 0.7119 | -17,337,951 / -17,360,038 |
| Burst bytes | Neoverse-V3 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47507684468/artifacts/15928256578) | 1.0003 / 0.9997 | Pass | 0.7141 / 0.7144 | -17,187,201 / -17,167,022 |

### Additional comparisons

For ordinary runs, each cell gives the range of four candidate ratios. Evaluate latency and readiness using the absolute allowances as well. The index retains individual ratios, budget checks and observations.

| Workload | Target | Rate | Completion p50 | Ready | Sampled peak |
| --- | --- | --- | --- | --- | --- |
| Paced CPU | X64 | 0.9711–0.9860 | 0.9982–1.0253 | 1.0030–1.0318 | 1.0283–1.0340 |
| Extended paced CPU | X64 | 0.9983–1.0061 | 0.9988–1.0014 | 1.0172–1.0627 | 1.0221–1.0277 |
| Slow reader CPU | Arm64 | 0.9996–1.0001 | 0.9962–0.9989 | 1.0431–1.0678 | 0.9806–1.0098 |
| Sustained burst CPU | X64 | 1.1556–1.1947 | 0.8096–0.8575 | 1.0055–1.0465 | 0.9991–1.0230 |
| Sustained burst CPU | Arm64 | 1.1211–1.2382 | 0.7874–0.8630 | 1.0107–1.0393 | 1.0365–1.0441 |

### Workload and settlement checks

All 36 indexed blocks reproduced offline. Across isolated databases, 66,960
client calls including warmups accounted for 5.02200000 in debits. The live
known-spend drains and financial checks passed in every block. Request counts
below are per process. Debits cover six processes per arm.

| Workload | Warmups | Measured | Concurrent clients | Debit per arm |
| --- | ---: | ---: | ---: | ---: |
| Paced CPU | 8 | 12 | 4 | 0.00900000 |
| Extended paced CPU | 32 | 48 | 4 | 0.03600000 |
| Slow reader CPU | 16 | 80 | 8 | 0.04320000 |
| Sustained burst CPU | 320 | 96 | 4 | 0.18720000 |
| Paced bytes | 8 | 12 | 4 | 0.00900000 |
| Burst bytes | 8 | 16 | 4 | 0.01080000 |

In the sustained 10,000-chunk burst, the following ranges give the separate warmup client’s elapsed seconds across the six processes. A fixed request count cannot establish that compilation has finished.

| Comparison | A | B | C |
| --- | --- | --- | --- |
| X64 [1](https://github.com/nickna/Conduit/actions/runs/47507686532/artifacts/15928917568) | 27.1–29.3 | 26.9–28.8 | 25.7–26.6 |
| X64 [2](https://github.com/nickna/Conduit/actions/runs/47507686532/artifacts/15928756780) | 27.1–28.7 | 27.0–28.2 | 25.2–26.7 |
| Arm64 [1](https://github.com/nickna/Conduit/actions/runs/47507686532/artifacts/15928124166) | 18.8–19.9 | 19.5–20.2 | 17.6–19.0 |
| Arm64 [2](https://github.com/nickna/Conduit/actions/runs/47507686532/artifacts/15929326181) | 29.3–31.7 | 29.0–32.8 | 27.8–30.9 |

### Allocation checks

Every indexed allocation block demonstrated the .NET 10 omission in a separate calibration. The discrepancy compares the restored total with the allocating threads across all attempts. The last column counts measured .NET 10 windows whose inactive heap contribution changed between endpoints. Historical raw windows remain unresolved.

| Target | Jobs | Attempts per job | Largest discrepancy | Changed windows |
| --- | ---: | ---: | ---: | ---: |
| X64 | 8 | 5–10 | 0.00050% | 0/96 |
| Arm64 | 8 | 2–4 | 0.00055% | 0/96 |

## Replay

While the original ZIP files are available, download a linked block and run
the following from the repository root with Python 3.11 or newer.

```sh
python scripts/qualification/replay_stream.py --index evidence/dotnet11-qualification/dotnet11-projection-streaming.json path/to/block.zip
```

The [index](dotnet11-projection-streaming.json) binds each original ZIP by
SHA-256 and retains the exact source and harness revisions, loads, timings,
allocation checks, debits and control results. Replay checks the published
files and inputs, recomputes measurements and matched controls, and repeats
the PostgreSQL and Redis reconciliation. Reproducing a failed control leaves
the failure in place. Keep the ZIP for full replay after artifact expiry.
