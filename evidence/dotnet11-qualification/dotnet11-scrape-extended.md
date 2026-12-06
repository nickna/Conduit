# Longer streaming comparisons after the scrape change

The [first streaming runs](dotnet11-scrape-streaming.md) found differences between identical copies. Keep those results separate. These follow-ups use the [same limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929), workloads and requests per process. Each native Linux host runs three balanced launch cycles. Use all 18 pairs for the median on each host.

Two hosts run only identical copies of [corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097). Two more run both copies and the [managed .NET 11 candidate](https://github.com/nickna/Conduit/commit/e6f0ba205750b620195840225b13a104eae9316a). Keep the host results separate. The two values in each comparison row use the original and its copy in that order.

For each metric require both identical-copy directions at most 1.05 on all four hosts. Require all four candidate comparisons to meet their own limit. Count numerical misses even when a control fails. A failed control or mixed result leaves that metric undecided. Use the original measurements before rounding. Throughput must reach 0.95, CPU must stay within 1.05 and peak memory within 1.10. For completion p50 and readiness take the median ratio to each pair's allowed maximum. Allow the larger of 5% or 2 ms for completion and 10% or 50 ms for readiness. First content is descriptive. These short samples cannot establish tail latency.

All 76,860 requests including warmups validated. Known spend drained and reconciled exactly in each isolated store. The summed synthetic debit was 5.76450000 USD. These ordinary runs cannot establish allocation ratios.

## [Arm64 burstWarm](https://github.com/nickna/Conduit/actions/runs/47556389944)

Readiness, CPU, rate and completion p50 varied between identical copies.
Each process served 320 warmups and 96 measured requests at concurrency 4.

| Metric | Worst identical-copy ratio | Candidate ratios | Misses out of four | Result |
| --- | ---: | --- | ---: | --- |
| CPU per stream | 1.01781 | 0.81379–0.87636 | 0 | Within |
| Validated rate | 1.02092 | 1.12593–1.14826 | 0 | Within |
| Completion p50 | 1.02806 | 0.85884–0.89140 | 0 | Within |
| Readiness | 1.01575 | 1.03629–1.04012 | 0 | Within |
| Sampled peak working set | 1.01874 | 1.02218–1.04217 | 0 | Within |

| Block | Processor | Largest control and metric | CPU ratios | First content p50 differences, ms |
| --- | --- | --- | --- | --- |
| [control 1](https://github.com/nickna/Conduit/actions/runs/47556389944/artifacts/15949589968) | Neoverse-N2 | 1.01603 (CPU per stream) | — | — |
| [control 2](https://github.com/nickna/Conduit/actions/runs/47556389944/artifacts/15950082544) | Neoverse-V3 | 1.00557 (Validated rate) | — | — |
| [comparison 1](https://github.com/nickna/Conduit/actions/runs/47556389944/artifacts/15954112001) | Neoverse-N2 | 1.02806 (Completion p50) | 0.87636 / 0.85725 | +0.15 / -1.93 |
| [comparison 2](https://github.com/nickna/Conduit/actions/runs/47556389944/artifacts/15953532023) | Neoverse-N2 | 1.01781 (CPU per stream) | 0.83109 / 0.81379 | -0.07 / -0.73 |

## [X64 slowPair](https://github.com/nickna/Conduit/actions/runs/47558792644)

One of four candidate CPU ratios exceeded 1.05 in the first x64 set.
Each process served 1 warmups and 10 measured requests at concurrency 2.

| Metric | Worst identical-copy ratio | Candidate ratios | Misses out of four | Result |
| --- | ---: | --- | ---: | --- |
| CPU per stream | 1.01532 | 0.95699–1.03689 | 0 | Within |
| Validated rate | 1.01646 | 0.98117–1.00554 | 0 | Within |
| Completion p50 | 1.01347 | 0.99315–1.01473 | 0 | Within |
| Readiness | 1.00434 | 1.00781–1.04009 | 0 | Within |
| Sampled peak working set | 1.00418 | 1.00582–1.02140 | 0 | Within |

| Block | Processor | Largest control and metric | CPU ratios | First content p50 differences, ms |
| --- | --- | --- | --- | --- |
| [control 1](https://github.com/nickna/Conduit/actions/runs/47558792644/artifacts/15950806727) | Intel(R) Xeon(R) 6975P-C | 1.01646 (Validated rate) | — | — |
| [control 2](https://github.com/nickna/Conduit/actions/runs/47558792644/artifacts/15951191148) | Intel(R) Xeon(R) 6975P-C | 1.00499 (CPU per stream) | — | — |
| [comparison 1](https://github.com/nickna/Conduit/actions/runs/47558792644/artifacts/15953236770) | AMD EPYC 7763 64-Core Processor | 1.01532 (CPU per stream) | 0.96379 / 0.95699 | -4.24 / -5.23 |
| [comparison 2](https://github.com/nickna/Conduit/actions/runs/47558792644/artifacts/15952473055) | Intel(R) Xeon(R) 6975P-C | 1.01323 (Completion p50) | 1.03689 / 1.02731 | -2.23 / -1.06 |

## Independent replay

Save the linked ZIPs before expiry. From the repository root run the following with one or more ZIP paths. The [index](dotnet11-scrape-extended.json) binds every ZIP and records the comparisons. Replay checks each original observation through the summary, controls and financial reconciliation. It also recomputes the per-metric limits in each block. Review all four blocks together before deciding a metric.

```sh
python scripts/qualification/replay_stream.py --index evidence/dotnet11-qualification/dotnet11-scrape-extended.json BLOCK.zip
```
