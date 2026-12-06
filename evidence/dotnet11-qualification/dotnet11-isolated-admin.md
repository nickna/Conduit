# Admin with a private read pool

All 16 decisions met the agreed limits on the measured hosts. Keep Server
GC with its default heap policy and keep dynamic PGO off by default in
managed Release Admin. Check first launches and peak memory on the actual
deployment. Individual launches can exceed a limit even when paired medians
pass. The [earlier short comparisons](dotnet11-pooled-admin.md) crossed the
ARM64 memory limit in two of eight comparisons.

The [candidate](https://github.com/nickna/Conduit/commit/4f333a6d6886411af1243c46863d04d9b4b26c32)
isolates the read pool from unrelated registrations. Each host measures two
identical copies of the corrected .NET 10 reference. Each comparison host
also measures the .NET 11 candidate. Both directions between the copies
must be at most 1.05 for that metric on all four hosts. Apply the
[agreed limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929)
against both copies on both comparison hosts. Use the absolute time
allowances where applicable.

Each throughput block runs 18 launches per arm in three balanced cycles.
Readiness, sampled peak, CPU and completion come from those runs. Allocation
uses a separate calibrated six-launch block. Each process handles a first
read, then 5,000 warmups and 20,000 measured authenticated reads with eight
clients. Normalize server costs across all 25,000 calls in the window.
Verify that request logs, ledger and group balances remain unchanged.
These results cover the tested setting read. Measure other routes and
long-lived replicas in staging.

## [Arm64 · Extended · throughput](https://github.com/nickna/Conduit/actions/runs/47598507773)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47598507773/artifacts/15967074021) (Neoverse-N2), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47598507773/artifacts/15967665758) (Neoverse-N2), [control 1](https://github.com/nickna/Conduit/actions/runs/47598507773/artifacts/15967155337) (Neoverse-N2), [control 2](https://github.com/nickna/Conduit/actions/runs/47598507773/artifacts/15966785835) (Neoverse-N2).

| Metric | Worst copy ratio | Candidate ratios | Misses of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Validated rate | 1.00994 | 1.18978–1.22246 | 0 | Within |
| CPU per read | 1.01679 | 0.62963–0.64753 | 0 | Within |
| Sampled peak | 1.00453 | 1.08929–1.09358 | 0 | Within |
| Readiness | 1.00470 | 1.03488–1.03919 | 0 | Within |
| Completion p50 | 1.01104 | 0.82904–0.84812 | 0 | Within |
| Completion p95 | 1.01511 | 0.77118–0.80290 | 0 | Within |
| Completion p99 | 1.01705 | 0.75452–0.78718 | 0 | Within |

## [X64 · Extended · throughput](https://github.com/nickna/Conduit/actions/runs/47598507773)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47598507773/artifacts/15967546127) (Intel(R) Xeon(R) 6975P-C), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47598507773/artifacts/15967626456) (AMD EPYC 9V74 80-Core Processor), [control 1](https://github.com/nickna/Conduit/actions/runs/47598507773/artifacts/15966965195) (AMD EPYC 9V74 80-Core Processor), [control 2](https://github.com/nickna/Conduit/actions/runs/47598507773/artifacts/15966471443) (AMD EPYC 7763 64-Core Processor).

| Metric | Worst copy ratio | Candidate ratios | Misses of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Validated rate | 1.02581 | 1.32046–1.46930 | 0 | Within |
| CPU per read | 1.01783 | 0.56421–0.58376 | 0 | Within |
| Sampled peak | 1.00378 | 1.07381–1.09164 | 0 | Within |
| Readiness | 1.00319 | 0.99889–1.04439 | 0 | Within |
| Completion p50 | 1.02093 | 0.66970–0.75392 | 0 | Within |
| Completion p95 | 1.02175 | 0.70821–0.76477 | 0 | Within |
| Completion p99 | 1.01482 | 0.75002–0.77799 | 0 | Within |

## [Arm64 · Extended · precise](https://github.com/nickna/Conduit/actions/runs/47598510055)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47598510055/artifacts/15967475403) (Neoverse-N2), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47598510055/artifacts/15966970987) (Neoverse-V3), [control 1](https://github.com/nickna/Conduit/actions/runs/47598510055/artifacts/15966224372) (Neoverse-N2), [control 2](https://github.com/nickna/Conduit/actions/runs/47598510055/artifacts/15966780068) (Neoverse-N2).

| Metric | Worst copy ratio | Candidate ratios | Misses of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Allocated bytes per read | 1.00206 | 0.37905–0.38424 | 0 | Within |

## [X64 · Extended · precise](https://github.com/nickna/Conduit/actions/runs/47598510055)

[comparison 1](https://github.com/nickna/Conduit/actions/runs/47598510055/artifacts/15967270646) (Intel(R) Xeon(R) 6975P-C), [comparison 2](https://github.com/nickna/Conduit/actions/runs/47598510055/artifacts/15967335344) (Intel(R) Xeon(R) 6975P-C), [control 1](https://github.com/nickna/Conduit/actions/runs/47598510055/artifacts/15965998818) (Intel(R) Xeon(R) 6975P-C), [control 2](https://github.com/nickna/Conduit/actions/runs/47598510055/artifacts/15966470967) (AMD EPYC 9V74 80-Core Processor).

| Metric | Worst copy ratio | Candidate ratios | Misses of four | Decision |
| --- | ---: | ---: | ---: | --- |
| Allocated bytes per read | 1.00081 | 0.37936–0.38004 | 0 | Within |

## First launch and memory

Each cell gives readiness in ms on the first launch, median readiness on the remaining launches and the median sampled peak across all launches in MiB. All processes start fresh. Host state can carry over. Keep these observations separate from the paired decisions above.

| Target and comparison | CPU | Original | Copy | Candidate |
| --- | --- | ---: | ---: | ---: |
| Arm64 Extended 1 | Neoverse-N2 | 3402 / 2638 / 258.7 | 2627 / 2649 / 258.6 | 4112 / 2823 / 282.6 |
| Arm64 Extended 2 | Neoverse-N2 | 3183 / 2517 / 257.9 | 2519 / 2518 / 258.3 | 4306 / 2603 / 282.9 |
| X64 Extended 1 | Intel(R) Xeon(R) 6975P-C | 2477 / 1858 / 250.3 | 1864 / 1858 / 249.9 | 2351 / 1856 / 269.7 |
| X64 Extended 2 | AMD EPYC 9V74 80-Core Processor | 4016 / 2293 / 249.3 | 2202 / 2205 / 250.8 | 4057 / 2313 / 271.5 |

The [index](dotnet11-isolated-admin.json) records per-block observations, copy checks, ZIP digests, bound publication hashes and the runtime configuration hashes we verified inside each archive. Replay each collection using the [Admin procedure](../../scripts/qualification/AdminCache/README.txt). Keep the earlier [pooled result](dotnet11-pooled-admin.md) and the [release decision](managed-release.md) with these trials.
