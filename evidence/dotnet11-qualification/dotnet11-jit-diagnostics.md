# Standard streaming CPU changes as the Gateway warms up

The timing of runtime optimization materially affects the 10,000-chunk test.
Keep the short-warmup result visible and measure sustained traffic separately.
These [local observations](jit-diagnostics/measurements.json) explain why the
measurement window matters. They grant no release exception for [#1766](https://github.com/nickna/Conduit/issues/1766).
Use the [native streaming results](dotnet11-streaming-results.md) for the
independent controls and release comparisons on Linux x64 and ARM64.

## What changed during a run

Each fresh Gateway served eight warmup streams and consecutive batches of 16.
Four clients requested standard SSE from a loopback provider with 10,000
32-character chunks per stream and no intentional gap. Every batch used a
fresh client process. The table shows median Gateway CPU seconds per batch in
one 28-batch sequence per runtime, with default tiering and GC and no profiler.

| Batch numbers | Streams completed before window | Fixed .NET 10 | .NET 11 |
| ---|---:|---:|---:|
| 1–4 | 8 | 3.840 | 3.175 |
| 9–12 | 136 | 1.615 | 3.810 |
| 17–20 | 264 | 1.475 | 1.425 |
| 21–28 | 328 | 1.055 | 1.095 |
| 25–28 | 392 | 1.020 | 1.010 |

A second drop occurred around batch 20 on .NET 10 and batch 24 on .NET 11.
The last four batches overlap the preceding row. Their median throughputs were
19.73 and 19.11 streams/s. Median batch p50s were 41.76 and 42.39 ms to first
content and 196.77 and 187.95 ms to completion. The earlier 12-batch sequences
ran in reverse runtime order and also showed a large drop on both runtimes.
These exploratory windows were selected after inspection. The last four
batches cannot establish sustained parity. Check that the native measurements
use enough warmup for the relevant host and report any transitions.

## Where the early CPU went

Separate four-core runs sampled user CPU every 0.8 ms for four batches after
eight warmups. Exclusive instruction pointers resolved against the matching
Microsoft runtime symbols. Dynamic profile-guided optimization gathers counts
and type information before the JIT recompiles hot methods. Together the three
profiling helpers and compiler library accounted for about a third of samples
on **both** runtimes.

| Exclusive user CPU samples | Fixed .NET 10 | .NET 11 |
| ---|---:|---:|
| Total | 16,575 | 22,388 |
| JIT_CountProfile32 | 2,866 | 4,360 |
| JIT_ClassProfile32 | 759 | 670 |
| JIT_DelegateProfile32 | 123 | 65 |
| libclrjit.so | 1,637 | 1,997 |
| Combined share | 32.5% | 31.7% |

The sampler enumerated threads every 50 ms. It reported zero lost records
but can miss short-lived threads. Kernel time is excluded from these samples.
The evidence implicates warmup and compilation costs without attributing the
whole migration difference to a single method. No GC, JIT, socket, flushing
or billing policy changed.

## Experiments we did not adopt

- **EventPipe.** One eight-core trace per runtime showed 8.92 and 13.67
  Gateway CPU seconds for one batch. Tracing substantially disturbed timings
  compared with untraced repeats. Sample-profiler stacks include waits and
  runtime suspension. Summed allocation ticks were about 914 MB on each
  runtime. Repetitive frames can bias which type crosses a sampling boundary.
  These approximate totals cannot resolve the allocation gate.
- **Direct JSON parsing.** A disposable .NET 11 build replaced the initial
  `JsonSerializer.Deserialize` for `JsonElement` in `StreamHelper` with
  `JsonElement.Parse(dataBuffer)`. The typed mapping still ran. Four-batch
  median CPU seconds changed from 5.005 to 5.550 in one order and 7.060 to
  5.130 in the reverse order. The sign changed. We discarded this experiment
  without claiming converter, malformed-input or extension-hook compatibility.
- **Collection failures.** Two preliminary CPU samplers requested kernel
  callchains and received permission errors. Their runs ended before measured
  traffic. The retained sampler excludes kernel callchains and requires no
  change to host permissions.

## Scope and checks

Ubuntu 26.04.1 under WSL2 on Intel i7-14700T x64 ran the fixed
`911d7b6bbe54` build (SDK 10.0.404, runtime 10.0.15) and
`726435fe04ba` (SDK 11.0.100, runtime 11.0.0). The four-core affinity
was 10–13. Eight-core experiments used 16–23. The host was shared. Affinity
alone does not eliminate scheduler, cache or background load differences.
The comparison includes application and package changes. It has no ARM64,
production traffic, capacity or independent identical-copy acceptance result.

All 14 original warmup and profiling sequences passed the qualification client's protocol checks.
Each used fresh PostgreSQL 16.15 and Redis 7.4.2 containers. The read-only
drain verified exact logged cost, ledger debits, lifetime spend, balance and
empty active known spend queues while the Gateway was alive. Across isolated
stores this covered 1,824 measured requests and 112 warmups, each charged
0.00007500. Redis hold recovery and rollback have separate checks.
The compact file retains ordered windows, source and binary identities,
settlement totals and diagnostic hashes. Raw traces and receipts stayed local.
Process CPU includes background work during client startup and validation.
No memory or tail-latency gate was evaluated here.

## Reproduction

Use a clean Linux x64 shell with Docker, Python 3, binutils, curl and both
SDKs/runtimes above. Reserve loopback ports 28768–28771. Use the published
`work` directory layout from the
[stream comparison runner](../../scripts/qualification/run-runtime-matrix.ps1).
Publish each revision's Gateway and standalone migrator in Release. Use the
fixed seed probe, .NET 10 Workload, ProviderV2 and Drain programs from that
runner. Supply new private output directories. Keep the synthetic logs local.

```bash
lab=evidence/dotnet11-qualification/jit-diagnostics
taskset -c 10-13 bash "$lab/run.sh" "$work" fixed 28 plain "$out/fixed"
taskset -c 10-13 bash "$lab/run.sh" "$work" candidate 28 plain "$out/candidate"
taskset -c 10-13 bash "$lab/run.sh" "$work" fixed 4 sample "$out/fixed-cpu"
taskset -c 10-13 bash "$lab/run.sh" "$work" candidate 4 sample "$out/candidate-cpu"
```

The [replay runner](jit-diagnostics/run.sh) consolidates the local launch
scripts. It keeps per-batch client JSON and process counters. Sum deltas of
fields 14 and 15 of `/proc/<pid>/stat` and divide by `getconf CLK_TCK`
(100 here). Client summaries contain validated throughput and both latency
quantiles. Repeat with 12 batches in reverse order for the shorter trajectory.
For the parser diagnostic, publish the isolated variant to `$work/parse` and
run four plain batches on eight cores in candidate, fixed, parse, parse, fixed,
candidate order with a fresh output directory each time.

The [sampler](jit-diagnostics/sample.py) uses Linux `perf_event_open` on the
owned Gateway child with `DOTNET_PerfMapEnabled=3`. Use a host that permits
user-space CPU sampling. Download each matching `libcoreclr.so.dbg` with
`dotnet-symbol --symbols` against the installed runtime library. On the same
host run `python3 "$lab/resolve.py" "$out/fixed-cpu" "$fixed_debug"` and
repeat with the candidate directory and symbols. The
[resolver](jit-diagnostics/resolve.py) checks ELF build IDs and counts
exclusive samples. It reproduced the table from the original raw captures.

To repeat the separate EventPipe diagnostic, attach after the eight warmups
and stop after the first measured client exits. The collector used
`Microsoft.Diagnostics.NETCore.Client` 0.2.750501 with rundown, a 256 MB
buffer, informational `Microsoft-DotNETCore-SampleProfiler` and verbose
`Microsoft-Windows-DotNETRuntime` keywords `0x40000019`. Decode using
TraceEvent 4.0.2 and sum `GCAllocationTickTraceData.AllocationAmount64`.
Keep that experiment separate from CPU and exact allocation comparisons.

## Removing the extra JSON parse on .NET 11

The experiment above still built a JSON document for every chunk. In
[6ac75088e](https://github.com/nickna/Conduit/commit/6ac75088ec5503c65c75b4730a6c58c6ae2bf622)
the built-in OpenAI and generic OpenAI-compatible clients decode directly
into `ChatCompletionChunk` with the existing generated metadata. This avoids
the document, copying its text back out and parsing that text again. Trimming
the SSE prefix before making a string also removes a temporary substring.
Subclasses and other clients still receive the original mapping callbacks.
The change leaves response writes, flushing and billing logic in place.

The [same-runtime measurements](jit-diagnostics/direct-decoding.json) retain
three separate comparisons against `726435fe0` on the same WSL2 x64 host.
Each row below summarizes three adjacent before/variant pairs, with both
execution orders represented. The entries are medians of the three paired
Gateway CPU ratios. Lower values mean less CPU. The second window follows
the first in the same process. It is not an independent replicate.

| Variant | First 16 streams after 8 warmups | Next 16 streams |
| --- | ---: | ---: |
| Discarded prototype | 0.576 | 0.568 |
| Intermediate revision | 1.361 | 1.584 |
| Final source | 0.699 | 0.706 |

The final build used less CPU in two pairs. In the first pair its CPU ratios
were 1.0385 and 1.1599. All 18 fresh processes passed the protocol and drain
checks. Across isolated stores, the 576 measured streams and 144 warmups
produced 720 request logs and exactly 0.05400000 in debits. Each store
finished at 99.99700000 with no active known spend left in durable queues.

The first prototype incorrectly skipped malformed JSON. Its timing cannot
justify shipping it. The intermediate revision restored the original error
path and checked cancellation again after custom mapping. The final revision
keeps the cancellation check before calling a custom mapper so it cannot
suppress usage processing when the callback itself cancels. Direct decoding
falls back to the original mapper on a JSON error. Malformed input reaches
that mapper as an undefined JSON element. A valid document with incompatible
model fields still raises its typed mapping error.

The host was shared and some intermediate runs overlapped Windows builds.
There was no identical-copy noise control. The large swings prevent attributing
the difference between these series to cancellation placement. Use the
[native results](dotnet11-streaming-results.md) to judge the candidate.
Only the final implementation is retained in source control. The two discarded
builds have local binary hashes and measurements for context.

The [characterization tests](../../Tests/ConduitLLM.Tests/Providers/OpenAIStreamingChunkTests.cs)
and the existing Groq accounting test passed 8/8 against both the original
and final published Linux Core and Providers assemblies in an isolated test
directory. They cover Unicode deltas, tool fragments, extension data, aliases,
usage, framing, cancellation, custom overrides and both kinds of error.
The Windows Release filter
`Component=Providers|FullyQualifiedName~Streaming|FullyQualifiedName~StreamHelper`
passed 321 tests. Two existing concurrent recording cases were skipped because
the collectors assume one streaming context.

To repeat the final comparison, prepare separate published work directories
as above. Use the original and final application sources as the respective
`candidate-gateway` builds with the same .NET 11 SDK, migrator and fixtures.
For each fresh process run
`taskset -c 10-13 bash "$lab/run.sh" "$work" candidate 2 plain "$out"`
with a new output path. Use final, original, original, final, original, final
order. Compare the two windows separately. The compact file records
assembly digests, ordered timings and individual drain receipt hashes.
