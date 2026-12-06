# Streaming with the scrape fix and dynamic PGO disabled

With the scrape filter and dynamic PGO disabled, 15 of 18 primary combinations met their limits with valid controls in these six-pair collections. Every measured candidate comparison met its numerical budget. Identical .NET 10 copies failed the primary CPU control on ARM64 sustained bursts and x64 standard64 transfers, so the workflow skipped candidate measurements for both.

On x64, a sustained burst comparison measured a CPU control ratio of 1.050047. That exceeds 1.05 before rounding. The same job failed its completion p50 control. The x64 enhanced64 transfer met its primary peak memory limit but failed a secondary CPU control. The [longer comparisons](dotnet11-filtered-extended.md) cover the unresolved workloads separately. This report grants no exception.

* On x64 the two-reader workload used 44–45% less CPU than corrected .NET 10. The earlier default-tiering trial had one miss on this workload. On ARM64 the reduction was 38–39%.
* On both targets the candidate used about 24–25% fewer managed bytes per paced stream and 29% fewer per short burst stream. Short burst throughput increased by 52–61% on x64 and 33–38% on ARM64.
* First content varied even where completion improved. On x64 the short burst time to first content ranged from 0.88 to 1.18 times the reference, with a similar spread between identical copies. No qualification limit applies to this descriptive measure.

