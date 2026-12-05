# .NET 11 standard streaming results

The [measurement procedure](../../docs/operations/dotnet11-streaming-qualification.md)
defines the controls and stopping rule. The original focused application candidate is
`726435fe04ba0c6fe42a05e791c24be020c79ac2`. The longer burst uses
`34bbc520b983c9d1afc9a666c3f479b16b1ab642`. The slow-reader and calibrated allocation
follow-ups use `cf34a1824bccec6baacd11f8319ab8ab1a0cec90`. Gateway, shared library, migrator
and root build inputs are unchanged across those three commits. Rows labelled **Parser**
use `6ac75088ec5503c65c75b4730a6c58c6ae2bf622`, which changes the streaming parser.
Keep these comparisons separate. Each compares its own candidate with the same corrected
.NET 10 source. Only comparison blocks launch the candidate.

Rows labelled **Combined** measure `222b4c47bfbde9a1f53055d626fa8962314dda0f`.
Between the parser and combined revisions, the managed service changes add an optional
settings read factory in the shared repository and register it only in Admin. Gateway
continues to use its ordinary factory. The streaming parser and Gateway registrations
are unchanged. This supports applying the parser measurements to that path, with the
original revisions retained because the shared assembly changed.
These are synthetic Linux lab measurements. No staging or production traffic was observed.

## Interpretation

### Before the parser change

On **x64**, both ordinary paced and short-warmup burst comparisons stayed within the
[agreed limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929)
for CPU, throughput, completion p50, readiness and sampled working set against both controls
in both blocks. In particular, the 10,000-chunk CPU ratios were 0.570–0.601. This result
does not reproduce the historical CPU increase at concurrency one. The application revision,
concurrency and warmup changed together. It cannot isolate a CLR improvement.

On **ARM64**, the short burst reproduced a CPU increase in both blocks against both copies.
All controls passed. CPU per stream rose **6.6–8.1%**, beyond the agreed 5% limit.
Throughput missed the 0.95 floor in three of four paired comparisons
(0.966, 0.945, 0.947, 0.928). Completion p50 also missed three of four
(1.051, 1.070, 1.054, 1.048). Readiness and sampled peak working set stayed within limits.
The original paced CPU control failed on this target and stopped comparison.

The [local JIT investigation](dotnet11-jit-diagnostics.md) found that CPU changed over the
lifetime of a process. The extended burst keeps the 10,000-chunk payload and concurrency
fixed while increasing warmup and measurement counts. Review those results separately when
estimating the effect of restart frequency. First-content latency remains descriptive.
No focused block has enough observations for an accepted p95 or p99.

### Why allocation collection changed

The callback profiler passed its known-object test and all initial identical-copy controls.
In **every paced comparison window** the callbacks nevertheless counted fewer bytes than
the .NET 11 precise process counter. The deficit ranged from 4.66% to 4.93% across both
architectures, beyond the predeclared 1% check. The four comparison blocks marked invalid
retain these discrepancies. Their callback ratios cannot establish the migration's allocation
effect. Burst callbacks met the cross-check and differed by at most 0.21% between candidate
and controls. Keep them as a secondary observation.

The subsequent **precise** runs use the [pinned diagnostic](../../scripts/qualification/Allocation/README.md)
to account for inactive heaps. This avoids per-object callbacks. It relies on reviewed private
fields on two specific Linux .NET 10 binaries and a fresh validation process in every job.
No historical window has been reconstructed.

### Replaying an archive

While the artifacts remain available, download the original ZIP from a block link below.
From the repository root run `python scripts/qualification/replay_stream.py path/to/artifact.zip`
with Python 3.11 or newer and enough temporary disk for extraction. The command looks up
the ZIP digest in the reviewed index before extraction, checks the bindings and repeats
the measurement and financial analyses. It does not execute downloaded code. A successful
replay can reproduce a failed control or invalid comparison. The compact index preserves
observations after expiry. Full request and accounting replay requires retaining the ZIP.

