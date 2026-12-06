# Longer provider streaming comparisons

The [first provider runs](dotnet11-provider-streaming.md) found differences between identical copies. Keep those results separate. These follow-ups use the [same limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929), workloads and requests per process. Each native Linux host runs three balanced launch cycles. Use all 18 pairs for the median on each host.

Two hosts run only identical copies of [corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097). Two more run both copies and the [managed .NET 11 candidate](https://github.com/nickna/Conduit/commit/923e387f14f61927b8432c0ab68936db013e2943). Keep the host results separate. The two values in each comparison row use the original and its copy in that order.

For each metric require both identical-copy directions at most 1.05 on all four hosts. Require all four candidate comparisons to meet their own limit. Count numerical misses even when a control fails. A failed control or mixed result leaves that metric undecided. Use the original measurements before rounding. Throughput must reach 0.95, CPU must stay within 1.05 and peak memory within 1.10. For completion p50 and readiness take the median ratio to each pair's allowed maximum. Allow the larger of 5% or 2 ms for completion and 10% or 50 ms for readiness. First content is descriptive. These short samples cannot establish tail latency.

All 92,340 requests including warmups validated. Known spend drained and reconciled exactly in each isolated store. The summed synthetic debit was 6.92550000 USD. These ordinary runs cannot establish allocation ratios.

## [Arm64 burstWarm](https://github.com/nickna/Conduit/actions/runs/47544117267)

Completion p50 varied between identical copies.
Each process served 320 warmups and 96 measured requests at concurrency 4.

| Metric | Worst identical-copy ratio | Candidate ratios | Misses out of four | Result |
| --- | ---: | --- | ---: | --- |
| CPU per stream | 1.04354 | 0.68070–0.69533 | 0 | Within |
| Validated rate | 1.04289 | 1.22175–1.27711 | 0 | Within |
| Completion p50 | 1.05610 | 0.75823–0.79423 | 0 | Failed control |
| Readiness | 1.00111 | 0.97962–0.99830 | 0 | Within |
| Sampled peak working set | 1.01516 | 0.95012–0.97181 | 0 | Within |

| Block | Processor | Largest control and metric | CPU ratios | First content p50 differences, ms |
| --- | --- | --- | --- | --- |
| [control 1](https://github.com/nickna/Conduit/actions/runs/47544117267/artifacts/15944552878) | Neoverse-N2 | 1.05610 (Completion p50) | — | — |
| [control 2](https://github.com/nickna/Conduit/actions/runs/47544117267/artifacts/15944850308) | Neoverse-N2 | 1.01741 (CPU per stream) | — | — |
| [comparison 1](https://github.com/nickna/Conduit/actions/runs/47544117267/artifacts/15946388424) | Neoverse-N2 | 1.01081 (Sampled peak working set) | 0.68614 / 0.68070 | -2.62 / -2.21 |
| [comparison 2](https://github.com/nickna/Conduit/actions/runs/47544117267/artifacts/15946473907) | Neoverse-N2 | 1.01226 (CPU per stream) | 0.69247 / 0.69533 | -2.18 / -0.28 |

## [X64 standard64](https://github.com/nickna/Conduit/actions/runs/47545280098)

CPU and sampled peak working set varied between identical copies.
Each process served 0 warmups and 1 measured requests at concurrency 1.

| Metric | Worst identical-copy ratio | Candidate ratios | Misses out of four | Result |
| --- | ---: | --- | ---: | --- |
| CPU per stream | 1.03308 | 0.73356–0.75916 | 0 | Within |
| Validated rate | 1.01951 | 0.98158–1.01274 | 0 | Within |
| Completion p50 | 1.01955 | 0.98739–1.01884 | 0 | Within |
| Readiness | 1.00108 | 0.95323–0.97425 | 0 | Within |
| Sampled peak working set | 1.00200 | 0.99710–1.00193 | 0 | Within |

| Block | Processor | Largest control and metric | CPU ratios | First content p50 differences, ms |
| --- | --- | --- | --- | --- |
| [control 1](https://github.com/nickna/Conduit/actions/runs/47545280098/artifacts/15944217453) | Intel(R) Xeon(R) 6975P-C | 1.02755 (CPU per stream) | — | — |
| [control 2](https://github.com/nickna/Conduit/actions/runs/47545280098/artifacts/15944037095) | Intel(R) Xeon(R) 6975P-C | 1.00644 (CPU per stream) | — | — |
| [comparison 1](https://github.com/nickna/Conduit/actions/runs/47545280098/artifacts/15945376852) | Intel(R) Xeon(R) 6975P-C | 1.00982 (Validated rate) | 0.73403 / 0.75232 | -16.01 / -10.49 |
| [comparison 2](https://github.com/nickna/Conduit/actions/runs/47545280098/artifacts/15945676803) | AMD EPYC 7763 64-Core Processor | 1.03308 (CPU per stream) | 0.75916 / 0.73356 | +13.36 / +18.23 |

## [Arm64 slowReader](https://github.com/nickna/Conduit/actions/runs/47548464247)

Readiness varied between identical copies.
Each process served 16 warmups and 80 measured requests at concurrency 8.

| Metric | Worst identical-copy ratio | Candidate ratios | Misses out of four | Result |
| --- | ---: | --- | ---: | --- |
| CPU per stream | 1.01589 | 0.60920–0.62485 | 0 | Within |
| Validated rate | 1.00072 | 0.99606–0.99803 | 0 | Within |
| Completion p50 | 1.00174 | 1.00057–1.00435 | 0 | Within |
| Readiness | 1.00270 | 0.93946–0.99758 | 0 | Within |
| Sampled peak working set | 1.01126 | 0.92564–0.94876 | 0 | Within |

| Block | Processor | Largest control and metric | CPU ratios | First content p50 differences, ms |
| --- | --- | --- | --- | --- |
| [control 1](https://github.com/nickna/Conduit/actions/runs/47548464247/artifacts/15946161239) | Neoverse-V3 | 1.01589 (CPU per stream) | — | — |
| [control 2](https://github.com/nickna/Conduit/actions/runs/47548464247/artifacts/15946501152) | Neoverse-V3 | 1.00688 (Sampled peak working set) | — | — |
| [comparison 1](https://github.com/nickna/Conduit/actions/runs/47548464247/artifacts/15948024718) | Neoverse-V3 | 1.01126 (Sampled peak working set) | 0.61433 / 0.60920 | -1.27 / +0.27 |
| [comparison 2](https://github.com/nickna/Conduit/actions/runs/47548464247/artifacts/15948224787) | Neoverse-N2 | 1.00185 (Sampled peak working set) | 0.62277 / 0.62485 | -0.82 / -1.58 |

## Independent replay

Save the linked ZIPs before expiry. From the repository root run the following with one or more ZIP paths. The [index](dotnet11-provider-extended.json) binds every ZIP and records the comparisons. Replay checks each original observation through the summary, controls and financial reconciliation. It also recomputes the per-metric limits in each block. Review all four blocks together before deciding a metric.

```sh
python scripts/qualification/replay_stream.py --index evidence/dotnet11-qualification/dotnet11-provider-extended.json BLOCK.zip
```