[Managed Gateway a56a48b47](https://github.com/nickna/Conduit/commit/a56a48b4791345b059dd6b633bcd3e1fdd3738c0) uses the shared [scrape exclusion](dotnet11-scrape-local.md). Every candidate Gateway runtime configuration in these jobs sets `System.Runtime.TieredPGO=false`. No other published configuration in the jobs sets this switch. The [only source difference](https://github.com/nickna/Conduit/compare/a56a48b4791345b059dd6b633bcd3e1fdd3738c0...e6f0ba205750b620195840225b13a104eae9316a) from the [earlier trial](dotnet11-scrape-streaming.md) is the Release Gateway tiering setting. All jobs use the earlier trial’s [harness](https://github.com/nickna/Conduit/tree/e6f0ba205750b620195840225b13a104eae9316a/scripts/qualification).

Both trials compare .NET 11.0.0 with [corrected .NET 10.0.15](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) on native Linux. The table compares each candidate to its own reference. Different hosts limit attribution to the tiering setting. A dash means there was no matching comparison. See the earlier report for control failures and separate follow-ups.

The [changes from this candidate to 8bb7f0552](https://github.com/nickna/Conduit/compare/a56a48b4791345b059dd6b633bcd3e1fdd3738c0...8bb7f055257d940a31f9cc6930446a97909e3b7e) are confined to the managed qualification scripts and probe. Both revisions have the same product source. These measurements exercise the published managed Release Gateway on synthetic traffic. Runtime settings refer to published files. The review does not probe all possible environment overrides.

## Primary results

The four-client short runs send eight warmups followed by 12 paced streams of 1,000 chunks or 16 bursts of 10,000 chunks. The sustained burst uses 320 warmups and 96 measured streams. The slow readers use two clients (1 warmup, 10 measured) or eight (16 warmups, 80 measured). The standard64 and enhanced64 cases each transfer one 10,000-chunk stream without warmup, requesting a 64 KiB receive buffer. Linux reported 128 KiB. The [index](dotnet11-filtered-streaming.json) retains each full workload definition.

Each complete row contains two independent control jobs and two comparison jobs. Each comparison runs all six launch orders and measures the candidate against both identical copies of .NET 10. The range covers those four paired medians. The largest control includes both directions in all four jobs. CPU and managed bytes allow 1.05. Sampled peak working set allows 1.10. The workload links open the runs.

| Workload | Target | Metric | Earlier | Current | Earlier control | Current control | Current result |
| --- | --- | --- | ---: | ---: | ---: | ---: | --- |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47559662024) | Arm64 | CPU | 0.7502–0.8056 | 0.6631–0.6900 | 1.02614 | 1.02964 | within |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47559662024) | X64 | CPU | 0.4412–0.7235 | 0.3652–0.5155 | 1.03881 | 1.03200 | within |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47559666709) | Arm64 | bytes | 0.7074–0.7115 | 0.7065–0.7068 | 1.00062 | 1.00138 | within |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47559666709) | X64 | bytes | 0.7096–0.7102 | 0.7064–0.7110 | 1.00038 | 1.00014 | within |
| [burstWarm](https://github.com/nickna/Conduit/actions/runs/47559659731) | Arm64 | CPU | — | — | 1.09700 | 1.08979 | failed control |
| [burstWarm](https://github.com/nickna/Conduit/actions/runs/47559659731) | X64 | CPU | 0.7188–0.8461 | 0.6690–0.7106 | 1.01895 | 1.05005 | failed control |
| [enhanced64](https://github.com/nickna/Conduit/actions/runs/47559674193) | Arm64 | peak | 1.0173–1.0836 | 0.9691–1.0318 | 1.02057 | 1.00187 | within |
| [enhanced64](https://github.com/nickna/Conduit/actions/runs/47559674193) | X64 | peak | 1.0433–1.0575 | 1.0317–1.0441 | 1.02069 | 1.00424 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47559385371) | Arm64 | CPU | 0.8226–0.8681 | 0.5560–0.7227 | 1.03126 | 1.01534 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47559385371) | X64 | CPU | 0.7890–0.8605 | 0.4239–0.5204 | 1.04519 | 1.01753 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47559664452) | Arm64 | bytes | 0.7573–0.7585 | 0.7547–0.7577 | 1.00200 | 1.00157 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47559664452) | X64 | bytes | 0.7544–0.7562 | 0.7529–0.7580 | 1.00304 | 1.00319 | within |
| [slowPair](https://github.com/nickna/Conduit/actions/runs/47559382905) | Arm64 | CPU | 0.9973–1.0113 | 0.6060–0.6236 | 1.02475 | 1.01773 | within |
| [slowPair](https://github.com/nickna/Conduit/actions/runs/47559382905) | X64 | CPU | 1.0175–1.0705 | 0.5493–0.5645 | 1.03183 | 1.02114 | within |
| [slowReader](https://github.com/nickna/Conduit/actions/runs/47559669095) | Arm64 | CPU | 0.9295–0.9739 | 0.5758–0.5818 | 1.03388 | 1.01133 | within |
| [slowReader](https://github.com/nickna/Conduit/actions/runs/47559669095) | X64 | CPU | 0.9796–0.9947 | 0.5079–0.5668 | 1.02457 | 1.03533 | within |
| [standard64](https://github.com/nickna/Conduit/actions/runs/47559671662) | Arm64 | CPU | 1.0080–1.0462 | 0.7457–0.7783 | 1.03164 | 1.03580 | within |
| [standard64](https://github.com/nickna/Conduit/actions/runs/47559671662) | X64 | CPU | 0.9377–1.0553 | — | 1.09307 | 1.06480 | failed control |

## Other limits

The [agreed limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929) require validated rate of at least 0.95. Completion p50 allows the larger of 5% or 2 ms. Readiness allows the larger of 10% or 50 ms. Apply the absolute allowances per pair before taking medians. A control above 1.05 leaves that metric unresolved throughout its set. The ranges below include such observations. Only the dedicated instrumented jobs qualify managed bytes.

| Workload | Target | CPU | Rate | Completion p50 | Readiness | Peak |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| burst10000 | Arm64 | 0.6631–0.6900 | 1.3341–1.3820 | 0.7084–0.7268 | 0.9958–1.0030 | 0.9897–0.9992 |
| burst10000 | X64 | 0.3652–0.5155 | 1.5188–1.6127 | 0.5821–0.6781 | 0.9526–1.0015 | 0.9999–1.0482 |
| burstWarm | Arm64 | — | — | — | — | — |
| burstWarm | X64 | 0.6690–0.7106 | 1.2121–1.2900 | 0.7800–0.8155 | 0.9524–0.9707 | 0.9752–0.9941 |
| enhanced64 | Arm64 | 0.6397–0.6624 | 0.9985–1.0057 | 0.9943–1.0015 | 0.9641–1.0001 | 0.9691–1.0318 |
| enhanced64 | X64 | 0.5649–0.6440 | 0.9647–1.0097 | 0.9903–1.0366 | 0.9519–0.9774 | 1.0317–1.0441 |
| paced1000 | Arm64 | 0.5560–0.7227 | 0.9929–1.0006 | 0.9980–1.0080 | 0.9390–0.9906 | 0.9700–0.9933 |
| paced1000 | X64 | 0.4239–0.5204 | 0.9852–1.0034 | 0.9987–1.0175 | 0.9521–0.9763 | 0.9441–0.9765 |
| slowPair | Arm64 | 0.6060–0.6236 | 0.9982–1.0007 | 0.9960–1.0007 | 0.9693–0.9992 | 0.9486–0.9790 |
| slowPair | X64 | 0.5493–0.5645 | 0.9985–1.0220 | 0.9747–1.0016 | 0.9485–0.9716 | 0.9158–0.9559 |
| slowReader | Arm64 | 0.5758–0.5818 | 0.9965–0.9980 | 0.9985–1.0055 | 0.9842–0.9996 | 0.9116–0.9289 |
| slowReader | X64 | 0.5079–0.5668 | 0.9928–1.0042 | 0.9975–1.0099 | 0.9486–0.9653 | 0.9104–0.9454 |
| standard64 | Arm64 | 0.7457–0.7783 | 0.9997–1.0032 | 0.9968–1.0002 | 0.9896–1.0026 | 0.9861–0.9971 |
| standard64 | X64 | — | — | — | — | — |

### Time to first content on 10,000-chunk streams

These observations are descriptive. The local client measures from request start to first content read. For each process, sort the validated elapsed times and take rank ceil(count / 2). Each time range covers host and arm medians of six process p50s in comparison jobs. Compute ratios within launch rounds before taking their median. The largest control covers both directions in every available job. Keep the instrumented bytes jobs separate.

| Workload | Target | .NET 10 ms | .NET 11 ms | Candidate ratio | Largest control |
| --- | --- | ---: | ---: | ---: | ---: |
| burst10000 | Arm64 | 48.09–57.48 | 44.00–47.50 | 0.7502–1.0354 | 1.12466 |
| burst10000 | X64 | 45.79–64.15 | 55.32–56.26 | 0.8810–1.1750 | 1.18245 |
| burst10000 bytes | Arm64 | 48.26–58.16 | 39.74–45.04 | 0.7650–0.8399 | 1.22221 |
| burst10000 bytes | X64 | 50.44–56.36 | 52.16–58.09 | 0.9789–1.0529 | 1.14644 |
| burstWarm | Arm64 | — | — | — | 1.05589 |
| burstWarm | X64 | 36.99–45.39 | 38.55–41.57 | 0.8953–0.9572 | 1.09535 |
| enhanced64 | Arm64 | 935.56–994.66 | 863.47–874.58 | 0.8929–0.9273 | 1.02062 |
| enhanced64 | X64 | 613.93–644.92 | 575.13–595.72 | 0.8891–0.9402 | 1.01525 |
| standard64 | Arm64 | 890.52–1016.52 | 820.70–902.31 | 0.9196–0.9304 | 1.01292 |
| standard64 | X64 | — | — | — | 1.04353 |

### Exceptions

Fixed and copy are the identical references. Each failed control shows the spread across all six observations. The index retains launch order, values, dispersion and every individual decision.

| Workload | Target | ZIP | Metric | Pair | Median | Control range |
| --- | --- | --- | --- | --- | ---: | ---: |
| burstWarm | X64 | [15952423083](https://github.com/nickna/Conduit/actions/runs/47559659731/artifacts/15952423083) | cpu | copy/fixed | 1.050047 | 0.9281–1.0781 |
| burstWarm | X64 | [15952423083](https://github.com/nickna/Conduit/actions/runs/47559659731/artifacts/15952423083) | p50 | copy/fixed | 1.052823 | 0.8794–1.1895 |
| burstWarm | Arm64 | [15950822275](https://github.com/nickna/Conduit/actions/runs/47559659731/artifacts/15950822275) | cpu | copy/fixed | 1.089792 | 0.8226–1.2653 |
| burstWarm | Arm64 | [15950822275](https://github.com/nickna/Conduit/actions/runs/47559659731/artifacts/15950822275) | rate | fixed/copy | 1.077764 | 0.8878–1.2064 |
| burstWarm | Arm64 | [15950822275](https://github.com/nickna/Conduit/actions/runs/47559659731/artifacts/15950822275) | p50 | copy/fixed | 1.104688 | 0.9064–1.1802 |
| enhanced64 | X64 | [15952895938](https://github.com/nickna/Conduit/actions/runs/47559674193/artifacts/15952895938) | cpu | fixed/copy | 1.072448 | 0.9353–1.1184 |
| standard64 | X64 | [15950739480](https://github.com/nickna/Conduit/actions/runs/47559671662/artifacts/15950739480) | cpu | fixed/copy | 1.064802 | 1.0068–1.1762 |

The table below keeps all six observations for each failed control, in run order. A is fixed, B is copy and C is the candidate. The order split groups three pairs each by which reference launched first. MAD is the median absolute deviation of the six ratios. These small groups describe variation and cannot establish a cause.

| ZIP and metric | Launch order | Ratios in that order | MAD | Median A first | Median B first |
| --- | --- | --- | ---: | ---: | ---: |
| 15952423083 cpu | ABC CBA BCA ACB CAB BAC | 1.0536, 1.0527, 1.0781, 1.0474, 0.9281, 1.0110 | 0.0158 | 1.0474 | 1.0527 |
| 15952423083 p50 | ABC CBA BCA ACB CAB BAC | 1.0672, 1.1895, 1.0726, 1.0053, 0.8794, 1.0385 | 0.0336 | 1.0053 | 1.0726 |
| 15950822275 cpu | AB BA AB BA AB BA | 1.0531, 1.2144, 1.1264, 0.9803, 0.8226, 1.2653 | 0.1171 | 1.0531 | 1.2144 |
| 15950822275 rate | AB BA AB BA AB BA | 1.0625, 1.1306, 1.0931, 1.0072, 0.8878, 1.2064 | 0.0617 | 1.0625 | 1.1306 |
| 15950822275 p50 | AB BA AB BA AB BA | 1.0734, 1.1445, 1.1360, 1.0100, 0.9064, 1.1802 | 0.0577 | 1.0734 | 1.1445 |
| 15952895938 cpu | ABC CBA BCA ACB CAB BAC | 1.0473, 0.9353, 1.1184, 1.0355, 1.1059, 1.0976 | 0.0352 | 1.0473 | 1.0976 |
| 15950739480 cpu | AB BA AB BA AB BA | 1.0068, 1.0518, 1.1762, 1.0128, 1.1306, 1.0778 | 0.0550 | 1.1306 | 1.0518 |

### Skipped comparisons

* [Arm64 burstWarm](https://github.com/nickna/Conduit/actions/runs/47559659731/job/145811074788) had no comparison jobs after a control job failed. Only the available controls contribute observations. No candidate result can be inferred.
* [X64 standard64](https://github.com/nickna/Conduit/actions/runs/47559671662/job/145812716563) had no comparison jobs after a control job failed. Only the available controls contribute observations. No candidate result can be inferred.

## Verification

Across 68 measured jobs, all 25,788 measured requests validated. Including 32,760 warmups across all arms, the drained ledger debit and logged cost each matched 4.39110000 at 0.000075 per request. No held balance, indeterminate cost or missing known provider charge remained. Allocation checks use the [pinned calibration and heap correction](../../scripts/qualification/Allocation/README.md), which depends on unsupported runtime internals.

The [replay index](dotnet11-filtered-streaming.json) links every original ZIP and binds its digest, source, harness, host, financials and per-metric result. Use LF catalogs and the [offline verifier](https://github.com/nickna/Conduit/blob/e6f0ba205750b620195840225b13a104eae9316a/scripts/qualification/replay_stream.py) with each completed archive. The command reproduces recorded decisions, including failures.

```sh
python3 scripts/qualification/replay_stream.py --index evidence/dotnet11-qualification/dotnet11-filtered-streaming.json ORIGINAL.zip
```