## Native Linux blocks

### Comparison against the agreed limits

Each entry counts missed limits across four candidate comparisons (two references on each of two hosts). Zero means all four met the limit. A dash means that the comparison does not apply or is incomplete. CPU or allocation needs valid identical-copy controls in every block. The other columns show additional checks on ordinary runs. Read the block details before attributing a mixed result.

| Workload | Host | CPU | Bytes | Throughput | Completion p50 | Ready | Peak |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Paced CPU | Arm64 | Control failed | — | — | — | — | — |
| Paced CPU | X64 | 0 | — | 0 | 0 | 0 | 0 |
| Burst CPU | Arm64 | 4 | — | 3 | 3 | 0 | 0 |
| Burst CPU | X64 | 0 | — | 0 | 0 | 0 | 0 |
| Extended paced CPU | Arm64 | Incomplete | — | — | — | — | — |
| Extended burst CPU | Arm64 | Incomplete | — | — | — | — | — |
| Extended burst CPU | X64 | Incomplete | — | — | — | — | — |
| Slow reader CPU | Arm64 | Incomplete | — | — | — | — | — |
| Slow reader CPU | X64 | Incomplete | — | — | — | — | — |
| Paced precise | Arm64 | — | Incomplete | — | — | — | — |
| Paced precise | X64 | — | Incomplete | — | — | — | — |
| Burst precise | Arm64 | — | Incomplete | — | — | — | — |
| Burst precise | X64 | — | Incomplete | — | — | — | — |
| Parser burst CPU | Arm64 | Incomplete | — | — | — | — | — |
| Parser burst CPU | X64 | Incomplete | — | — | — | — | — |
| Parser paced CPU | X64 | Incomplete | — | — | — | — | — |

### Independent controls and comparisons

A is the corrected control, B its byte-identical copy and C the candidate. Each pair of values gives the two indicated median ratios, calculated independently. The links in the block column identify individual archives. GitHub retains them for 30 days. The [compact evidence](dotnet11-streaming-results.json) preserves archive digests, tool and source identities, exact debits, control outcomes and per-run observations, including failed controls.

