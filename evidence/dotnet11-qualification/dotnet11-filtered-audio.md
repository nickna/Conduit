# Four-client audio after the metrics filter change

Six of ten isolated metric decisions were within limits. All candidate ratios met their numerical allowances. Reference disagreement leaves x64 rate, CPU and p50 and ARM64 p50 undecided. Of the three original broad misses, only ARM64 rate now has a valid isolated decision. It passed both references on each comparison host.

The [independent repeat](dotnet11-filtered-repeat.md) covers Chat and the fast transfer on the same candidate. The [broad matrix](dotnet11-filtered-matrix.md) recorded lower rates on x64 with a 1 MiB upload and on ARM64 with an 8 MiB upload. ARM64 completion p50 also exceeded its allowance. These results stay in the record. Each broad comparison used five pairs on one host and had no identical-copy control. The isolated trials use new hosts and omit the earlier traffic. They cannot separate process history from host variation.

The [candidate](https://github.com/nickna/Conduit/commit/8bb7f055257d940a31f9cc6930446a97909e3b7e) differs from the [broad revision](https://github.com/nickna/Conduit/commit/a56a48b4791345b059dd6b633bcd3e1fdd3738c0) only under the managed image verification scripts. The Gateway product sources and the original workload catalog match. The [qualification harness](https://github.com/nickna/Conduit/commit/e4de2cdfb8252bc89d90410aa44f25088d0a4c95) adds a selector for the four-client 1 MiB case. Both trials use the original request markers for matching run numbers.

Each native Linux host runs the [corrected .NET 10 reference](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) and its byte-identical copy. Both use SDK 10.0.404 and runtime 10.0.15. Comparison hosts also run the candidate with SDK 11.0.100 and runtime 11.0.0. Only the candidate Gateway sets `System.Runtime.TieredPGO=false`. Each build starts 18 fresh Gateway processes per host in three balanced cycles.

## Decision rules

Two dedicated hosts must pass CPU controls for the comparison jobs to start. For each eligible metric, both directional median ratios between the references must stay at or below 1.05 in all four jobs. A failed control leaves that metric undecided. Workflow success alone cannot establish that the candidate passed.

Require candidate rate at least 0.95, CPU per validated request at most 1.05 and sampled peak working set at most 1.10 of the reference. For completion p50 allow the larger of 5% or 2 ms. For readiness allow the larger of 10% or 50 ms. Apply time allowances per pair before taking the median. Use unrounded values. Each process has too few observations for p95 or p99. Tail measurements stay descriptive.

The broad column gives the original five-pair median ratio for each audio case. Readiness in that study belongs to the entire process. The isolated columns cover four paired medians against both references on both comparison hosts. Ratios divide the candidate by the reference. Differences subtract the reference. All four comparisons must pass to count as within limits. Four misses count as a repeated miss. Split results stay undecided.

## First x64 controls

The [first x64 workflow](https://github.com/nickna/Conduit/actions/runs/47565625898) failed its CPU control. GitHub skipped the comparisons. The independent repeat below used the same harness and candidate with fresh controls. Its decisions exclude the original controls. The verification totals include both dispatches.

| Archive | CPU model | Fixed / copy CPU | Copy / fixed CPU | Failed controls |
| --- | --- | ---: | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47565625898/artifacts/15952184222) | AMD EPYC 9V74 80-Core Processor | 1.054371 | 0.948435 | CPU |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47565625898/artifacts/15952378240) | AMD EPYC 7763 64-Core Processor | 1.000838 | 0.999198 | p50 |

In control 1, the fixed build used 111.54 ms per request in repetition four and the copy used 27.58 ms. That pair had the highest ratio, 4.0441. The two middle ratios were 1.052733 and 1.056009, both above 1.05. All 18 pairs count. In control 2, copy/fixed completion p50 also exceeded the control limit at 1.052986.

## audio-1MiB-c4 on x64 in the repeat

