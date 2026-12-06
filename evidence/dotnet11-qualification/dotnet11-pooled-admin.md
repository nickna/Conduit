# Admin after sharing database registration with Gateway

**Retain the default Server GC policy.** On x64, every metric met its limit.
On ARM64, the initial peak and the independent repeat each missed one
of four comparisons. The worst paired median was 1.10488 against a limit
of 1.10. The longer study met every limit, with ARM64 peak ratios of
1.07804–1.09567. Keep the two mixed results and check replica headroom
and simultaneous starts in staging. No memory exception applies.

The [pooled spend build](https://github.com/nickna/Conduit/commit/ba8640fa226633c96ec85fadac4de7d45111f520)
shares the factory registration helper between services. Admin still reuses
contexts only for detached settings reads. Managed Release keeps tiered
compilation enabled and dynamic PGO off by default. See the
[earlier tiering comparison](dotnet11-admin-runtime.md) for that decision.

The throughput run also measures CPU, sampled peak working set, readiness
and completion. A separate instrumented run compares calibrated allocation.
Each host compares a corrected .NET 10 reference with an identical copy.
Each comparison host also measures the candidate against both copies.
The largest directional copy ratio must be at most 1.05 across all four
hosts for that metric. Apply the [agreed limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929)
to all four candidate ratios. A mixed result or a failed control leaves the
metric undecided. Timing decisions use the absolute allowances too.

The [longer study](https://github.com/nickna/Conduit/commit/f8144b9438e9abe246220e10fb51fbcf3efcb105)
keeps the same application, inputs and limits. Each of its four ARM64 hosts
runs three balanced cycles of six launches per arm. Both comparison hosts
(N2 and V3) passed. Each other study below uses one cycle per host. Keep
each study separate. The index identifies the checkout for every block.

We rejected the [heap trial](https://github.com/nickna/Conduit/commit/dcb7bef78d49488be7158c101f4ca7b3ca7d2d59).
It combines disabled dynamic PGO with [GC memory conservation](https://learn.microsoft.com/en-us/dotnet/core/runtime-config/garbage-collector)
set to five in managed Release Admin. Its ARM64 peak met the limit, but
x64 peak reached 1.11173 in one comparison. Readiness on x64 and p99 on
ARM64 also lacked reliable controls in that first trial. The setting does
not provide consistent headroom across the two targets.

Check the actual mix of Admin routes, process lifetime and memory headroom
at staging. These tests exercise one read path on isolated hosts.

## [Arm64 · Pooled reads · throughput](https://github.com/nickna/Conduit/actions/runs/47586144805)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47586144805/artifacts/15961028683) (Neoverse-N2), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47586144805/artifacts/15961655563) (Neoverse-N2), [control 1](https://github.com/nickna/Conduit/actions/runs/47586144805/artifacts/15960328977) (Neoverse-N2), [control 2](https://github.com/nickna/Conduit/actions/runs/47586144805/artifacts/15960827932) (Neoverse-N2).

| Metric | Worst copy ratio | Candidate ratios | Misses of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Validated rate | 1.04149 | 1.21134–1.27466 | 0 | Within |
| CPU per read | 1.04532 | 0.60284–0.63739 | 0 | Within |
| Sampled peak | 1.01111 | 1.09447–1.10339 | 1 | Mixed |
| Readiness | 1.01635 | 1.02891–1.03693 | 0 | Within |
| Completion p50 | 1.04371 | 0.78872–0.83704 | 0 | Within |
| Completion p95 | 1.03190 | 0.74686–0.78050 | 0 | Within |
| Completion p99 | 1.03099 | 0.74455–0.76218 | 0 | Within |

## [X64 · Pooled reads · throughput](https://github.com/nickna/Conduit/actions/runs/47586144805)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47586144805/artifacts/15961260872) (AMD EPYC 9V74 80-Core Processor), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47586144805/artifacts/15960528434) (INTEL(R) XEON(R) PLATINUM 8573C), [control 1](https://github.com/nickna/Conduit/actions/runs/47586144805/artifacts/15960941967) (Intel(R) Xeon(R) 6975P-C), [control 2](https://github.com/nickna/Conduit/actions/runs/47586144805/artifacts/15960247571) (AMD EPYC 9V74 80-Core Processor).

| Metric | Worst copy ratio | Candidate ratios | Misses of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Validated rate | 1.00501 | 1.36071–1.46823 | 0 | Within |
| CPU per read | 1.02518 | 0.54050–0.56993 | 0 | Within |
| Sampled peak | 1.00389 | 1.07585–1.08294 | 0 | Within |
| Readiness | 1.02416 | 0.99649–1.04647 | 0 | Within |
| Completion p50 | 1.01151 | 0.66674–0.73728 | 0 | Within |
| Completion p95 | 1.01223 | 0.69106–0.74193 | 0 | Within |
| Completion p99 | 1.01818 | 0.71903–0.75182 | 0 | Within |

## [Arm64 · Pooled reads repeat · throughput](https://github.com/nickna/Conduit/actions/runs/47589359032)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47589359032/artifacts/15963326529) (Neoverse-N2), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47589359032/artifacts/15962804412) (Neoverse-N2), [control 1](https://github.com/nickna/Conduit/actions/runs/47589359032/artifacts/15962098284) (Neoverse-N2), [control 2](https://github.com/nickna/Conduit/actions/runs/47589359032/artifacts/15962801668) (Neoverse-N2).

| Metric | Worst copy ratio | Candidate ratios | Misses of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Validated rate | 1.02441 | 1.19674–1.24423 | 0 | Within |
| CPU per read | 1.03622 | 0.62102–0.64633 | 0 | Within |
| Sampled peak | 1.00841 | 1.08972–1.10488 | 1 | Mixed |
| Readiness | 1.01673 | 1.01537–1.03488 | 0 | Within |
| Completion p50 | 1.02772 | 0.80789–0.85006 | 0 | Within |
| Completion p95 | 1.02666 | 0.76374–0.79468 | 0 | Within |
| Completion p99 | 1.02543 | 0.74117–0.76511 | 0 | Within |

## [Arm64 · Pooled reads · precise](https://github.com/nickna/Conduit/actions/runs/47586147494)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47586147494/artifacts/15960789389) (Neoverse-N2), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47586147494/artifacts/15961585823) (Neoverse-N2), [control 1](https://github.com/nickna/Conduit/actions/runs/47586147494/artifacts/15961046452) (Neoverse-N2), [control 2](https://github.com/nickna/Conduit/actions/runs/47586147494/artifacts/15959959324) (Neoverse-V3).

| Metric | Worst copy ratio | Candidate ratios | Misses of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Allocated bytes per read | 1.00124 | 0.38300–0.38385 | 0 | Within |

## [X64 · Pooled reads · precise](https://github.com/nickna/Conduit/actions/runs/47586147494)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47586147494/artifacts/15961216910) (Intel(R) Xeon(R) 6975P-C), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47586147494/artifacts/15961855401) (Intel(R) Xeon(R) 6975P-C), [control 1](https://github.com/nickna/Conduit/actions/runs/47586147494/artifacts/15960433445) (Intel(R) Xeon(R) 6975P-C), [control 2](https://github.com/nickna/Conduit/actions/runs/47586147494/artifacts/15960368998) (AMD EPYC 7763 64-Core Processor).

| Metric | Worst copy ratio | Candidate ratios | Misses of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Allocated bytes per read | 1.00104 | 0.37887–0.37979 | 0 | Within |

## [Arm64 · Extended · throughput](https://github.com/nickna/Conduit/actions/runs/47596024549)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47596024549/artifacts/15965603548) (Neoverse-N2), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47596024549/artifacts/15966327229) (Neoverse-V3), [control 1](https://github.com/nickna/Conduit/actions/runs/47596024549/artifacts/15965357878) (Neoverse-N2), [control 2](https://github.com/nickna/Conduit/actions/runs/47596024549/artifacts/15965585931) (Neoverse-N2).

| Metric | Worst copy ratio | Candidate ratios | Misses of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Validated rate | 1.00865 | 1.21199–1.41782 | 0 | Within |
| CPU per read | 1.00131 | 0.52596–0.64027 | 0 | Within |
| Sampled peak | 1.00438 | 1.07804–1.09567 | 0 | Within |
| Readiness | 1.00130 | 1.03648–1.07435 | 0 | Within |
| Completion p50 | 1.01060 | 0.69635–0.83484 | 0 | Within |
| Completion p95 | 1.01058 | 0.72824–0.78101 | 0 | Within |
| Completion p99 | 1.01153 | 0.74919–0.76700 | 0 | Within |

## [Arm64 · Heap trial · throughput](https://github.com/nickna/Conduit/actions/runs/47593140864)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47593140864/artifacts/15963908348) (Neoverse-V3), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47593140864/artifacts/15964292256) (Neoverse-V3), [control 1](https://github.com/nickna/Conduit/actions/runs/47593140864/artifacts/15963498694) (Neoverse-V3), [control 2](https://github.com/nickna/Conduit/actions/runs/47593140864/artifacts/15964201359) (Neoverse-N2).

| Metric | Worst copy ratio | Candidate ratios | Misses of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Validated rate | 1.01845 | 1.40825–1.45430 | 0 | Within |
| CPU per read | 1.01958 | 0.50000–0.53217 | 0 | Within |
| Sampled peak | 1.00749 | 0.99849–1.08997 | 0 | Within |
| Readiness | 1.03926 | 1.00121–1.07100 | 0 | Within |
| Completion p50 | 1.01561 | 0.67586–0.69810 | 0 | Within |
| Completion p95 | 1.04251 | 0.71339–0.73121 | 0 | Within |
| Completion p99 | 1.05625 | 0.72587–0.74535 | — | Failed control |

## [X64 · Heap trial · throughput](https://github.com/nickna/Conduit/actions/runs/47593140864)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47593140864/artifacts/15964182068) (Intel(R) Xeon(R) 6975P-C), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47593140864/artifacts/15964512196) (AMD EPYC 7763 64-Core Processor), [control 1](https://github.com/nickna/Conduit/actions/runs/47593140864/artifacts/15963829062) (AMD EPYC 7763 64-Core Processor), [control 2](https://github.com/nickna/Conduit/actions/runs/47593140864/artifacts/15963074953) (AMD EPYC 7763 64-Core Processor).

| Metric | Worst copy ratio | Candidate ratios | Misses of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Validated rate | 1.04662 | 1.33176–1.52103 | 0 | Within |
| CPU per read | 1.04305 | 0.55128–0.57889 | 0 | Within |
| Sampled peak | 1.02083 | 1.07547–1.11173 | 1 | Mixed |
| Readiness | 1.05212 | 1.02276–1.04717 | — | Failed control |
| Completion p50 | 1.04371 | 0.64274–0.74478 | 0 | Within |
| Completion p95 | 1.02501 | 0.69182–0.75733 | 0 | Within |
| Completion p99 | 1.03262 | 0.74634–0.76794 | 0 | Within |

## [Arm64 · Heap trial repeat · throughput](https://github.com/nickna/Conduit/actions/runs/47595188583)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47595188583/artifacts/15964723412) (Neoverse-V3), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47595188583/artifacts/15965073229) (Neoverse-N2), [control 1](https://github.com/nickna/Conduit/actions/runs/47595188583/artifacts/15964921608) (Neoverse-N2), [control 2](https://github.com/nickna/Conduit/actions/runs/47595188583/artifacts/15965180079) (Neoverse-N2).

| Metric | Worst copy ratio | Candidate ratios | Misses of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Validated rate | 1.01759 | 1.17493–1.38837 | 0 | Within |
| CPU per read | 1.01839 | 0.52898–0.65882 | 0 | Within |
| Sampled peak | 1.01001 | 1.07687–1.09776 | 0 | Within |
| Readiness | 1.02863 | 1.03227–1.07255 | 0 | Within |
| Completion p50 | 1.02066 | 0.71224–0.86084 | 0 | Within |
| Completion p95 | 1.01634 | 0.74601–0.79111 | 0 | Within |
| Completion p99 | 1.02096 | 0.74664–0.77415 | 0 | Within |

## [Arm64 · Heap trial · precise](https://github.com/nickna/Conduit/actions/runs/47595190711)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47595190711/artifacts/15965450179) (Neoverse-V3), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47595190711/artifacts/15964973998) (Neoverse-N2), [control 1](https://github.com/nickna/Conduit/actions/runs/47595190711/artifacts/15964118886) (Neoverse-V3), [control 2](https://github.com/nickna/Conduit/actions/runs/47595190711/artifacts/15964552895) (Neoverse-N2).

| Metric | Worst copy ratio | Candidate ratios | Misses of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Allocated bytes per read | 1.00156 | 0.37857–0.38267 | 0 | Within |

## [X64 · Heap trial · precise](https://github.com/nickna/Conduit/actions/runs/47595190711)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47595190711/artifacts/15964679481) (AMD EPYC 7763 64-Core Processor), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47595190711/artifacts/15965012802) (Intel(R) Xeon(R) 6975P-C), [control 1](https://github.com/nickna/Conduit/actions/runs/47595190711/artifacts/15965006567) (AMD EPYC 7763 64-Core Processor), [control 2](https://github.com/nickna/Conduit/actions/runs/47595190711/artifacts/15964836425) (Intel(R) Xeon(R) 6975P-C).

| Metric | Worst copy ratio | Candidate ratios | Misses of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Allocated bytes per read | 1.00098 | 0.37933–0.38063 | 0 | Within |

## First launch and memory

Each cell gives readiness in ms on the first launch, median readiness on the remaining launches and the median sampled peak across all launches in MiB. All processes start fresh. Host state can carry over. Keep these observations separate from the paired decisions above.

| Target and comparison | CPU | Original | Copy | Candidate |
| --- | --- | ---: | ---: | ---: |
| Arm64 Pooled reads 1 | Neoverse-N2 | 3921 / 2737 / 257.7 | 2867 / 2653 / 258.6 | 4356 / 2837 / 283.2 |
| Arm64 Pooled reads 2 | Neoverse-N2 | 3470 / 2738 / 257.0 | 2748 / 2747 / 257.1 | 4523 / 2826 / 283.0 |
| X64 Pooled reads 1 | AMD EPYC 9V74 80-Core Processor | 3449 / 2103 / 251.0 | 2192 / 2085 / 250.5 | 3585 / 2183 / 271.3 |
| X64 Pooled reads 2 | INTEL(R) XEON(R) PLATINUM 8573C | 3107 / 2419 / 252.3 | 2428 / 2409 / 251.6 | 3718 / 2408 / 273.1 |
| Arm64 Pooled reads repeat 1 | Neoverse-N2 | 3452 / 2646 / 257.9 | 2638 / 2646 / 257.4 | 3811 / 2730 / 283.1 |
| Arm64 Pooled reads repeat 2 | Neoverse-N2 | 4023 / 2664 / 257.2 | 2638 / 2662 / 258.6 | 3480 / 2735 / 283.3 |
| Arm64 Extended 1 | Neoverse-N2 | 3512 / 2617 / 257.3 | 2625 / 2619 / 257.7 | 4292 / 2715 / 281.7 |
| Arm64 Extended 2 | Neoverse-V3 | 2761 / 1419 / 256.1 | 1430 / 1419 / 254.8 | 2887 / 1523 / 275.3 |
| Arm64 Heap trial 1 | Neoverse-V3 | 2429 / 1450 / 252.4 | 1441 / 1426 / 253.5 | 2859 / 1526 / 275.5 |
| Arm64 Heap trial 2 | Neoverse-V3 | 2845 / 1410 / 255.8 | 1423 / 1408 / 254.4 | 3321 / 1411 / 254.1 |
| X64 Heap trial 1 | Intel(R) Xeon(R) 6975P-C | 2512 / 1970 / 251.4 | 1975 / 1877 / 251.0 | 2767 / 1964 / 271.0 |
| X64 Heap trial 2 | AMD EPYC 7763 64-Core Processor | 3477 / 2744 / 250.0 | 2755 / 2738 / 252.9 | 5259 / 2833 / 274.6 |
| Arm64 Heap trial repeat 1 | Neoverse-V3 | 2355 / 1422 / 253.5 | 1544 / 1520 / 253.2 | 2666 / 1522 / 274.3 |
| Arm64 Heap trial repeat 2 | Neoverse-N2 | 3846 / 2834 / 258.6 | 2869 / 2858 / 258.1 | 5778 / 2859 / 283.2 |

The [index](dotnet11-pooled-admin.json) records per-block observations, copy checks, ZIP digests, bound publication hashes and the runtime configuration hashes we verified inside each archive. Replay each collection using the [Admin procedure](../../scripts/qualification/AdminCache/README.txt). Keep the earlier [integrated result](dotnet11-integrated-admin.md) and the [release decision](managed-release.md) with these trials.
