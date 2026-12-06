# Managed Admin after integrating batch inference

**Hold this Admin build.** On ARM64 the second collection exceeded the
10% peak working set allowance against both references on both comparison
hosts. All four copy controls passed. No exception was granted.

* The initial ARM64 measurements split on readiness and peak. We repeated
  the same workload on four new hosts after the [broad matrix](dotnet11-integrated-matrix.md)
  also flagged readiness. All four new readiness comparisons passed, but
  the peak ratios were 1.10539–1.11766. The corresponding per-host median
  peaks were 287.0 and 288.6 MiB for the candidate and 257.9–258.9 MiB
  for the references. These peaks matter for replica memory limits even
  when memory later falls.
* On x64 one peak ratio reached 1.11000. All other x64 decisions passed.
  Both targets allocated about 62% fewer bytes per read. Lower cumulative
  allocation alone does not guarantee a smaller peak.
* First launches were variable even between identical copies. Preserve
  the cold observations below and test fresh host readiness separately
  on the deployment hardware.

We compared [the .NET 11 APIs](https://github.com/nickna/Conduit/commit/d5a5852bea5ca3b6428d71ad0c912c580ca655f1)
with [corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097)
on native Linux. The settings read still uses the bounded pool for detached
reads. The [shared scrape endpoint](../../Shared/ConduitLLM.Core/Extensions/PrometheusMetricsEndpointExtensions.cs)
now excludes the async trace provider from counter collection.

Each block uses six fresh processes per build, with balanced launch order.
Eight clients perform authenticated settings reads. Keep the first read
separate. Measure latency and rate over 20,000 reads after 5,000 warmups.
Normalize server CPU and allocations by all 25,000 calls in the window.
The separate instrumented blocks establish allocation only after exercising
and correcting the .NET 10 counter omission. Logs, ledger and group snapshots
were unchanged across the reads.

Apply the [agreed limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929)
independently per metric. In two control blocks and two comparison blocks,
require both directions between identical copies to stay within 1.05.
Compare the candidate with both copies on each comparison host. The ranges
show median paired ratios. Decisions use unrounded measurements. Require
rate at least 0.95, CPU and allocations at most 1.05 and sampled peak at most
1.10. For latency, apply the larger of 5% or 2 ms within each pair. For
readiness allow the larger of 10% or 50 ms. A failed control or a split
leaves that comparison undecided.

## [Arm64 precise](https://github.com/nickna/Conduit/actions/runs/47572218802)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47572218802/artifacts/15956241864) (Neoverse-N2), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47572218802/artifacts/15955428936) (Neoverse-N2), [control 1](https://github.com/nickna/Conduit/actions/runs/47572218802/artifacts/15955048411) (Neoverse-N2), [control 2](https://github.com/nickna/Conduit/actions/runs/47572218802/artifacts/15955073120) (Neoverse-V3).

| Metric | Highest control ratio | Candidate range | Misses out of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Allocated bytes per read | 1.00098 | 0.38211–0.38261 | 0 | Within |

## [Arm64 throughput](https://github.com/nickna/Conduit/actions/runs/47572215061)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47572215061/artifacts/15955997293) (Neoverse-N2), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47572215061/artifacts/15955444136) (Neoverse-N2), [control 1](https://github.com/nickna/Conduit/actions/runs/47572215061/artifacts/15954333607) (Neoverse-N2), [control 2](https://github.com/nickna/Conduit/actions/runs/47572215061/artifacts/15955226040) (Neoverse-N2).

| Metric | Highest control ratio | Candidate range | Misses out of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Throughput | 1.02577 | 0.97248–0.99527 | 0 | Within |
| CPU per read | 1.02390 | 0.88676–0.91221 | 0 | Within |
| Sampled peak | 1.01440 | 1.06120–1.12210 | 2 | Mixed |
| Readiness | 1.01666 | 1.08645–1.10520 | 2 | Mixed |
| Completion p50 | 1.02500 | 1.02373–1.04892 | 0 | Within |
| Completion p95 | 1.04173 | 0.93851–0.96501 | 0 | Within |
| Completion p99 | 1.04829 | 0.91692–0.94334 | 0 | Within |

## [Arm64 readiness repeat](https://github.com/nickna/Conduit/actions/runs/47577199207)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47577199207/artifacts/15957073573) (Neoverse-N2), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47577199207/artifacts/15957790600) (Neoverse-N2), [control 1](https://github.com/nickna/Conduit/actions/runs/47577199207/artifacts/15957226674) (Neoverse-N2), [control 2](https://github.com/nickna/Conduit/actions/runs/47577199207/artifacts/15957426193) (Neoverse-N2).

| Metric | Highest control ratio | Candidate range | Misses out of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Throughput | 1.03960 | 0.95952–1.01453 | 0 | Within |
| CPU per read | 1.03163 | 0.86164–0.91749 | 0 | Within |
| Sampled peak | 1.00503 | 1.10539–1.11766 | 4 | Repeated miss |
| Readiness | 1.00280 | 1.06885–1.08843 | 0 | Within |
| Completion p50 | 1.04482 | 0.99906–1.06342 | 0 | Within |
| Completion p95 | 1.03002 | 0.94004–0.99922 | 0 | Within |
| Completion p99 | 1.02862 | 0.92337–0.97818 | 0 | Within |

## [X64 precise](https://github.com/nickna/Conduit/actions/runs/47572218802)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47572218802/artifacts/15955804227) (AMD EPYC 7763 64-Core Processor), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47572218802/artifacts/15956665205) (AMD EPYC 7763 64-Core Processor), [control 1](https://github.com/nickna/Conduit/actions/runs/47572218802/artifacts/15955251283) (Intel(R) Xeon(R) 6975P-C), [control 2](https://github.com/nickna/Conduit/actions/runs/47572218802/artifacts/15955686015) (AMD EPYC 7763 64-Core Processor).

| Metric | Highest control ratio | Candidate range | Misses out of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Allocated bytes per read | 1.00106 | 0.38046–0.38084 | 0 | Within |

## [X64 throughput](https://github.com/nickna/Conduit/actions/runs/47572215061)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47572215061/artifacts/15954939682) (AMD EPYC 9V74 80-Core Processor), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47572215061/artifacts/15955547651) (AMD EPYC 7763 64-Core Processor), [control 1](https://github.com/nickna/Conduit/actions/runs/47572215061/artifacts/15954323867) (AMD EPYC 7763 64-Core Processor), [control 2](https://github.com/nickna/Conduit/actions/runs/47572215061/artifacts/15955395032) (Intel(R) Xeon(R) 6975P-C).

| Metric | Highest control ratio | Candidate range | Misses out of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Throughput | 1.02616 | 1.03943–1.08115 | 0 | Within |
| CPU per read | 1.03213 | 0.77000–0.81647 | 0 | Within |
| Sampled peak | 1.00656 | 1.01193–1.11000 | 1 | Mixed |
| Readiness | 1.00660 | 1.07568–1.09364 | 0 | Within |
| Completion p50 | 1.02625 | 0.93837–0.97029 | 0 | Within |
| Completion p95 | 1.03547 | 0.90939–0.93572 | 0 | Within |
| Completion p99 | 1.02495 | 0.88794–0.91200 | 0 | Within |

## First launch on each comparison host

Times are milliseconds. Each cell gives the first observation for that build and the median of its following five launches. Every launch starts a fresh process. The first samples share host state and the two identical copies can differ substantially. Keep these observations visible for capacity planning. The paired decisions above include all six launches.

| Target and block | Processor | Original | Copy | Candidate |
| --- | --- | ---: | ---: | ---: |
| Arm64 1 | Neoverse-N2 | 5,401 / 2,761 | 2,733 / 2,859 | 4,965 / 3,059 |
| Arm64 2 | Neoverse-N2 | 3,805 / 2,870 | 2,982 / 2,869 | 5,504 / 3,164 |
| X64 1 | AMD EPYC 9V74 80-Core Processor | 2,760 / 2,082 | 2,104 / 2,081 | 5,706 / 2,276 |
| X64 2 | AMD EPYC 7763 64-Core Processor | 3,496 / 2,740 | 2,775 / 2,754 | 3,998 / 2,952 |
| Arm64 repeat 1 | Neoverse-N2 | 4,405 / 2,765 | 2,753 / 2,757 | 4,131 / 2,959 |
| Arm64 repeat 2 | Neoverse-N2 | 3,864 / 2,873 | 2,957 / 2,964 | 4,667 / 3,164 |

See the [replay index](dotnet11-integrated-admin.json) for ZIP and input
hashes, host details, raw series and decisions. We verified the ZIP digests,
bound published files and database snapshots and replayed each archived
block. Follow the [Admin procedure](../../scripts/qualification/AdminCache/README.txt).
Keep this focused read separate from the broad matrix, other Admin routes
and the [release decision](managed-release.md).