In the [broad archive](https://github.com/nickna/Conduit/actions/runs/47559374798/artifacts/15950709853), this case ran at positions 18 to 22 after 611 to 1,091 requests including its own warmups. In the [isolated workflow](https://github.com/nickna/Conduit/actions/runs/47567058409), each process ran 2 warmups and 20 measured requests with 4 clients. The workflow recorded `failure`.

| Metric | Broad ratio | Isolated ratio | Isolated difference | Worst control | Isolated decision |
| --- | ---: | --- | --- | ---: | --- |
| Rate | 0.9272 | 0.9988 to 1.0530 | -0.0706 to +3.1 requests/s | 1.06107 | Control failed |
| CPU | 0.9277 | 0.7881 to 0.9089 | -7.04 to -2.38 ms/request | 1.18381 | Control failed |
| Peak | 0.9204 | 0.9936 to 1.0017 | -1.72 to +0.457 MiB | 1.00444 | Within |
| p50 | 0.9057 | 0.9478 to 0.9762 | -2.7 to -0.963 ms | 1.13976 | Control failed |
| Ready | n/a | 0.9561 to 0.9649 | -98.8 to -77.8 ms | 1.00595 | Within |

Rate controls exceeded 1.05 in [comparison 2](https://github.com/nickna/Conduit/actions/runs/47567058409/job/145833276928) copy/fixed 1.0611. CPU controls exceeded 1.05 in [comparison 2](https://github.com/nickna/Conduit/actions/runs/47567058409/job/145833276928) fixed/copy 1.1838. p50 controls exceeded 1.05 in [control 2](https://github.com/nickna/Conduit/actions/runs/47567058409/job/145824784738) fixed/copy 1.1398.

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47567058409/artifacts/15954330658) | AMD EPYC 7763 64-Core Processor | 1.02499 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47567058409/artifacts/15954066354) | AMD EPYC 9V74 80-Core Processor | 1.13976 | p50 |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47567058409/artifacts/15954921284) | Intel(R) Xeon(R) 6975P-C | 1.01334 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47567058409/artifacts/15954323660) | AMD EPYC 9V74 80-Core Processor | 1.18381 | Rate, CPU |

## audio-8MiB-c4 on ARM64

In the [broad archive](https://github.com/nickna/Conduit/actions/runs/47559374798/artifacts/15951905844), this case ran at positions 19 to 23 after 632 to 1,112 requests including its own warmups. In the [isolated workflow](https://github.com/nickna/Conduit/actions/runs/47565628372), each process ran 1 warmup and 10 measured requests with 4 clients. The workflow recorded `success`.

| Metric | Broad ratio | Isolated ratio | Isolated difference | Worst control | Isolated decision |
| --- | ---: | --- | --- | ---: | --- |
| Rate | 0.9255 | 1.0626 to 1.1239 | +0.625 to +1.15 requests/s | 1.03905 | Within |
| CPU | 0.8222 | 0.8605 to 0.9028 | -28.6 to -19 ms/request | 1.03970 | Within |
| Peak | 0.9598 | 0.9589 to 0.9900 | -15.7 to -4.09 MiB | 1.01243 | Within |
| p50 | 1.0606 | 0.9295 to 0.9846 | -21.8 to -5.15 ms | 1.06502 | Control failed |
| Ready | n/a | 0.9985 to 1.0033 | -3.94 to +8.71 ms | 1.00504 | Within |

p50 controls exceeded 1.05 in [comparison 1](https://github.com/nickna/Conduit/actions/runs/47565628372/job/145824256973) fixed/copy 1.0650.

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47565628372/artifacts/15952651226) | Neoverse-V3 | 1.02370 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47565628372/artifacts/15951679339) | Neoverse-N2 | 1.02360 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47565628372/artifacts/15954338580) | Neoverse-N2 | 1.06502 | p50 |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47565628372/artifacts/15954792021) | Neoverse-N2 | 1.03970 | None |

## Verification and replay

Replay checked all 10 original ZIP digests, archived source trees, harness bindings, published files, runtime configurations, launch order, measurements, controls and settlement. Across 432 fresh Gateway processes, 6,840 measured requests and 684 warmups settled at 0.00125 USD each. Expected charges, logged cost and ledger debits each totaled 9.40500000 USD. Holds, missing known charges and indeterminate spend were zero.

First-content durations were present for 6,840 of 6,840 measured calls. They remain separate from completion. These host-published results grant no allocation waiver, package approval or production rollout.

Use Python 3.11 or newer with a clean LF checkout of the [qualification harness](https://github.com/nickna/Conduit/commit/e4de2cdfb8252bc89d90410aa44f25088d0a4c95). Save the [index](dotnet11-filtered-audio.json) and one or more original ZIPs in the working directory. The command reproduces the isolated block decisions.

~~~sh
python scripts/qualification/replay_stream.py --index dotnet11-filtered-audio.json PATH_TO_ZIP
~~~
