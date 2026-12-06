# Two slow readers exceed the CPU limit on both native Linux targets

[Run 47518936412](https://github.com/nickna/Conduit/actions/runs/47518936412) reproduced the CPU increase in fresh Gateway processes. All four comparisons per target exceeded the [5% limit](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929). **x64 used 13.21–17.12% more CPU** on two Xeon hosts. **ARM64 used 9.06–14.94% more** across N2 and V3. Both targets remain on hold pending a fix or an explicit owner decision.

The [isolated workload](https://github.com/nickna/Conduit/blob/9f388a6d56dc6197f6ad56c1906728e5d18f41a4/scripts/qualification/slowPair.json) matches [`standard-slow`](https://github.com/nickna/Conduit/blob/9f388a6d56dc6197f6ad56c1906728e5d18f41a4/scripts/qualification/phase0-catalog.json#L149-L160) exactly. Each process served one warmup and ten measured streams at concurrency two. Readers paused 2 ms per 256-byte read. CPU covers the whole Gateway during the measured client window, including background work.

A is [Responses-corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097), B its byte-identical copy and C [the .NET 11 candidate](https://github.com/nickna/Conduit/commit/bd5ae502ac47358e69bb68513de308d18553b084). Each ratio and CPU difference per validated stream is a separate paired median across all six launch orders.

| Comparison receipt | C versus A | C versus B |
| --- | ---: | ---: |
| [x64 Xeon 6975P-C, 1](https://github.com/nickna/Conduit/actions/runs/47518936412/artifacts/15932429885) | 1.13210× (+64.23 ms) | 1.17115× (+81.51 ms) |
| [x64 Xeon 6975P-C, 2](https://github.com/nickna/Conduit/actions/runs/47518936412/artifacts/15933475625) | 1.14881× (+71.27 ms) | 1.14115× (+66.85 ms) |
| [ARM64 Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47518936412/artifacts/15933755680) | 1.09058× (+51.72 ms) | 1.09062× (+52.11 ms) |
| [ARM64 Neoverse-V3](https://github.com/nickna/Conduit/actions/runs/47518936412/artifacts/15933605080) | 1.14944× (+48.96 ms) | 1.14737× (+49.05 ms) |

Both A/B directions passed in the comparisons and dedicated controls. Across all blocks the largest identical-copy CPU ratio was 1.04171× on x64 ([control 1](https://github.com/nickna/Conduit/actions/runs/47518936412/artifacts/15932880250), [2](https://github.com/nickna/Conduit/actions/runs/47518936412/artifacts/15932288607)) and 1.01019× on ARM64 ([control 1](https://github.com/nickna/Conduit/actions/runs/47518936412/artifacts/15932711029), [2](https://github.com/nickna/Conduit/actions/runs/47518936412/artifacts/15932049017)).

Throughput, completion p50, readiness and sampled peak working set met their limits with valid controls. First content is descriptive. Tail latency and managed allocations remain unqualified here.

Replay verified all eight ZIP digests, published files, client validation records and spend reconciliation. Independent calculations from process CPU snapshots reproduced the ratios. All 1,200 measured calls and 120 warmups settled. Expected spend, logged cost and ledger debits totaled $0.09900000 across isolated fixtures, with zero holds or indeterminate spend.

## Mixed traffic remains a separate risk

The broad [x64 EPYC](https://github.com/nickna/Conduit/actions/runs/47507678888/artifacts/15929580451) and [ARM64 N2](https://github.com/nickna/Conduit/actions/runs/47507678888/artifacts/15929555109) runs saw +55.25% and +26.70% respectively. Each had five pairs on one host without identical-copy controls. The processes had already served 446–926 requests across 7–11 other workloads. The isolated runs confirm the direction of the change. Host and process history limit comparisons of its size. The [eight-reader and larger-transfer findings](managed-release-bd5ae502a.md#decision-by-target) also remain separate.

The [later mixed runs](https://github.com/nickna/Conduit/issues/1766#issuecomment-7437870031)
also showed higher CPU costs. Repeat both fresh and mixed traffic on the
intended hosts before promotion. The measured ceiling for an isolated case
cannot authorize a larger increase under mixed traffic.

## Replay

Use Python 3.11 or newer from the repository root. Download an original
ZIP linked above. The [index](slow-pair.json) binds each ZIP by SHA-256
and retains the unrounded primary ratios. The local workload catalog must
use LF line endings to match the measured bytes.

```sh
python scripts/qualification/replay_stream.py --index evidence/dotnet11-qualification/slow-pair.json path/to/block.zip
```

Replay verifies the primary comparisons, controls and settlement. For the
extra columns, pair the runs in the archived `summary.json` by repetition
and compute each median separately. See the [workload instructions](../../scripts/qualification/README.md#focused-standard-streaming-checks)
to collect new blocks.
