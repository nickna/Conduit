# Longer x64 streaming comparisons

The [initial study](dotnet11-tiered-pgo-streaming.md) found differences between identical copies. We retained those results and tested the affected cases on fresh native Linux x64 hosts. The [protocol](https://github.com/nickna/Conduit/issues/1766#issuecomment-7440392692) kept the original workload, per-process request counts and [limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929). The [separate Responses study](dotnet11-tiered-pgo-core-extended.md) covers both targets.

The [harness](https://github.com/nickna/Conduit/commit/3564c6aff646ab89f66c8851a2adf516853b60ff) runs three balanced cycles. Each median uses all 18 pairs on one host. Two hosts run only identical copies of [corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097). Two more run both copies and the [managed .NET 11 candidate](https://github.com/nickna/Conduit/commit/a846e7697daf7ccc55ee5fc5ddd8b283de279fbc). Keep the host results separate. The two values in each comparison row use the original and its copy in that order.

For each metric require both identical-copy directions at most 1.05 on all four hosts. Require all four candidate comparisons to meet their own limit. Count numerical misses even when a control fails. A failed control or mixed result leaves that metric undecided. Use the original measurements before rounding. Throughput must reach 0.95, CPU must stay within 1.05 and peak memory within 1.10. For completion p50 and readiness take the median ratio to each pair's allowed maximum. Allow the larger of 5% or 2 ms for completion and 10% or 50 ms for readiness. First content is descriptive. These short samples cannot establish tail latency.

All 80,640 requests including warmups validated. Known spend drained and reconciled exactly in each isolated store. The summed synthetic debit was 6.04800000 USD. These ordinary runs cannot establish allocation ratios.

## [paced1000](https://github.com/nickna/Conduit/actions/runs/47534690548)

Readiness varied between identical copies.
Each process served 8 warmups and 12 measured requests at concurrency 4.

| Metric | Worst identical-copy ratio | Candidate ratios | Misses out of four | Result |
| --- | ---: | --- | ---: | --- |
| CPU per stream | 1.02044 | 0.51566–0.60634 | 0 | Within |
| Validated rate | 1.00319 | 0.98472–0.99107 | 0 | Within |
| Completion p50 | 1.00432 | 0.99407–1.00694 | 0 | Within |
| Readiness | 1.00427 | 0.94984–0.98968 | 0 | Within |
| Sampled peak working set | 1.00303 | 0.97309–0.98427 | 0 | Within |

| Block | Processor | Largest control and metric | CPU ratios | First content p50 differences, ms |
| --- | --- | --- | --- | --- |
| [control 1](https://github.com/nickna/Conduit/actions/runs/47534690548/artifacts/15939298336) | AMD EPYC 9V45 96-Core Processor | 1.02044 (CPU per stream) | — | — |
| [control 2](https://github.com/nickna/Conduit/actions/runs/47534690548/artifacts/15938779625) | AMD EPYC 9V45 96-Core Processor | 1.00427 (Readiness) | — | — |
| [comparison 1](https://github.com/nickna/Conduit/actions/runs/47534690548/artifacts/15940598969) | Intel(R) Xeon(R) 6975P-C | 1.00872 (CPU per stream) | 0.60438 / 0.60634 | -0.20 / +0.11 |
| [comparison 2](https://github.com/nickna/Conduit/actions/runs/47534690548/artifacts/15940923029) | AMD EPYC 9V74 80-Core Processor | 1.01699 (CPU per stream) | 0.51566 / 0.51837 | -0.23 / -1.28 |

## [burstWarm](https://github.com/nickna/Conduit/actions/runs/47535790972)

Rate and completion p50 varied between identical copies.
Each process served 320 warmups and 96 measured requests at concurrency 4.

| Metric | Worst identical-copy ratio | Candidate ratios | Misses out of four | Result |
| --- | ---: | --- | ---: | --- |
| CPU per stream | 1.02060 | 0.72681–0.75357 | 0 | Within |
| Validated rate | 1.03486 | 1.16797–1.22482 | 0 | Within |
| Completion p50 | 1.03608 | 0.81405–0.82884 | 0 | Within |
| Readiness | 1.00385 | 0.95029–0.99528 | 0 | Within |
| Sampled peak working set | 1.01516 | 0.96667–0.98793 | 0 | Within |

| Block | Processor | Largest control and metric | CPU ratios | First content p50 differences, ms |
| --- | --- | --- | --- | --- |
| [control 1](https://github.com/nickna/Conduit/actions/runs/47535790972/artifacts/15940369113) | Intel(R) Xeon(R) 6975P-C | 1.03608 (Completion p50) | — | — |
| [control 2](https://github.com/nickna/Conduit/actions/runs/47535790972/artifacts/15941011978) | AMD EPYC 9V74 80-Core Processor | 1.00382 (CPU per stream) | — | — |
| [comparison 1](https://github.com/nickna/Conduit/actions/runs/47535790972/artifacts/15942782432) | Intel(R) Xeon(R) 6975P-C | 1.01298 (Completion p50) | 0.75152 / 0.75357 | +1.86 / +1.81 |
| [comparison 2](https://github.com/nickna/Conduit/actions/runs/47535790972/artifacts/15943267229) | AMD EPYC 9V74 80-Core Processor | 1.00651 (Sampled peak working set) | 0.72681 / 0.72702 | +1.46 / +2.13 |

## [enhanced64](https://github.com/nickna/Conduit/actions/runs/47535793497)

CPU varied between identical copies.
Each process served 0 warmups and 1 measured requests at concurrency 1.

| Metric | Worst identical-copy ratio | Candidate ratios | Misses out of four | Result |
| --- | ---: | --- | ---: | --- |
| CPU per stream | 1.03800 | 0.64370–0.66030 | 0 | Within |
| Validated rate | 1.00239 | 0.97727–1.00399 | 0 | Within |
| Completion p50 | 1.00219 | 0.99601–1.02347 | 0 | Within |
| Readiness | 1.00255 | 0.94714–0.96291 | 0 | Within |
| Sampled peak working set | 1.00455 | 1.03309–1.04261 | 0 | Within |

| Block | Processor | Largest control and metric | CPU ratios | First content p50 differences, ms |
| --- | --- | --- | --- | --- |
| [control 1](https://github.com/nickna/Conduit/actions/runs/47535793497/artifacts/15939699070) | Intel(R) Xeon(R) 6973P-C | 1.03800 (CPU per stream) | — | — |
| [control 2](https://github.com/nickna/Conduit/actions/runs/47535793497/artifacts/15940565723) | Intel(R) Xeon(R) 6975P-C | 1.01392 (CPU per stream) | — | — |
| [comparison 1](https://github.com/nickna/Conduit/actions/runs/47535793497/artifacts/15940789630) | Intel(R) Xeon(R) Platinum 8370C CPU @ 2.80GHz | 1.02335 (CPU per stream) | 0.64547 / 0.66030 | +33.35 / +36.77 |
| [comparison 2](https://github.com/nickna/Conduit/actions/runs/47535793497/artifacts/15941259143) | Intel(R) Xeon(R) 6975P-C | 1.00938 (CPU per stream) | 0.64370 / 0.65165 | +13.07 / +21.39 |

## [slowPair](https://github.com/nickna/Conduit/actions/runs/47537106568)

The additional six-pair Xeon coverage study had a readiness control ratio of 1.05099. The original six-pair study had valid readiness controls. Keep both outcomes separate.
Each process served 1 warmups and 10 measured requests at concurrency 2.

| Metric | Worst identical-copy ratio | Candidate ratios | Misses out of four | Result |
| --- | ---: | --- | ---: | --- |
| CPU per stream | 1.02933 | 0.55220–0.60681 | 0 | Within |
| Validated rate | 1.02193 | 0.98223–1.01218 | 0 | Within |
| Completion p50 | 1.02234 | 0.98404–1.01829 | 0 | Within |
| Readiness | 1.00221 | 0.95369–0.99472 | 0 | Within |
| Sampled peak working set | 1.00749 | 0.97635–0.98083 | 0 | Within |

| Block | Processor | Largest control and metric | CPU ratios | First content p50 differences, ms |
| --- | --- | --- | --- | --- |
| [control 1](https://github.com/nickna/Conduit/actions/runs/47537106568/artifacts/15941155524) | Intel(R) Xeon(R) 6975P-C | 1.01784 (CPU per stream) | — | — |
| [control 2](https://github.com/nickna/Conduit/actions/runs/47537106568/artifacts/15940133666) | AMD EPYC 9V45 96-Core Processor | 1.02933 (CPU per stream) | — | — |
| [comparison 1](https://github.com/nickna/Conduit/actions/runs/47537106568/artifacts/15941908456) | AMD EPYC 7763 64-Core Processor | 1.00830 (Validated rate) | 0.55220 / 0.55458 | -0.93 / -2.12 |
| [comparison 2](https://github.com/nickna/Conduit/actions/runs/47537106568/artifacts/15942256745) | Intel(R) Xeon(R) 6975P-C | 1.02234 (Completion p50) | 0.60681 / 0.60361 | +1.33 / +1.99 |

## Independent replay

Save the linked ZIPs before expiry. From the repository root run the following with one or more ZIP paths. The [index](dotnet11-tiered-pgo-extended.json) binds every ZIP and records the comparisons. Replay checks each original observation through the summary, controls and financial reconciliation. It also recomputes the per-metric limits in each block. Review all four blocks together before deciding a metric.

```sh
python scripts/qualification/replay_stream.py --index evidence/dotnet11-qualification/dotnet11-tiered-pgo-extended.json BLOCK.zip
```
