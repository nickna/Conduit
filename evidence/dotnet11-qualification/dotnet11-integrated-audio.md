# Four-client 1 MiB audio on ARM64 after batch integration

The isolated trial passed four of five checks. Throughput rose 1.6% to 12.8% against the .NET 10 references on Neoverse-N2 and Neoverse-V3. CPU, sampled peak and readiness also stayed within limits. Completion p50 fell in all four comparisons, but the two references disagreed by 6.51% on the Neoverse-V3 host. That leaves p50 undecided under the 5% control limit.

The [broad matrix](dotnet11-integrated-matrix.md) and the [isolated workflow](https://github.com/nickna/Conduit/actions/runs/47579033750) use the same [candidate and harness](https://github.com/nickna/Conduit/commit/d5a5852bea5ca3b6428d71ad0c912c580ca655f1). The [broad archive](https://github.com/nickna/Conduit/actions/runs/47572104692/artifacts/15957255303) recorded a 6.15% rate loss and a 3.84 ms increase in completion p50. Its five pairs ran on one host without a byte-identical copy control. The original results stay separate from this follow-up.

Both studies use the same catalog entry and matching request markers for the same repetition number. Each Gateway handles two warmups followed by 20 measured uploads at concurrency four. In the broad study this case ran at positions 18 to 22 after 611 to 1,091 requests including those two warmups. The isolated study starts a fresh Gateway and runs only this case. Process history and host differences can both affect the result.

Each native Linux host runs the [corrected .NET 10 reference](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) and its byte-identical copy. Both use SDK 10.0.404 and runtime 10.0.15. Comparison hosts also run the candidate with SDK 11.0.100 and runtime 11.0.0. Only the candidate Gateway sets `System.Runtime.TieredPGO=false`. Each build starts 18 fresh processes per host in three balanced cycles.

## Decision rules

Two dedicated hosts must pass CPU controls for the comparison jobs to start. For each eligible metric, both directional median ratios between the references must stay at or below 1.05 in all four jobs. A failed control leaves that metric undecided. Workflow success alone cannot establish that the candidate passed.

Require candidate rate at least 0.95, CPU per validated request at most 1.05 and sampled peak working set at most 1.10 of the reference. For completion p50 allow the larger of 5% or 2 ms. For readiness allow the larger of 10% or 50 ms. Apply time allowances per pair before taking the median. Use unrounded values. Each process has too few observations for p95 or p99. Tail measurements stay descriptive.

The broad column gives the original five-pair median ratio. Readiness in that study belongs to the entire process. The isolated columns cover four paired medians against both references on both comparison hosts. Ratios divide the candidate by the reference. Differences subtract the reference. All four comparisons must pass to count as within limits. Four misses count as a repeated miss. Split results stay undecided.

## Isolated results

The workflow recorded `success`.

| Metric | Broad ratio | Isolated ratio | Isolated difference | Worst control | Isolated decision |
| --- | ---: | --- | --- | ---: | --- |
| Rate | 0.9385 | 1.0160 to 1.1278 | +1.5 to +4.79 requests/s | 1.02669 | Within |
| CPU | 0.9633 | 0.8457 to 0.9470 | -8.38 to -1.06 ms/request | 1.02051 | Within |
| Peak | 1.0269 | 1.0131 to 1.0173 | +3.67 to +4.79 MiB | 1.00271 | Within |
| p50 | 1.1073 | 0.9018 to 0.9928 | -6.62 to -0.216 ms | 1.06507 | Control failed |
| Ready | n/a | 1.0211 to 1.0426 | +31.4 to +116 ms | 1.00296 | Within |

p50 controls exceeded 1.05 in [comparison 2](https://github.com/nickna/Conduit/actions/runs/47579033750/job/145866965339) fixed/copy 1.0651.

| Archive | CPU model | Worst control across eligible metrics | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47579033750/artifacts/15958202567) | Neoverse-N2 | 1.02159 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47579033750/artifacts/15958276531) | Neoverse-V3 | 1.04492 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47579033750/artifacts/15959754123) | Neoverse-N2 | 1.03717 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47579033750/artifacts/15959221701) | Neoverse-V3 | 1.06507 | p50 |

Rate depends on the elapsed time for the full group of 20 uploads. Completion p50 uses the tenth shortest individual duration. The next table reports the median elapsed time per build and the range of paired median differences against both references. All times are in milliseconds.

| Host | Fixed | Copy | Candidate | Paired difference |
| --- | ---: | ---: | ---: | --- |
| 1 | 521.41 | 517.75 | 458.66 | -60.1 to -55.9 |
| 2 | 229.62 | 226.06 | 226.49 | -6.66 to -3.34 |

See the [other integrated short workloads](dotnet11-integrated-short.md) for x64 audio and ARM64 8 MiB uploads.

## Verification and replay

Replay checked all 4 original ZIP digests, archived source trees, harness bindings, published files, runtime configurations, launch order, measurements, controls and settlement. Across 180 fresh Gateway processes, 3,600 measured requests and 360 warmups settled at 0.00125 USD each. Expected charges, logged cost and ledger debits each totaled 4.95000000 USD. Holds, missing known charges and indeterminate spend were zero.

First-content durations were present for 3,600 of 3,600 measured calls. They remain separate from completion. These host-published results grant no allocation waiver, package approval or production rollout.

Use Python 3.11 or newer with a clean LF checkout of the [qualification harness](https://github.com/nickna/Conduit/commit/d5a5852bea5ca3b6428d71ad0c912c580ca655f1). Save the [index](dotnet11-integrated-audio.json) and one or more original ZIPs in the working directory. The command reproduces the isolated block decisions.

~~~sh
python scripts/qualification/replay_stream.py --index dotnet11-integrated-audio.json PATH_TO_ZIP
~~~
