# Admin memory and startup after the batch integration

**Keep tiered compilation and disable dynamic profile-guided optimization
by default in managed Release Admin.** All 16 eligible decisions in the
complete comparisons met the agreed limits. No memory exception was needed.
The separate memory conservation trial left ARM64 peak and readiness split.
Keep the default GC policy.

| Target | Peak above corrected .NET 10 | Rate gain | CPU reduction | Allocation reduction |
| --- | ---: | ---: | ---: | ---: |
| Linux x64 | 3.01–6.88% | 44–48% | 43–44% | About 62% |
| Linux ARM64 | 9.18–9.48% | 18–25% | 34–39% | About 62% |

ARM64 has little margin to the 10% peak limit. Check real replica limits
and simultaneous starts. Dynamic PGO can help long-running workloads.
Recheck sustained throughput and the site's mix of other Admin routes
before promotion. These trials use independent hosts and compare each
candidate with its own references.

The [integrated build](dotnet11-integrated-admin.md) exceeded the 10%
peak working set limit in all four comparisons of the ARM64 repeat.
Median memory at the end of a process can miss that peak. The tests here
keep the original workload, limits, Server GC and all samples. Each trial
changes one setting in the managed Release Admin project.

* [Disable dynamic PGO](https://github.com/nickna/Conduit/commit/e6ea6b85f91e3014be5531b93d0f01e8b544fdab)
  while keeping tiered compilation. The first ARM64 throughput control
  ratio reached 1.05324, beyond 1.05. The workflow skipped those comparisons.
  Keep this failed attempt alongside the fresh ARM64 run.
* [Set GC memory conservation to five](https://github.com/nickna/Conduit/commit/385b27fe6aef4c3c253b892b75e4a13688024ebc)
  with normal tiering. This [runtime option](https://learn.microsoft.com/en-us/dotnet/core/runtime-config/garbage-collector)
  can trade more frequent collections for smaller heaps.
* We cancelled a [queued workstation GC experiment](https://github.com/nickna/Conduit/actions/runs/47579769754)
  because it changed the collector required by the comparison. It supplies
  no measurements.

Each comparison runs six fresh processes per build in balanced order.
Eight clients make authenticated settings reads. Record the first read
separately. Measure rate and latency over 20,000 calls after 5,000 warmups.
Normalize CPU and allocations over all 25,000 calls in the server window.
Use calibrated instrumented blocks for allocations only. The log, ledger
and group snapshots must remain unchanged across reads.

Apply the [agreed limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929)
to each architecture and metric. Both directions between identical copies
of [corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097)
must stay within 1.05 in two independent control and two comparison blocks.
Require rate at least 0.95, CPU and allocations at most 1.05 and sampled
peak at most 1.10. Within each pair allow the larger of 5% or 2 ms for
completion latency and 10% or 50 ms for readiness. Use unrounded paired
medians for decisions. A split or failed control leaves the metric undecided.
Keep first launches and sustained production traffic as separate staging checks.

## [Arm64 · Dynamic PGO off · throughput](https://github.com/nickna/Conduit/actions/runs/47579584985)

[control 1](https://github.com/nickna/Conduit/actions/runs/47579584985/artifacts/15958225842) (Neoverse-N2), [control 2](https://github.com/nickna/Conduit/actions/runs/47579584985/artifacts/15958151268) (Neoverse-N2).

Only the two control blocks ran. The throughput copy check failed. No candidate decision is possible here. The independent repeat below uses four new blocks.

## [X64 · Dynamic PGO off · throughput](https://github.com/nickna/Conduit/actions/runs/47579584985)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47579584985/artifacts/15957733535) (Intel(R) Xeon(R) 6975P-C), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47579584985/artifacts/15957873267) (Intel(R) Xeon(R) 6975P-C), [control 1](https://github.com/nickna/Conduit/actions/runs/47579584985/artifacts/15957911885) (Intel(R) Xeon(R) 6975P-C), [control 2](https://github.com/nickna/Conduit/actions/runs/47579584985/artifacts/15957737525) (Intel(R) Xeon(R) 6975P-C).

| Metric | Worst copy ratio | Candidate ratios | Misses of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Validated rate | 1.00489 | 1.44503–1.47702 | 0 | Within |
| CPU per read | 1.00508 | 0.56001–0.56978 | 0 | Within |
| Sampled peak | 1.01089 | 1.03014–1.06876 | 0 | Within |
| Readiness | 1.00560 | 0.99720–1.02537 | 0 | Within |
| Completion p50 | 1.00589 | 0.66507–0.67540 | 0 | Within |
| Completion p95 | 1.01552 | 0.70153–0.72986 | 0 | Within |
| Completion p99 | 1.03618 | 0.74090–0.75954 | 0 | Within |

## [Arm64 · Dynamic PGO off · throughput](https://github.com/nickna/Conduit/actions/runs/47581152306)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47581152306/artifacts/15959590285) (Neoverse-N2), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47581152306/artifacts/15959256168) (Neoverse-N2), [control 1](https://github.com/nickna/Conduit/actions/runs/47581152306/artifacts/15958905209) (Neoverse-V3), [control 2](https://github.com/nickna/Conduit/actions/runs/47581152306/artifacts/15958423855) (Neoverse-N2).

| Metric | Worst copy ratio | Candidate ratios | Misses of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Validated rate | 1.01866 | 1.17880–1.25352 | 0 | Within |
| CPU per read | 1.02139 | 0.61034–0.65522 | 0 | Within |
| Sampled peak | 1.01843 | 1.09179–1.09484 | 0 | Within |
| Readiness | 1.00404 | 1.02902–1.03477 | 0 | Within |
| Completion p50 | 1.01735 | 0.81124–0.85374 | 0 | Within |
| Completion p95 | 1.01620 | 0.75407–0.81389 | 0 | Within |
| Completion p99 | 1.03182 | 0.74239–0.80611 | 0 | Within |

## [Arm64 · Dynamic PGO off · precise](https://github.com/nickna/Conduit/actions/runs/47581155730)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47581155730/artifacts/15959106450) (Neoverse-N2), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47581155730/artifacts/15958991806) (Neoverse-V3), [control 1](https://github.com/nickna/Conduit/actions/runs/47581155730/artifacts/15957879686) (Neoverse-N2), [control 2](https://github.com/nickna/Conduit/actions/runs/47581155730/artifacts/15958348706) (Neoverse-V3).

| Metric | Worst copy ratio | Candidate ratios | Misses of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Allocated bytes per read | 1.00065 | 0.37875–0.38344 | 0 | Within |

## [X64 · Dynamic PGO off · precise](https://github.com/nickna/Conduit/actions/runs/47581155730)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47581155730/artifacts/15958534518) (AMD EPYC 7763 64-Core Processor), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47581155730/artifacts/15958224619) (Intel(R) Xeon(R) 6975P-C), [control 1](https://github.com/nickna/Conduit/actions/runs/47581155730/artifacts/15958163496) (Intel(R) Xeon(R) 6975P-C), [control 2](https://github.com/nickna/Conduit/actions/runs/47581155730/artifacts/15958398780) (Intel(R) Xeon(R) 6975P-C).

| Metric | Worst copy ratio | Candidate ratios | Misses of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Allocated bytes per read | 1.00098 | 0.37892–0.38135 | 0 | Within |

## [Arm64 · Memory conservation · throughput](https://github.com/nickna/Conduit/actions/runs/47579619649)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47579619649/artifacts/15958681855) (Neoverse-N2), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47579619649/artifacts/15957414734) (Neoverse-V3), [control 1](https://github.com/nickna/Conduit/actions/runs/47579619649/artifacts/15958665450) (Neoverse-N2), [control 2](https://github.com/nickna/Conduit/actions/runs/47579619649/artifacts/15958695465) (Neoverse-N2).

| Metric | Worst copy ratio | Candidate ratios | Misses of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Validated rate | 1.02472 | 0.97327–1.00804 | 0 | Within |
| CPU per read | 1.02061 | 0.81712–0.89669 | 0 | Within |
| Sampled peak | 1.00442 | 1.09366–1.10762 | 2 | Mixed |
| Readiness | 1.01547 | 1.07048–1.11754 | 1 | Mixed |
| Completion p50 | 1.02469 | 1.00357–1.05014 | 0 | Within |
| Completion p95 | 1.01709 | 0.94887–0.97668 | 0 | Within |
| Completion p99 | 1.02524 | 0.91716–0.96201 | 0 | Within |

## [X64 · Memory conservation · throughput](https://github.com/nickna/Conduit/actions/runs/47579619649)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47579619649/artifacts/15958117822) (Intel(R) Xeon(R) 6975P-C), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47579619649/artifacts/15957524534) (Intel(R) Xeon(R) 6975P-C), [control 1](https://github.com/nickna/Conduit/actions/runs/47579619649/artifacts/15958341341) (AMD EPYC 9V74 80-Core Processor), [control 2](https://github.com/nickna/Conduit/actions/runs/47579619649/artifacts/15957907338) (Intel(R) Xeon(R) 6975P-C).

| Metric | Worst copy ratio | Candidate ratios | Misses of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Validated rate | 1.03522 | 1.05498–1.08842 | 0 | Within |
| CPU per read | 1.04469 | 0.80895–0.83686 | 0 | Within |
| Sampled peak | 1.00556 | 1.00726–1.08854 | 0 | Within |
| Readiness | 1.02829 | 1.07096–1.08137 | 0 | Within |
| Completion p50 | 1.04453 | 0.91755–0.94810 | 0 | Within |
| Completion p95 | 1.03485 | 0.89275–0.92799 | 0 | Within |
| Completion p99 | 1.03296 | 0.88526–0.92386 | 0 | Within |

## First launch and memory

Each cell gives readiness in ms on the first launch, median readiness on the next five launches and the median sampled peak across all six in MiB. All processes start fresh. Host state can carry over. Keep these observations separate from the paired decisions above.

| Target and comparison | CPU | Original | Copy | Candidate |
| --- | --- | ---: | ---: | ---: |
| X64 Dynamic PGO off 1 | Intel(R) Xeon(R) 6975P-C | 2318 / 1858 / 250.5 | 1866 / 1860 / 247.5 | 2695 / 1892 / 268.0 |
| X64 Dynamic PGO off 2 | Intel(R) Xeon(R) 6975P-C | 3101 / 1865 / 250.0 | 1873 / 1866 / 250.3 | 2668 / 1866 / 258.4 |
| Arm64 Dynamic PGO off 1 | Neoverse-N2 | 3447 / 2639 / 258.2 | 2643 / 2636 / 257.7 | 3732 / 2723 / 282.2 |
| Arm64 Dynamic PGO off 2 | Neoverse-N2 | 3590 / 2748 / 258.2 | 2641 / 2755 / 258.5 | 4428 / 2841 / 282.4 |
| Arm64 Memory conservation 1 | Neoverse-N2 | 3650 / 2747 / 258.1 | 2659 / 2743 / 258.2 | 4564 / 2947 / 286.7 |
| Arm64 Memory conservation 2 | Neoverse-V3 | 2199 / 1528 / 254.0 | 1549 / 1529 / 254.9 | 2472 / 1655 / 278.8 |
| X64 Memory conservation 1 | Intel(R) Xeon(R) 6975P-C | 2440 / 1968 / 251.2 | 1971 / 1970 / 250.8 | 3155 / 2070 / 272.5 |
| X64 Memory conservation 2 | Intel(R) Xeon(R) 6975P-C | 2581 / 1865 / 250.3 | 1881 / 1867 / 250.6 | 2806 / 1996 / 252.7 |

The [index](dotnet11-admin-runtime.json) records per-block observations, copy checks, ZIP digests, bound publication hashes and the runtime configuration hashes we verified inside each archive. Replay each collection using the [Admin procedure](../../scripts/qualification/AdminCache/README.txt). Keep the earlier [integrated result](dotnet11-integrated-admin.md) and the [release decision](managed-release.md) with these trials.
