# ARM64 repeat stopped at the reference control

**No candidate ran.** In the [ARM64 repeat](https://github.com/nickna/Conduit/actions/runs/47582758610)
one pair of identical .NET 10 publications disagreed on Chat JSON throughput.
The workflow stopped before candidate comparisons, as required by the
[mixed protocol](../../scripts/qualification/README.md). Both hosts used
Neoverse-N2. This run cannot resolve the repeated Neoverse-V3 Responses
SSE CPU increase or any other open decision in the
[first integrated study](dotnet11-integrated-mixed.md). See the
[release decision](managed-release.md).

The requested [candidate](https://github.com/nickna/Conduit/commit/e6ea6b85f91e3014be5531b93d0f01e8b544fdab)
differs from that earlier checkout only in the managed Release Admin
tiering setting. The controls ran two copies of
[Responses-corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097)
with SDK 10.0.404 and runtime 10.0.15.

## Why the comparison stopped

Each copy used 12 fresh Gateway processes per host. Four clients exercised
seven cases in rotating order. Each case included 100 warmups and 1,000
measured requests per process. The second six rotations reversed the
list of launch permutations. For the primary check, take the median
of the 12 paired Chat JSON validated throughput ratios in each direction.
Both must stay at or below 1.05 on each host. The first host reached
1.051374319. Keep that result even though the excess was small.

| Target | Host job | CPU model | Copy / fixed | Fixed / copy | Candidate / fixed | Candidate / copy |
| --- | --- | --- | ---: | ---: | ---: | ---: |
| ARM64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47582758610/job/145870798184) | Neoverse-N2 | 1.0514 | 0.9511 | — | — |
| ARM64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47582758610/job/145870797950) | Neoverse-N2 | 0.9762 | 1.0244 | — | — |

The following table lists every direction above the two-way control bound.
Only the primary metric gates launching the comparison. The remaining
metrics also lack candidate data, even where the references agreed.

| Case | Metric | Host | Direction | Ratio |
| --- | --- | --- | --- | ---: |
| chat-json | Rate | control 1 | copy/fixed | 1.0514 |
| responses-json | p50 | control 1 | copy/fixed | 1.0513 |
| responses-json | p95 | control 2 | fixed/copy | 1.0514 |

## Reconciliation and replay

Each of the four reference arms validated 92,400 calls including warmups.
Expected cost, logged cost and ledger debit agreed at 6.93000000 per arm
and 27.72000000 across 369,600 calls. No holds, missing known charges or
known indeterminate costs remained in this catalog.

The [index](dotnet11-integrated-mixed-arm64.json) retains both archives,
all 43 metric checks, job outcomes, receipt hashes and per-process
measurements. We verified the ZIP digests, checkout and publication
bindings, process and launch order, all 336 measured windows and the
financial receipts. Replay reproduced the primary failure and the
successful second control.

For offline replay keep the original ZIPs and the LF files from
[harness `e6ea6b85f`](https://github.com/nickna/Conduit/commit/e6ea6b85f91e3014be5531b93d0f01e8b544fdab).
Run the following for each archive.

```sh
python scripts/qualification/replay_stream.py --index /path/to/dotnet11-integrated-mixed-arm64.json BLOCK.zip
```
