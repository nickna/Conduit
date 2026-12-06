# Longer streaming comparisons with the combined changes

**All 20 decisions met their limits in the four complete collections.**
The sustained burst used 32–34% less CPU on ARM64 and 29–32% less on
x64. Both x64 64 KiB transfers met their CPU, rate, completion, memory
and readiness limits. The earlier x64 standard transfer stopped at an
invalid control. Its two archives remain below.

The [first streaming runs](dotnet11-filtered-streaming.md) found differences between identical copies. Keep those results separate. These follow-ups use the [same limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929), workloads and requests per process. Each native Linux host runs three balanced launch cycles. Use all 18 pairs for the median on each host.

Two hosts run only identical copies of [corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097). Two more run both copies and the [managed .NET 11 candidate](https://github.com/nickna/Conduit/commit/a56a48b4791345b059dd6b633bcd3e1fdd3738c0). Keep the host results separate. The two values in each comparison row use the original and its copy in that order.

For each metric require both identical-copy directions at most 1.05 on all four hosts. Require all four candidate comparisons to meet their own limit. Count numerical misses even when a control fails. A failed control or mixed result leaves that metric undecided. Use the original measurements before rounding. Throughput must reach 0.95, CPU must stay within 1.05 and peak memory within 1.10. For completion p50 and readiness take the median ratio to each pair's allowed maximum. Allow the larger of 5% or 2 ms for completion and 10% or 50 ms for readiness. First content is descriptive. These short samples cannot establish tail latency.

All 150,192 requests including warmups validated. Known spend drained and reconciled exactly in each isolated store. The summed synthetic debit was 11.26440000 USD. These ordinary runs cannot establish allocation ratios.

## [Arm64 burstWarm](https://github.com/nickna/Conduit/actions/runs/47563924944)

CPU, rate and completion p50 controls failed. The first workflow skipped candidate comparisons.
Each process served 320 warmups and 96 measured requests at concurrency 4.

| Metric | Worst identical-copy ratio | Candidate ratios | Misses out of four | Result |
| --- | ---: | --- | ---: | --- |
| CPU per stream | 1.04163 | 0.65630–0.68476 | 0 | Within |
| Validated rate | 1.03537 | 1.24160–1.28375 | 0 | Within |
| Completion p50 | 1.04069 | 0.75507–0.79649 | 0 | Within |
| Readiness | 1.00444 | 0.97509–1.00032 | 0 | Within |
| Sampled peak working set | 1.00976 | 0.94582–0.97187 | 0 | Within |

| Block | Processor | Largest control and metric | CPU ratios | First content p50 differences, ms |
| --- | --- | --- | --- | --- |
| [control 1](https://github.com/nickna/Conduit/actions/runs/47563924944/artifacts/15952557491) | Neoverse-V3 | 1.01992 (Completion p50) | — | — |
| [control 2](https://github.com/nickna/Conduit/actions/runs/47563924944/artifacts/15953198483) | Neoverse-N2 | 1.04163 (CPU per stream) | — | — |
| [comparison 1](https://github.com/nickna/Conduit/actions/runs/47563924944/artifacts/15954920936) | Neoverse-V3 | 1.02586 (Validated rate) | 0.66391 / 0.65630 | -1.92 / -2.32 |
| [comparison 2](https://github.com/nickna/Conduit/actions/runs/47563924944/artifacts/15954919993) | Neoverse-N2 | 1.03806 (CPU per stream) | 0.66498 / 0.68476 | -3.94 / -3.25 |

## [X64 standard64](https://github.com/nickna/Conduit/actions/runs/47569568103)

The first x64 CPU control reached 1.064802. The workflow skipped comparisons.
Each process served 0 warmups and 1 measured requests at concurrency 1.

| Metric | Worst identical-copy ratio | Candidate ratios | Misses out of four | Result |
| --- | ---: | --- | ---: | --- |
| CPU per stream | 1.02339 | 0.68698–0.70660 | 0 | Within |
| Validated rate | 1.01481 | 1.00677–1.01251 | 0 | Within |
| Completion p50 | 1.01488 | 0.98766–0.99320 | 0 | Within |
| Readiness | 1.00515 | 0.95398–0.99335 | 0 | Within |
| Sampled peak working set | 1.00310 | 0.99011–0.99416 | 0 | Within |

| Block | Processor | Largest control and metric | CPU ratios | First content p50 differences, ms |
| --- | --- | --- | --- | --- |
| [control 1](https://github.com/nickna/Conduit/actions/runs/47569568103/artifacts/15954572224) | Intel(R) Xeon(R) 6975P-C | 1.02339 (CPU per stream) | — | — |
| [control 2](https://github.com/nickna/Conduit/actions/runs/47569568103/artifacts/15954044496) | AMD EPYC 9V74 80-Core Processor | 1.00515 (Readiness) | — | — |
| [comparison 1](https://github.com/nickna/Conduit/actions/runs/47569568103/artifacts/15956425117) | Intel(R) Xeon(R) 6975P-C | 1.01235 (CPU per stream) | 0.70660 / 0.69681 | -46.82 / -48.60 |
| [comparison 2](https://github.com/nickna/Conduit/actions/runs/47569568103/artifacts/15955807361) | AMD EPYC 7763 64-Core Processor | 1.01217 (CPU per stream) | 0.68855 / 0.68698 | -64.61 / -79.73 |

## [X64 enhanced64](https://github.com/nickna/Conduit/actions/runs/47567680154)

CPU varied between identical copies.
Each process served 0 warmups and 1 measured requests at concurrency 1.

| Metric | Worst identical-copy ratio | Candidate ratios | Misses out of four | Result |
| --- | ---: | --- | ---: | --- |
| CPU per stream | 1.04113 | 0.57520–0.60664 | 0 | Within |
| Validated rate | 1.01662 | 0.99617–1.00277 | 0 | Within |
| Completion p50 | 1.01662 | 0.99726–1.00382 | 0 | Within |
| Readiness | 1.00165 | 0.95394–0.99670 | 0 | Within |
| Sampled peak working set | 1.00198 | 1.03221–1.03633 | 0 | Within |

| Block | Processor | Largest control and metric | CPU ratios | First content p50 differences, ms |
| --- | --- | --- | --- | --- |
| [control 1](https://github.com/nickna/Conduit/actions/runs/47567680154/artifacts/15954045749) | Intel(R) Xeon(R) 6975P-C | 1.04113 (CPU per stream) | — | — |
| [control 2](https://github.com/nickna/Conduit/actions/runs/47567680154/artifacts/15953449962) | AMD EPYC 9V45 96-Core Processor | 1.01655 (CPU per stream) | — | — |
| [comparison 1](https://github.com/nickna/Conduit/actions/runs/47567680154/artifacts/15955072670) | AMD EPYC 7763 64-Core Processor | 1.00418 (Validated rate) | 0.57520 / 0.59704 | -57.83 / -55.38 |
| [comparison 2](https://github.com/nickna/Conduit/actions/runs/47567680154/artifacts/15953914762) | Intel(R) Xeon(R) 6975P-C | 1.02470 (CPU per stream) | 0.59679 / 0.60664 | -31.01 / -41.98 |

## [X64 burstWarm](https://github.com/nickna/Conduit/actions/runs/47568246097)

CPU and completion p50 controls failed in one comparison block.
Each process served 320 warmups and 96 measured requests at concurrency 4.

| Metric | Worst identical-copy ratio | Candidate ratios | Misses out of four | Result |
| --- | ---: | --- | ---: | --- |
| CPU per stream | 1.01342 | 0.68183–0.70596 | 0 | Within |
| Validated rate | 1.02222 | 1.22206–1.26882 | 0 | Within |
| Completion p50 | 1.03230 | 0.77622–0.78628 | 0 | Within |
| Readiness | 1.00534 | 0.95241–0.97282 | 0 | Within |
| Sampled peak working set | 1.00419 | 0.96423–0.97206 | 0 | Within |

| Block | Processor | Largest control and metric | CPU ratios | First content p50 differences, ms |
| --- | --- | --- | --- | --- |
| [control 1](https://github.com/nickna/Conduit/actions/runs/47568246097/artifacts/15953709735) | Intel(R) Xeon(R) 6975P-C | 1.01015 (CPU per stream) | — | — |
| [control 2](https://github.com/nickna/Conduit/actions/runs/47568246097/artifacts/15954777673) | AMD EPYC 7763 64-Core Processor | 1.01238 (Completion p50) | — | — |
| [comparison 1](https://github.com/nickna/Conduit/actions/runs/47568246097/artifacts/15957358782) | AMD EPYC 7763 64-Core Processor | 1.01639 (Completion p50) | 0.68357 / 0.68183 | -2.93 / -2.25 |
| [comparison 2](https://github.com/nickna/Conduit/actions/runs/47568246097/artifacts/15957510937) | Intel(R) Xeon(R) 6975P-C | 1.03230 (Completion p50) | 0.70596 / 0.70417 | -3.03 / -2.49 |

## Earlier extended x64 standard transfer attempt

The [first 18-pair dispatch](https://github.com/nickna/Conduit/actions/runs/47564621708) stopped before comparisons. The [first control](https://github.com/nickna/Conduit/actions/runs/47564621708/artifacts/15952728448) passed. In the [second control](https://github.com/nickna/Conduit/actions/runs/47564621708/artifacts/15953356758) the CPU ratio reached 1.05059991. Keep both archives in the index. Their 72 validated calls and 0.00540000 USD are included in the totals. The separate repeat uses four fresh hosts and the same workload, repetitions and limits. No control is shared across attempts.

## Independent replay

Save the linked ZIPs before expiry. From the repository root run the following with one or more ZIP paths. The [index](dotnet11-filtered-extended.json) binds every ZIP and records the comparisons. Replay checks each original observation through the summary, controls and financial reconciliation. It also recomputes the per-metric limits in each block. Review all four blocks together before deciding a metric.

```sh
python scripts/qualification/replay_stream.py --index evidence/dotnet11-qualification/dotnet11-filtered-extended.json BLOCK.zip
```
