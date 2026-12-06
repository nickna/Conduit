# Managed Admin after the Prometheus change

**All 16 decisions met the agreed limits.** Both targets used about 62% fewer managed bytes per read. CPU per read fell 18–21% on x64 and 10–12% on ARM64. Throughput rose 4–6% on x64 and fell 1–2% on ARM64. All latency, readiness and sampled memory controls and comparisons passed.

We compared [the .NET 11 APIs](https://github.com/nickna/Conduit/commit/e6f0ba205750b620195840225b13a104eae9316a)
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

## [Arm64 precise](https://github.com/nickna/Conduit/actions/runs/47553766549)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47553766549/artifacts/15948335125) (Neoverse-N2), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47553766549/artifacts/15947373742) (Neoverse-V3), [control 1](https://github.com/nickna/Conduit/actions/runs/47553766549/artifacts/15946598084) (Neoverse-V3), [control 2](https://github.com/nickna/Conduit/actions/runs/47553766549/artifacts/15946184491) (Neoverse-N2).

| Metric | Highest control ratio | Candidate range | Misses out of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Allocated bytes per read | 1.00169 | 0.37962–0.38252 | 0 | Within |

## [Arm64 throughput](https://github.com/nickna/Conduit/actions/runs/47553764005)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47553764005/artifacts/15947945697) (Neoverse-N2), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47553764005/artifacts/15948130564) (Neoverse-N2), [control 1](https://github.com/nickna/Conduit/actions/runs/47553764005/artifacts/15946574342) (Neoverse-N2), [control 2](https://github.com/nickna/Conduit/actions/runs/47553764005/artifacts/15946778806) (Neoverse-N2).

| Metric | Highest control ratio | Candidate range | Misses out of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Throughput | 1.01782 | 0.98289–0.99244 | 0 | Within |
| CPU per read | 1.03068 | 0.87821–0.89544 | 0 | Within |
| Sampled peak | 1.01888 | 1.01160–1.02721 | 0 | Within |
| Readiness | 1.01943 | 1.04762–1.07571 | 0 | Within |
| Completion p50 | 1.02127 | 1.02329–1.03569 | 0 | Within |
| Completion p95 | 1.02301 | 0.96379–0.97275 | 0 | Within |
| Completion p99 | 1.02067 | 0.92777–0.94111 | 0 | Within |

## [X64 precise](https://github.com/nickna/Conduit/actions/runs/47553766549)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47553766549/artifacts/15947488664) (Intel(R) Xeon(R) 6975P-C), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47553766549/artifacts/15947317470) (Intel(R) Xeon(R) 6975P-C), [control 1](https://github.com/nickna/Conduit/actions/runs/47553766549/artifacts/15946744450) (AMD EPYC 9V74 80-Core Processor), [control 2](https://github.com/nickna/Conduit/actions/runs/47553766549/artifacts/15947176456) (AMD EPYC 7763 64-Core Processor).

| Metric | Highest control ratio | Candidate range | Misses out of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Allocated bytes per read | 1.00125 | 0.38115–0.38166 | 0 | Within |

## [X64 throughput](https://github.com/nickna/Conduit/actions/runs/47553764005)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47553764005/artifacts/15947038111) (AMD EPYC 7763 64-Core Processor), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47553764005/artifacts/15947346976) (AMD EPYC 7763 64-Core Processor), [control 1](https://github.com/nickna/Conduit/actions/runs/47553764005/artifacts/15946263917) (Intel(R) Xeon(R) 6975P-C), [control 2](https://github.com/nickna/Conduit/actions/runs/47553764005/artifacts/15946719448) (Intel(R) Xeon(R) 6975P-C).

| Metric | Highest control ratio | Candidate range | Misses out of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Throughput | 1.01075 | 1.04036–1.05995 | 0 | Within |
| CPU per read | 1.00953 | 0.79242–0.82116 | 0 | Within |
| Sampled peak | 1.00847 | 1.01891–1.04118 | 0 | Within |
| Readiness | 1.01898 | 1.04943–1.06902 | 0 | Within |
| Completion p50 | 1.00511 | 0.95623–0.97333 | 0 | Within |
| Completion p95 | 1.02645 | 0.91654–0.94586 | 0 | Within |
| Completion p99 | 1.02923 | 0.90601–0.91214 | 0 | Within |

See the [replay index](dotnet11-scrape-admin.json) for ZIP and input
hashes, host details, raw series and decisions. We verified the ZIP digests,
bound published files and database snapshots and replayed each archived
block. Follow the [Admin procedure](../../scripts/qualification/AdminCache/README.txt).
Keep this focused read separate from the broad matrix, other Admin routes
and the [release decision](managed-release.md).
