# x64 short burst memory follow-up

Both follow-up comparison jobs used the same Xeon 6975P-C model as the original miss. All four paired peak medians were within the 10% allowance, with increases of 8.16% to 9.52% (25.61 to 30.06 MiB). This leaves little margin. Individual rounds exceeded the allowance in every comparison. The extra memory was already partly visible after warmup, with median starting differences of 18.63 to 22.25 MiB. All required controls and other limits passed. Keep the original mixed result alongside this repeat.

In the [original six-round study](dotnet11-integrated-streaming.md), one Xeon 6975P-C peak comparison reached 1.11550 against a limit of 1.10. Its other reference gave 1.09489. Both EPYC 7763 comparisons passed. The separate sustained runs used 320 warmups and a longer window, so their peaks cannot resolve the short-window result.

The [follow-up](https://github.com/nickna/Conduit/actions/runs/47585351861) selected 18 paired rounds per host before collection. It retains the original short workload and limits. The [candidate and harness](https://github.com/nickna/Conduit/commit/e6ea6b85f91e3014be5531b93d0f01e8b544fdab) differ from the [original revision](https://github.com/nickna/Conduit/compare/d5a5852bea5ca3b6428d71ad0c912c580ca655f1...e6ea6b85f91e3014be5531b93d0f01e8b544fdab) only in the Admin project. The Gateway source and streaming harness are unchanged. Only the .NET 11.0.0 Gateway sets `System.Runtime.TieredPGO=false` among published runtime configurations in these jobs.

Each native Linux x64 job starts a new Gateway per arm per round. Four concurrent clients send eight warmups and then 16 measured streams, each with 10,000 chunks and no provider pacing. Each six-round cycle balances launch order. Two standalone control jobs compare identical copies of [corrected .NET 10.0.15](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097). Each comparison job includes both copies. Evaluate every job separately. No observations are pooled with the earlier study.

## Peak working set

The [observer](../../scripts/qualification/ObserverV2/StartupHook.cs) records the largest working set at the two boundaries and during periodic sampling at a requested 100 ms interval. Shorter spikes can be missed. All memory values are MiB. The two peak columns give separate arm medians. Differences and ratios are medians of within-round comparisons. Growth is peak minus start for each measured window, after warmup. The decision uses the median ratio. The count of individual ratios above 1.10 describes variation.

| Job | CPU model | Reference | Reference peak | Candidate peak | Start difference | Peak difference | Growth difference | Peak ratio | Above 1.10 |
| --- | --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| [15962057817](https://github.com/nickna/Conduit/actions/runs/47585351861/artifacts/15962057817) | Intel(R) Xeon(R) 6975P-C | fixed | 314.44 | 340.26 | +18.63 | +29.04 | +6.26 | 1.091708 | 8/18 |
| [15962057817](https://github.com/nickna/Conduit/actions/runs/47585351861/artifacts/15962057817) | Intel(R) Xeon(R) 6975P-C | copy | 315.06 | 340.26 | +19.68 | +30.06 | +7.02 | 1.095226 | 8/18 |
| [15962397588](https://github.com/nickna/Conduit/actions/runs/47585351861/artifacts/15962397588) | Intel(R) Xeon(R) 6975P-C | fixed | 314.72 | 340.16 | +19.67 | +25.61 | +5.49 | 1.081596 | 3/18 |
| [15962397588](https://github.com/nickna/Conduit/actions/runs/47585351861/artifacts/15962397588) | Intel(R) Xeon(R) 6975P-C | copy | 314.26 | 340.16 | +22.25 | +28.44 | +6.41 | 1.090135 | 6/18 |

## All limits

Each row spans both reference comparisons on both candidate hosts. The largest control covers both directions in all jobs. Every required metric has a control limit of 1.05. For completion and readiness, use the larger of the proportional or absolute allowance for each round before taking medians. First content is descriptive and has no control limit. It measures from client request start to first content read. Sort validated times within a process and take rank eight of 16. The two runtime columns span host and arm medians.

| Metric | .NET 10 | .NET 11 | Candidate ratio | Limit | Largest control | Outcome |
| --- | ---: | ---: | ---: | --- | ---: | --- |
| CPU ms per stream | 461.61–474.80 | 165.57–166.84 | 0.3518–0.3609 | ≤ 1.05 | 1.024974 | within |
| Validated streams/s | 5.64–5.71 | 9.28–9.51 | 1.6411–1.6838 | ≥ 0.95 | 1.018487 | within |
| Completion p50 ms | 666.40–688.78 | 386.42–400.79 | 0.5580–0.5933 | +5% or 2 ms | 1.029952 | within |
| Readiness ms | 1926.00–1939.60 | 1952.37–1964.77 | 0.9983–1.0138 | +10% or 50 ms | 1.008650 | within |
| Peak MiB | 314.26–315.06 | 340.16–340.26 | 1.0816–1.0952 | ≤ 1.10 | 1.003190 | within |
| First content p50 ms | 45.10–50.70 | 47.70–50.01 | 0.9212–1.1027 | — | 1.061607 | descriptive |

## Job controls

The columns show the larger of the two paired medians for the identical copies. The archive links identify the processors used in each job.

| Job | Role | CPU model | CPU | Rate | Completion | Readiness | Peak |
| --- | --- | --- | ---: | ---: | ---: | ---: | ---: |
| [15960928493](https://github.com/nickna/Conduit/actions/runs/47585351861/artifacts/15960928493) | control | AMD EPYC 7763 64-Core Processor | 1.012706 | 1.018487 | 1.006568 | 1.008650 | 1.003190 |
| [15961360891](https://github.com/nickna/Conduit/actions/runs/47585351861/artifacts/15961360891) | control | Intel(R) Xeon(R) Platinum 8370C CPU @ 2.80GHz | 1.000329 | 1.001500 | 1.029952 | 1.001252 | 1.000653 |
| [15962057817](https://github.com/nickna/Conduit/actions/runs/47585351861/artifacts/15962057817) | comparison | Intel(R) Xeon(R) 6975P-C | 1.006469 | 1.002610 | 1.001285 | 1.004405 | 1.002909 |
| [15962397588](https://github.com/nickna/Conduit/actions/runs/47585351861/artifacts/15962397588) | comparison | Intel(R) Xeon(R) 6975P-C | 1.024974 | 1.005706 | 1.015376 | 1.002228 | 1.001849 |

## Verification

All 2,880 measured requests validated. Including 1,440 warmups, logged cost and drained ledger debit each matched USD 0.32400000. No held balance, indeterminate cost or missing known provider charge remained.

The [index](dotnet11-integrated-burst.json) retains all paired decisions, peak observations, launch order, host identities and archive digests. Replay each original ZIP with LF catalogs and the [offline verifier](https://github.com/nickna/Conduit/blob/e6ea6b85f91e3014be5531b93d0f01e8b544fdab/scripts/qualification/replay_stream.py).

```sh
python3 scripts/qualification/replay_stream.py --index evidence/dotnet11-qualification/dotnet11-integrated-burst.json ORIGINAL.zip
```
