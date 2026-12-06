# Why we tested dynamic profile-guided optimization

The [two-reader comparison](slow-pair.md) found a repeatable CPU increase
on both native targets with the [earlier .NET 11 build](https://github.com/nickna/Conduit/commit/bd5ae502ac47358e69bb68513de308d18553b084).
A [new build](https://github.com/nickna/Conduit/commit/a846e7697daf7ccc55ee5fc5ddd8b283de279fbc)
changes one Gateway build setting. It sets `System.Runtime.TieredPGO` to
`false` by default for managed Release builds. [Tiered compilation](https://learn.microsoft.com/en-us/dotnet/core/runtime-config/compilation)
stays enabled. The JIT can still recompile hot code, but skips collecting
dynamic profiles to guide those optimizations. This can reduce early compilation
work and give up some speed after warmup. Debug, explicit build overrides,
Native AOT and other executables retain their own settings.

## What the native counters showed

On the earlier build, all 24 matched triples showed more user CPU, less
system CPU and more compilation time, compiled IL and method compilations
than both corrected .NET 10 copies. These comparisons share a candidate
within each triple. Below are ranges of four paired medians on each target.
Each median uses six process pairs. CPU and JIT time are milliseconds per
validated stream. Compilations cover the entire ten-stream window.

| Target | Extra process CPU | Extra JIT elapsed time | Extra compilations |
| --- | ---: | ---: | ---: |
| Xeon 6975P-C | 64–82 | 68–84 | 3,855–4,293 |
| Neoverse N2 and V3 | 49–52 | 50–74 | 3,883–4,041 |

The [Prometheus scrapes](https://github.com/nickna/Conduit/blob/9f388a6d56dc6197f6ad56c1906728e5d18f41a4/scripts/qualification/run-matched.ps1#L151-L176)
bracket a slightly longer interval than the observer. Their process CPU
differences agreed with the official paired medians to within 1.8 ms per
stream. All 72 processes recorded 84 monitored EF commands each. The largest
absolute paired gap between identical copies was 20.1 ms of JIT time per
stream and 439 compilations per window. The diagnostic JIT time control
itself exceeded 5% on one Xeon comparison.

Both [.NET 10](https://github.com/dotnet/runtime/blob/v10.0.15/src/coreclr/vm/jitinterface.cpp#L13437-L13447)
and [.NET 11](https://github.com/dotnet/runtime/blob/v11.0.0/src/coreclr/vm/jitinterface.cpp#L14066-L14076)
accumulate elapsed intervals, including repeat compilations. These intervals
can overlap and include descheduling. Never subtract them from process CPU.
The counters motivated testing a change. They cannot identify an individual
method responsible for the migration cost.

## Local experiment and late throughput

A separate WSL2 Linux x64 experiment used the same .NET 11 Gateway DLL
in both arms. Only the runtime configuration file changed. The reference was
the corrected .NET 10 Gateway. The [window measurements](dotnet11-tiered-pgo-local.json)
include binary identities, process and compiler thread CPU, rates, latencies
and settlement. In this file `review11` means the earlier default and
`trial11` means dynamic profiling disabled.

Two reverse-order pairs of local CPU profiles showed that 52–57% of
exclusive user samples were in the JIT library on both original runtimes.
There were no lost records. Local profiling did not reproduce the native
method-count gap. These four processes ran on cores 8–11 of an i7-14700T
with the [user-space sampler](jit-diagnostics/sample.py). The local harness
omitted the hosted observer, idle interval and metric scrapes. Reader timing
also differed. A sampled run cannot establish a release limit.

Unprofiled tests on cores 16–19 used one process per cell per order.
In the two-reader case each process served one warmup and ten measured
requests. The table gives Gateway CPU milliseconds per validated stream.

| Order | Corrected .NET 10 | Earlier .NET 11 | Dynamic profiling off |
| --- | ---: | ---: | ---: |
| Left to right | 350 | 390 | 220 |
| Right to left | 351 | 467 | 267 |

The first long-stream test used 320 warmups and 96 measured requests.
CPU ranged from 77–79 ms on .NET 10, 70–80 ms on the earlier .NET 11 build
and 62–71 ms with dynamic profiling off. A second test extended measurement
to six consecutive 96-request windows after the same warmup. Each of the
six fresh processes served 896 standard streams of 10,000 chunks. The table
shows the median of the last three windows per process, after 608 prior
requests. Values follow the forward and reverse orders.

| Build | CPU ms per stream | Validated streams/s | Completion p50 ms |
| --- | ---: | ---: | ---: |
| Corrected .NET 10 | 62.50 / 68.96 | 27.11 / 24.66 | 142 / 155 |
| Earlier .NET 11 | 46.56 / 50.42 | 30.79 / 28.72 | 118 / 131 |
| Dynamic profiling off | 58.44 / 61.04 | 27.30 / 26.96 | 140 / 142 |

Disabling dynamic profiling gave up some late speed relative to the earlier
.NET 11 build. Both local orders still used less CPU than the corrected
.NET 10 reference. Repeat long-lived, high-throughput traffic on intended
hosts. This shared Windows machine ran Ubuntu under WSL2. Core affinity
cannot eliminate host contention. The first unprofiled run overlapped the
last profile on separate cores. These exploratory runs lack independent
identical-copy controls and cannot replace the native measurements.

All 7,982 requests including warmups passed validation. Known spend drained.
Logged cost, ledger debits, lifetime spend and remaining balances matched
at 0.00007500 per call across isolated stores. The local checks cover known
spend only. No release exception follows from these experiments.

## Reproduce the diagnostics

For the native counters, save the four comparison ZIPs linked in the
[two-reader index](slow-pair.json) as `<artifact ID>.zip` in one directory.
From the repository root run
`python evidence/dotnet11-qualification/jit-diagnostics/compare_counters.py DIRECTORY`.
The script verifies ZIP and summary hashes, matches process and workload
identities and checks the CPU result against the published comparison.
Use `--json` for individual differences and both directions of change.

For the local test, follow the [Linux replay setup](dotnet11-jit-diagnostics.md)
with the corrected .NET 10 and **earlier** .NET 11 builds above. In the
isolated work directory copy the entire `candidate-gateway` directory to
`parse` (the runner's existing variant slot). In that copy set only
`runtimeOptions.configProperties["System.Runtime.TieredPGO"]` to JSON
`false` in `ConduitLLM.Gateway.runtimeconfig.json`. Check that all DLL
hashes match. Use a new output directory and a fresh store per process.
For example, from the repository root with `work` set to the input directory
and `out` to an existing empty parent directory, run the following on Linux.

```sh
set -eu
runner=evidence/dotnet11-qualification/jit-diagnostics/run.sh
n=0
measure() {
  n=$((n+1))
  taskset -c 16-19 bash "$runner" "$work" "$2" "$3" plain "$out/$n-$1-$2" "scripts/qualification/$1.json"
}
for arm in fixed candidate parse; do measure slowPair "$arm" 1; done
for arm in parse candidate fixed fixed candidate parse; do measure burstWarm "$arm" 1; done
for arm in parse candidate fixed; do measure slowPair "$arm" 1; done
for arm in fixed candidate parse parse candidate fixed; do measure burstWarm "$arm" 6; done
```

Choose four available cores on the test host. Use the change in user plus
system ticks between each pair of process snapshots, divided by ticks per
second and validated requests. Check each client log and the final drain.
Run the separate single-window `slowPair` profiles with `sample` in place
of `plain` for fixed, candidate and their reverse order on cores 8–11.