| Workload and metric | Host | Stage | Block | B/A, A/B | C/A, C/B | Controls |
| --- | --- | --- | --- | --- | --- | --- |
| [Paced CPU](https://github.com/nickna/Conduit/actions/runs/47491434289) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47491434289/artifacts/15920931280) | 0.9792, 1.0213 | — | Pass |
| [Paced CPU](https://github.com/nickna/Conduit/actions/runs/47491434289) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47491434289/artifacts/15920414865) | 0.9408, 1.0630 | — | Fail |
| [Paced CPU](https://github.com/nickna/Conduit/actions/runs/47491434289) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47491434289/artifacts/15921525004) | 1.0107, 0.9894 | — | Pass |
| [Paced CPU](https://github.com/nickna/Conduit/actions/runs/47491434289) | X64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47491434289/artifacts/15921161506) | 1.0071, 0.9930 | — | Pass |
| [Paced CPU](https://github.com/nickna/Conduit/actions/runs/47491434289) | X64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47491434289/artifacts/15920768725) | 0.9768, 1.0239 | 0.8608, 0.8850 | Pass |
| [Paced CPU](https://github.com/nickna/Conduit/actions/runs/47491434289) | X64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47491434289/artifacts/15921541820) | 1.0227, 0.9780 | 1.0106, 1.0018 | Pass |
| [Burst CPU](https://github.com/nickna/Conduit/actions/runs/47491436263) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47491436263/artifacts/15920604421) | 1.0020, 0.9980 | — | Pass |
| [Burst CPU](https://github.com/nickna/Conduit/actions/runs/47491436263) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47491436263/artifacts/15920544618) | 1.0372, 0.9650 | — | Pass |
| [Burst CPU](https://github.com/nickna/Conduit/actions/runs/47491436263) | Arm64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47491436263/artifacts/15921257936) | 1.0080, 0.9921 | 1.0702, 1.0810 | Pass |
| [Burst CPU](https://github.com/nickna/Conduit/actions/runs/47491436263) | Arm64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47491436263/artifacts/15920744516) | 0.9813, 1.0191 | 1.0658, 1.0718 | Pass |
| [Burst CPU](https://github.com/nickna/Conduit/actions/runs/47491436263) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47491436263/artifacts/15921395446) | 1.0176, 0.9832 | — | Pass |
| [Burst CPU](https://github.com/nickna/Conduit/actions/runs/47491436263) | X64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47491436263/artifacts/15920069938) | 0.9839, 1.0163 | — | Pass |
| [Burst CPU](https://github.com/nickna/Conduit/actions/runs/47491436263) | X64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47491436263/artifacts/15921172517) | 0.9971, 1.0029 | 0.6008, 0.5840 | Pass |
| [Burst CPU](https://github.com/nickna/Conduit/actions/runs/47491436263) | X64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47491436263/artifacts/15921616907) | 1.0272, 0.9735 | 0.5868, 0.5702 | Pass |
| [Paced callbacks](https://github.com/nickna/Conduit/actions/runs/47491949972) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47491949972/artifacts/15920628403) | 1.0031, 0.9969 | — | Pass |
| [Paced callbacks](https://github.com/nickna/Conduit/actions/runs/47491949972) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47491949972/artifacts/15921246465) | 1.0010, 0.9990 | — | Pass |
| [Paced callbacks](https://github.com/nickna/Conduit/actions/runs/47491949972) | Arm64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47491949972/artifacts/15921278896) | — | — | Invalid |
| [Paced callbacks](https://github.com/nickna/Conduit/actions/runs/47491949972) | Arm64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47491949972/artifacts/15921109781) | — | — | Invalid |
| [Paced callbacks](https://github.com/nickna/Conduit/actions/runs/47491949972) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47491949972/artifacts/15920862503) | 1.0016, 0.9984 | — | Pass |
| [Paced callbacks](https://github.com/nickna/Conduit/actions/runs/47491949972) | X64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47491949972/artifacts/15921091886) | 1.0000, 1.0000 | — | Pass |
| [Paced callbacks](https://github.com/nickna/Conduit/actions/runs/47491949972) | X64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47491949972/artifacts/15921089984) | — | — | Invalid |
| [Paced callbacks](https://github.com/nickna/Conduit/actions/runs/47491949972) | X64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47491949972/artifacts/15921443271) | — | — | Invalid |
| [Burst callbacks](https://github.com/nickna/Conduit/actions/runs/47491952176) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47491952176/artifacts/15921505887) | 1.0007, 0.9993 | — | Pass |
| [Burst callbacks](https://github.com/nickna/Conduit/actions/runs/47491952176) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47491952176/artifacts/15921555828) | 0.9990, 1.0010 | — | Pass |
| [Burst callbacks](https://github.com/nickna/Conduit/actions/runs/47491952176) | Arm64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47491952176/artifacts/15921887602) | 0.9999, 1.0001 | 1.0021, 1.0020 | Pass |
| [Burst callbacks](https://github.com/nickna/Conduit/actions/runs/47491952176) | Arm64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47491952176/artifacts/15921124949) | 1.0002, 0.9998 | 1.0015, 1.0016 | Pass |
| [Burst callbacks](https://github.com/nickna/Conduit/actions/runs/47491952176) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47491952176/artifacts/15921760500) | 0.9997, 1.0003 | — | Pass |
| [Burst callbacks](https://github.com/nickna/Conduit/actions/runs/47491952176) | X64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47491952176/artifacts/15920983000) | 1.0000, 1.0000 | — | Pass |
| [Burst callbacks](https://github.com/nickna/Conduit/actions/runs/47491952176) | X64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47491952176/artifacts/15921945165) | 1.0001, 0.9999 | 1.0004, 1.0004 | Pass |
| [Burst callbacks](https://github.com/nickna/Conduit/actions/runs/47491952176) | X64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47491952176/artifacts/15920883991) | 1.0001, 0.9999 | 1.0002, 1.0002 | Pass |
| [Extended paced CPU](https://github.com/nickna/Conduit/actions/runs/47492365129) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47492365129/artifacts/15921882570) | 1.0122, 0.9880 | — | Pass |
| [Extended paced CPU](https://github.com/nickna/Conduit/actions/runs/47492365129) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47492365129/artifacts/15921373659) | 1.0047, 0.9953 | — | Pass |
| [Extended burst CPU](https://github.com/nickna/Conduit/actions/runs/47493169949) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47493169949/artifacts/15922046073) | 1.0423, 0.9606 | — | Pass |
| [Extended burst CPU](https://github.com/nickna/Conduit/actions/runs/47493169949) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47493169949/artifacts/15921719197) | 0.9622, 1.0441 | — | Pass |
| [Extended burst CPU](https://github.com/nickna/Conduit/actions/runs/47493169949) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47493169949/artifacts/15922145607) | 0.9940, 1.0060 | — | Pass |
| [Extended burst CPU](https://github.com/nickna/Conduit/actions/runs/47493169949) | X64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47493169949/artifacts/15921878543) | 0.9966, 1.0037 | — | Pass |
| [Slow reader CPU](https://github.com/nickna/Conduit/actions/runs/47494234632) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47494234632/artifacts/15923050385) | 1.0067, 0.9934 | — | Pass |
| [Slow reader CPU](https://github.com/nickna/Conduit/actions/runs/47494234632) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47494234632/artifacts/15923065142) | 1.0076, 0.9930 | — | Pass |
| [Slow reader CPU](https://github.com/nickna/Conduit/actions/runs/47494234632) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47494234632/artifacts/15922326268) | 1.0112, 0.9890 | — | Pass |
| [Slow reader CPU](https://github.com/nickna/Conduit/actions/runs/47494234632) | X64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47494234632/artifacts/15922601308) | 0.9980, 1.0022 | — | Pass |
| [Paced precise](https://github.com/nickna/Conduit/actions/runs/47494535884) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47494535884/artifacts/15921628974) | 1.0003, 0.9997 | — | Pass |
| [Paced precise](https://github.com/nickna/Conduit/actions/runs/47494535884) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47494535884/artifacts/15922022528) | 1.0001, 0.9999 | — | Pass |
| [Paced precise](https://github.com/nickna/Conduit/actions/runs/47494535884) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47494535884/artifacts/15922860457) | 1.0011, 0.9989 | — | Pass |
| [Paced precise](https://github.com/nickna/Conduit/actions/runs/47494535884) | X64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47494535884/artifacts/15921933162) | 0.9998, 1.0002 | — | Pass |
| [Burst precise](https://github.com/nickna/Conduit/actions/runs/47494538497) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47494538497/artifacts/15922236850) | 1.0001, 0.9999 | — | Pass |
| [Burst precise](https://github.com/nickna/Conduit/actions/runs/47494538497) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47494538497/artifacts/15922685384) | 0.9999, 1.0001 | — | Pass |
| [Burst precise](https://github.com/nickna/Conduit/actions/runs/47494538497) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47494538497/artifacts/15921294901) | 1.0001, 0.9999 | — | Pass |
| [Burst precise](https://github.com/nickna/Conduit/actions/runs/47494538497) | X64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47494538497/artifacts/15922072415) | 1.0001, 0.9999 | — | Pass |
| [Parser burst CPU](https://github.com/nickna/Conduit/actions/runs/47494748116) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47494748116/artifacts/15922755723) | 0.9700, 1.0323 | — | Pass |
| [Parser burst CPU](https://github.com/nickna/Conduit/actions/runs/47494748116) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47494748116/artifacts/15922860913) | 0.9731, 1.0279 | — | Pass |
| [Parser burst CPU](https://github.com/nickna/Conduit/actions/runs/47494748116) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47494748116/artifacts/15921982915) | 0.9778, 1.0228 | — | Pass |
| [Parser burst CPU](https://github.com/nickna/Conduit/actions/runs/47494748116) | X64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47494748116/artifacts/15922845773) | 1.0217, 0.9796 | — | Pass |
| [Parser paced CPU](https://github.com/nickna/Conduit/actions/runs/47494750447) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47494750447/artifacts/15922770438) | 1.0051, 0.9949 | — | Pass |

All listed blocks passed wire validation and exact financial replay, including separate warmups and live known-spend drains. Each arm settled 120 requests for 0.00900000 in paced blocks, 144 for 0.01080000 in burst blocks, 480 for 0.03600000 in extended paced blocks, 576 for 0.04320000 in slow-reader blocks or 2,496 for 0.18720000 in extended burst blocks. No failed response, missing charge or hold was observed in these completed blocks. Historical unresolved holds remain separate.

The intake verified the GitHub SHA-256 archive digest and each retained source archive and published file against its binding. It recomputed per-run metrics and paired comparisons from the client, server and provider reports, verified live drains and shutdown, and replayed the PostgreSQL and Redis financial snapshots. The measured source is pinned separately from the fixture checkout. Do not pool runner observations or treat the collection status as a performance decision.

### Candidate observations

For ordinary blocks, each cell reports A, B and C in that order. Values are medians of the six per-process statistics. First content and completion use the per-process median request times. Working set uses the sampled maximum. These descriptive medians can differ from the paired ratios used for decisions.

| Block | Host | Completed/s | CPU ms/stream | First content ms | Completion ms | Working set MiB |
| --- | --- | --- | --- | --- | --- | --- |
| Paced CPU [1](https://github.com/nickna/Conduit/actions/runs/47491434289/artifacts/15920768725) | X64 | 1.81, 1.81, 1.79 | 681.26, 667.61, 587.78 | 20.75, 19.85, 23.49 | 2175.04, 2172.13, 2181.02 | 331.87, 332.20, 340.63 |
| Paced CPU [2](https://github.com/nickna/Conduit/actions/runs/47491434289/artifacts/15921541820) | X64 | 1.84, 1.82, 1.83 | 403.16, 400.69, 403.04 | 13.95, 14.23, 16.01 | 2150.02, 2172.32, 2167.19 | 336.18, 335.47, 336.25 |
| Burst CPU [1](https://github.com/nickna/Conduit/actions/runs/47491436263/artifacts/15921257936) | Arm64 | 4.62, 4.46, 4.35 | 641.36, 667.83, 684.10 | 51.71, 54.46, 56.55 | 834.22, 847.76, 863.03 | 317.29, 327.51, 330.35 |
| Burst CPU [2](https://github.com/nickna/Conduit/actions/runs/47491436263/artifacts/15920744516) | Arm64 | 4.46, 4.61, 4.25 | 650.36, 633.89, 698.75 | 50.65, 50.13, 54.49 | 846.63, 812.91, 875.87 | 318.89, 326.57, 329.88 |
| Burst CPU [1](https://github.com/nickna/Conduit/actions/runs/47491436263/artifacts/15921172517) | X64 | 5.83, 5.82, 7.50 | 448.85, 455.37, 266.81 | 43.94, 42.92, 55.23 | 647.13, 658.00, 498.03 | 315.17, 315.23, 321.60 |
| Burst CPU [2](https://github.com/nickna/Conduit/actions/runs/47491436263/artifacts/15921616907) | X64 | 5.80, 5.74, 7.44 | 445.77, 456.96, 267.67 | 43.68, 46.91, 50.54 | 675.30, 675.98, 494.93 | 314.74, 315.42, 316.53 |

Only the independent callback counter is used below. Each column gives the median profiled managed bytes per validated stream across six fresh processes. The last column gives the largest observed absolute difference from the .NET 11 precise process delta in any candidate window.

| Block | Host | A | B | C | Largest difference |
| --- | --- | ---: | ---: | ---: | ---: |
| Burst callbacks [1](https://github.com/nickna/Conduit/actions/runs/47491952176/artifacts/15921887602) | Arm64 | 60,201,251 | 60,209,498 | 60,320,038 | 0.074% |
| Burst callbacks [2](https://github.com/nickna/Conduit/actions/runs/47491952176/artifacts/15921124949) | Arm64 | 60,199,718 | 60,209,270 | 60,311,323 | 0.073% |
| Burst callbacks [1](https://github.com/nickna/Conduit/actions/runs/47491952176/artifacts/15921945165) | X64 | 59,914,211 | 59,922,602 | 59,938,612 | 0.072% |
| Burst callbacks [2](https://github.com/nickna/Conduit/actions/runs/47491952176/artifacts/15920883991) | X64 | 59,926,580 | 59,932,028 | 59,940,478 | 0.072% |

## Local method check

On WSL2 x64, one paced control block used eight logical CPUs on an i7-14700T with
other host activity. The 178 published files matched. Each copy validated 120 streams,
including warmups, and reconciled exactly 0.00900000. The paired CPU ratios were
0.9493 and 1.0535. This control failed. No local CPU comparison followed. The isolated
native runner results above stand separately. The local checkout was `624c18312` with
the in-progress fixture, identified by its retained source hashes.

A separate local paced allocation control used the same CPU affinity and the in-progress
profiler on checkout `726435fe0`. Both ratios were within 0.16% of parity. Each process
matched the allocating thread's 1,825,128-byte calibration. Both arms again settled 120 streams
for exactly 0.00900000 each. This single control verifies the instrument locally.

## Native control investigation

### Why the extended paced block is separate

The [second ARM64 paced control](https://github.com/nickna/Conduit/actions/runs/47491434289/job/145584843816)
failed with A/B 1.0630 and B/A 0.9408. The second process in five of six pairs consumed more
CPU, despite balanced order. Throughput ranged from 1.79 to 1.87 streams/s. Three-second
idle windows before warmup consumed 474–680 ms of CPU. Measured windows consumed roughly
3 seconds of CPU each. Startup and background variation are plausible contributors. The
idle measurements are outside the workload and cannot be subtracted from it.

The follow-up `paced48` quadruples warmup and measured request counts. It preserves the
original concurrency, provider pacing, default GC, six repetitions and 5% threshold.
Run it with `-f target=Arm64` to limit the follow-up to that architecture. Apply both independent
controls again. Keep the failed short block and all follow-up observations separate.

## Other release considerations

The [earlier Admin and cache cohorts](../../docs/operations/dotnet11-managed-qualification.md#first-native-admincache-results)
showed shifting Admin throughput misses on both targets. The third cohort's candidate/control
ratios were 0.8995 on x64 and 1.0045 on ARM64. Earlier ARM64 ratios were 0.9189 and 0.8833.
Pricing lookup latency repeatedly increased in isolation. Evaluate the request-level pricing
decision separately. Neither a microbenchmark nor a passing streaming control clears Admin.

The [slow-reader results](../../docs/operations/dotnet11-managed-qualification.md#matched-measurement-method)
also retain their original scope. At 64 KiB the enhanced fast-reader throughput ratios were
0.9074 and 0.8807 on x64 and ARM64. Paced standard CPU rose to 1.1280 and 1.0788.
Four of six 8 KiB diagnostics hit their deadline across runtime and architecture combinations.
These small samples warrant pressure testing where slow readers matter. No production p99,
capacity guarantee or performance exception follows from them.
