# .NET 11 standard streaming results

**Two standard streaming workloads repeatedly exceeded the 5% CPU budget after
the parser change.** They were paced streams on x64 and slow readers on ARM64.
Longer x64 windows reduced the size of the miss. The exact release revision
exceeded the ARM64 slow-reader limit in three of four follow-up comparisons.
The sustained 10,000-chunk burst met its CPU limit on both targets. Both calibrated
workloads met their allocation limit on both targets. All 130 focused blocks
reconciled exactly and reproduced offline, including failed controls and invalid
callback comparisons. No exception is granted here. See
the [release decision](managed-release.md), [comparison counts](#comparison-against-the-agreed-limits)
and [individual archives](#independent-controls-and-comparisons).

The [measurement procedure](../../docs/operations/dotnet11-streaming-qualification.md)
defines the controls and stopping rule. The original focused application candidate is
`726435fe04ba0c6fe42a05e791c24be020c79ac2`. The longer burst uses
`34bbc520b983c9d1afc9a666c3f479b16b1ab642`. The slow-reader and calibrated allocation
follow-ups use `cf34a1824bccec6baacd11f8319ab8ab1a0cec90`. Gateway, shared library, migrator
and root build inputs are unchanged across those three commits. Rows labelled **Parser**
use `6ac75088ec5503c65c75b4730a6c58c6ae2bf622`, which changes the streaming parser.
Keep these comparisons separate. Each compares its own candidate with the same corrected
.NET 10 source. Only comparison blocks launch the candidate.

Rows labelled **Combined** measure `28d4b2e7654e5de0cde305aea8b67692e34840db`.
Between the parser and combined revisions, the managed service changes add an optional
settings read factory in the shared repository and register it only in Admin. Gateway
continues to use its ordinary factory. The streaming parser and Gateway registrations
are unchanged. This supports applying the parser measurements to that path, with the
original revisions retained because the shared assembly changed.
These are synthetic Linux lab measurements. No staging or production traffic was observed.

The release candidate is `e430f455b291a7dba9f8f66114557f95e308b673`
([exact-revision CI](https://github.com/nickna/Conduit/actions/runs/47499305469)).
Compared with the combined revision, its only managed code changes are Admin's factory
registration and the optional shared repository constructor used by that registration.
Admin selects the read factory when the repository is activated. Gateway still uses the
ordinary constructor, and its parser and request pipeline are unchanged. Applying these
Gateway findings to the release candidate is a source-based inference. The focused runs
retain their exact measured revisions and every observed miss.
Rows labelled **Release** use that exact revision for candidate measurements.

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

The pre-change extended burst stayed within every limit on x64, with CPU ratios
0.8905–0.9115. The ARM64 extended comparison was inconclusive. The first comparison
exceeded the CPU limit against both copies but the second failed its identical-copy
check. The [control investigation](#variation-after-320-warmups) retains that failure.

The original slow-reader candidate exceeded both CPU references in both blocks on
ARM64 (8.7–11.0% higher). On x64 three of four CPU ratios exceeded 1.05. That falls
short of the repetition rule. The other measured limits held on both architectures.

### After the parser change

The standard OpenAI path now decodes supported frames directly. See the
[local parser experiments](dotnet11-jit-diagnostics.md) for the code change and its limits.
The native comparisons below assess the entire migration against .NET 10.

* **Short burst on x64** passed the CPU checks with ratios 0.439–0.465. All four
  candidate throughput ratios exceeded 1.42, although the reverse throughput comparison
  between identical copies was 0.947 in block 2. The size of the throughput improvement
  is therefore uncertain.
* **Short burst on ARM64** had observed CPU ratios of 0.785–0.809. In comparison block 2
  B/A was **1.050088511**, outside the 1.05 limit. The result remains inconclusive.
  Throughput also crossed its floor between identical copies in block 1.
* **Short paced on x64** exceeded the CPU ceiling against both references in both
  comparison blocks with valid controls. The increases were **6.7–15.0%**. Throughput,
  completion p50, readiness and sampled peak working set stayed within limits. Both
  comparison hosts were Intel Xeon 6975P-C. The original paced comparisons ran on AMD
  EPYC hosts. Comparing these two sets cannot isolate the parser's effect.

For the last case, the candidate used a median **443.41** and **458.20 CPU ms per
stream** in the two blocks. The median paired extra cost against A and B was
**28.27 and 35.51 ms** in block 1 and **49.59 and 57.96 ms** in block 2.
This is an observed cost during requests 9–20 of each fresh host with four concurrent
streams. Across that 12-request interval the extra CPU time amounted to **0.34–0.70
seconds per fresh process**. This matters most when hosts restart or scale out frequently.
The interval alone cannot predict sustained capacity.

The separate **combined x64 thread diagnostic** reproduced this short-window miss.
The candidate exceeded both references in both blocks by 6.6–10.7%, with 29.44–45.96
extra CPU ms per stream. All secondary candidate checks passed. The dedicated tiered
compilation thread consumed substantial CPU in both runtimes, but its paired increase
was only 2.92–5.42 ms. The outer process differences tracked the ordinary windows to
within 1 ms per stream. The dedicated thread alone cannot explain the excess.
Across the remaining threads the paired user CPU differences were **+52.50 to +61.25
ms** per stream, while system CPU fell **23.75–25.00 ms**. These counters locate the
increase in user-mode work but cannot distinguish application, runtime and synchronization
costs there.

On **x64 after 32 warmups**, both independent controls and both comparison controls
passed. Measuring 48 paced requests together reduced the extra cost to **5.98–6.98%**,
still above the limit against both references in both blocks. Candidate medians were
226.35 and 221.28 CPU ms per stream. The paired increases were 14.76/12.84 and
12.49/14.20 ms per stream. Both hosts were again Xeon 6975P-C. Throughput, completion
p50, readiness and sampled peak working set remained within their limits.

The **extended paced ARM64** result varied by host. Both control directions passed.
On Neoverse-V3 the candidate used 20.33/22.25 additional CPU ms per stream
(ratios 1.128/1.139). On Neoverse-N2 it used 33.12/28.46 fewer ms (0.911/0.924).
One N2 readiness comparison missed at 1.106. The other readiness comparisons and all
throughput, completion p50 and peak checks passed. This is inconclusive for CPU across
ARM64. With one comparison host per model, the difference cannot be assigned to a
processor feature. Check startup costs on the actual host model before rollout.

For **slow readers**, x64 met every measured limit, including CPU ratios
0.996–1.030. ARM64 exceeded the CPU ceiling against both copies in both blocks
with valid controls. On Neoverse-V3 the paired increases were 13.37% and 13.78%
(10.99 and 11.29 additional CPU ms per stream). On Neoverse-N2 they were 5.64%
and 9.47% (8.00 and 13.07 additional ms). The candidate medians were 93.14 and
152.30 CPU ms per stream respectively. Client pacing held throughput near two
completed streams per second and median completion near 3.9 s. At higher load the
extra CPU could reduce headroom. These tests do not establish saturated capacity.
Throughput, p50, readiness and sampled peak working set stayed within their limits
in all four ARM64 comparisons.

The [release revision's ARM64 thread diagnostic](https://github.com/nickna/Conduit/actions/runs/47500012601)
used Neoverse-N2 in both comparisons. All identical-copy checks passed. CPU ratios
were **1.0406/1.0625** and **1.0609/1.0568**, an extra **6.13–9.09 ms per stream**.
Three misses leave the repeatability check inconclusive for this revision. The earlier
four misses remain a deployment risk. Throughput, completion p50, readiness and sampled
peak working set again met their limits.

In this follow-up the outer process differences were within 0.13 ms per stream of
the ordinary measurements. The persistent tiered compilation thread used **12.56–14.06
additional CPU ms** per stream. Across the remaining threads user CPU rose 3.62–4.81 ms
and system CPU fell 8.19–9.44 ms. More CPU on that thread could therefore explain
the size of the increase here. The counters cannot identify which methods ran or
predict the cost after a longer warmup. Keep the measured CPU in the budget.

### Longer burst checks on the combined revision

After the ARM64 short control failure, we retained the eight warmups and measured the
next **48** streams together. Both new independent controls and both comparison controls
passed. Block 1 on Neoverse-V3 improved CPU and completion p50 against both copies.
In block 2 on Neoverse-N2 CPU ratios were 1.0154 and **1.0503**. Completion p50
exceeded its budget against both copies (1.111 and 1.158, paired increases of 67.94
and 89.60 ms). Neither miss repeated in both blocks. This larger window includes
the original early traffic and leaves the first 16 requests separately inconclusive.

After **320** warmups, both architectures met all candidate CPU, throughput, p50,
readiness and sampled peak limits across both comparisons. CPU ratios were 0.726–0.943
on x64 and 0.809–0.832 on ARM64. The initial ARM64 p50 control crossed its limit in
one direction (1.058), making that secondary metric less reliable. The sustained burst
therefore provides evidence against a repeated long-stream CPU regression under this
specific workload. It does not remove the paced and slow-reader costs.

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

With this method, the original paced candidate exceeded the allocation limit against
both copies in both blocks on **both** targets. The paired increases were 8.41–8.88%
on x64 and 8.93–9.18% on ARM64. This result explains why accepting the callback
diagnostic based on identical-copy agreement alone would have been unsafe.
The original burst remained within 0.18% of both references on both targets.
After the parser change the paced ratios were 0.876–0.880 on x64 and 0.870–0.879 on
ARM64. Burst ratios were 0.711–0.715 on x64 and 0.716–0.717 on ARM64. **All post-change
allocation comparisons met the limit** on these two standard workloads.

Across **384** .NET 10 service windows in the precise blocks, the inactive contribution
did not change between endpoints. The checked service deltas therefore equal the public
counter deltas in these particular runs. The heap transition count changed in 143 windows,
so a fixed active inventory could not have been assumed. All 32 separate calibration
processes demonstrated an actual omission. The worst disagreement after restoration
was below 0.001% of the independently counted thread total. This validates the method
within the stated scope. Historical raw-only windows and other workloads remain separate.

### Replaying an archive

While the artifacts remain available, download the original ZIP from a block link below.
From the repository root run `python scripts/qualification/replay_stream.py path/to/artifact.zip`
with Python 3.11 or newer and enough temporary disk for extraction. The command looks up
the ZIP digest in the reviewed index before extraction, checks the bindings and repeats
the measurement and financial analyses. It does not execute downloaded code. A successful
replay can reproduce a failed control or invalid comparison. The compact index preserves
observations after expiry. Full request and accounting replay requires retaining the ZIP.

The [user CPU sampling run](https://github.com/nickna/Conduit/actions/runs/47500823043)
uses a different archive format. **Both hosted attempts failed.** Linux denied
unprivileged sampling on the first control process on each architecture. The
[failure receipts](jit-diagnostics/native-samples.json) retain both archive digests,
host details and the absence of a measured pair. No runner permission or kernel setting
was changed. A process-wide profiling timer would mix user and system CPU across
threads and could deliver its signal to another thread. It cannot supply the missing
exclusive user instruction attribution. See the Linux manuals for
[`setitimer`](https://man7.org/linux/man-pages/man2/setitimer.2.html) and
[signal delivery](https://man7.org/linux/man-pages/man7/signal.7.html).

To investigate further, use a native lab host that already permits profiling and
follow the [sampling procedure](../../scripts/qualification/README.md#focused-standard-streaming-checks).
For a completed collection, obtain `libcoreclr.so.dbg` for each recorded Linux image with
`dotnet-symbol`. Verify the archive digest and run
`python3 evidence/dotnet11-qualification/jit-diagnostics/resolve_export.py EXTRACTED fixed PATH_TO_DEBUG_IMAGE`
on Linux. Repeat with `candidate` and its own symbols. The resolver checks GNU build IDs,
converts module file offsets through ELF load segments and accepts only pointers inside
known symbol ranges. The first mapped managed stack frame may be an ancestor of the
sampled instruction. Unresolved frames remain explicit. These user-space observations
exclude kernel time and can miss short-lived threads.

## Native Linux blocks

### Comparison against the agreed limits

Each entry counts missed limits across four candidate comparisons (two references on each of two hosts). Zero means all four met the limit. A dash means that the comparison does not apply or is incomplete. CPU or allocation needs valid identical-copy controls in every block. The other columns show additional checks on ordinary runs. Read the block details before attributing a mixed result.

| Workload | Host | CPU | Bytes | Throughput | Completion p50 | Ready | Peak |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Paced CPU | Arm64 | Control failed | — | — | — | — | — |
| Paced CPU | X64 | 0 | — | 0 | 0 | 0 | 0 |
| Burst CPU | Arm64 | 4 | — | 3 | 3 | 0 | 0 |
| Burst CPU | X64 | 0 | — | 0 | 0 | 0 | 0 |
| Extended paced CPU | Arm64 | 0 | — | 0 | 0 | 0 | 0 |
| Extended burst CPU | Arm64 | Control failed | — | — | — | — | — |
| Extended burst CPU | X64 | 0 | — | 0 | 0 | 0 | 0 |
| Slow reader CPU | Arm64 | 4 | — | 0 | 0 | 0 | 0 |
| Slow reader CPU | X64 | 3 | — | 0 | 0 | 0 | 0 |
| Paced precise | Arm64 | — | 4 | — | — | — | — |
| Paced precise | X64 | — | 4 | — | — | — | — |
| Burst precise | Arm64 | — | 0 | — | — | — | — |
| Burst precise | X64 | — | 0 | — | — | — | — |
| Parser burst CPU | Arm64 | Control failed | — | — | — | — | — |
| Parser burst CPU | X64 | 0 | — | 0† | 0 | 0 | 0 |
| Parser paced CPU | X64 | 4 | — | 0 | 0 | 0 | 0 |
| Parser extended paced CPU | Arm64 | 2 | — | 0 | 0 | 1 | 0 |
| Parser slow reader CPU | Arm64 | 4 | — | 0 | 0 | 0 | 0 |
| Parser slow reader CPU | X64 | 0 | — | 0 | 0 | 0 | 0 |
| Parser paced precise | Arm64 | — | 0 | — | — | — | — |
| Parser paced precise | X64 | — | 0 | — | — | — | — |
| Parser burst precise | Arm64 | — | 0 | — | — | — | — |
| Parser burst precise | X64 | — | 0 | — | — | — | — |
| Combined extended burst CPU | Arm64 | 0 | — | 0 | 0† | 0 | 0 |
| Combined extended burst CPU | X64 | 0 | — | 0 | 0 | 0 | 0 |
| Combined extended paced CPU | X64 | 4 | — | 0 | 0 | 0 | 0 |
| Combined longer burst CPU | Arm64 | 1 | — | 0 | 2 | 0 | 0 |
| Combined paced CPU threads | X64 | 4 | — | 0 | 0 | 0 | 0 |
| Release slow reader CPU threads | Arm64 | 3 | — | 0 | 0 | 0 | 0 |

† At least one identical-copy comparison also missed this secondary limit. Treat the corresponding candidate result as inconclusive.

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
| [Extended paced CPU](https://github.com/nickna/Conduit/actions/runs/47492365129) | Arm64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47492365129/artifacts/15922173194) | 1.0010, 0.9992 | 0.9204, 0.9204 | Pass |
| [Extended paced CPU](https://github.com/nickna/Conduit/actions/runs/47492365129) | Arm64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47492365129/artifacts/15922647073) | 1.0016, 0.9984 | 0.8770, 0.8772 | Pass |
| [Extended burst CPU](https://github.com/nickna/Conduit/actions/runs/47493169949) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47493169949/artifacts/15922046073) | 1.0423, 0.9606 | — | Pass |
| [Extended burst CPU](https://github.com/nickna/Conduit/actions/runs/47493169949) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47493169949/artifacts/15921719197) | 0.9622, 1.0441 | — | Pass |
| [Extended burst CPU](https://github.com/nickna/Conduit/actions/runs/47493169949) | Arm64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47493169949/artifacts/15923042347) | 0.9584, 1.0435 | 1.0677, 1.0888 | Pass |
| [Extended burst CPU](https://github.com/nickna/Conduit/actions/runs/47493169949) | Arm64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47493169949/artifacts/15922952776) | 0.9460, 1.0571 | 0.9619, 1.0269 | Fail |
| [Extended burst CPU](https://github.com/nickna/Conduit/actions/runs/47493169949) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47493169949/artifacts/15922145607) | 0.9940, 1.0060 | — | Pass |
| [Extended burst CPU](https://github.com/nickna/Conduit/actions/runs/47493169949) | X64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47493169949/artifacts/15921878543) | 0.9966, 1.0037 | — | Pass |
| [Extended burst CPU](https://github.com/nickna/Conduit/actions/runs/47493169949) | X64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47493169949/artifacts/15922363996) | 0.9918, 1.0082 | 0.9074, 0.9083 | Pass |
| [Extended burst CPU](https://github.com/nickna/Conduit/actions/runs/47493169949) | X64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47493169949/artifacts/15922957293) | 0.9766, 1.0240 | 0.8905, 0.9115 | Pass |
| [Slow reader CPU](https://github.com/nickna/Conduit/actions/runs/47494234632) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47494234632/artifacts/15923050385) | 1.0067, 0.9934 | — | Pass |
| [Slow reader CPU](https://github.com/nickna/Conduit/actions/runs/47494234632) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47494234632/artifacts/15923065142) | 1.0076, 0.9930 | — | Pass |
| [Slow reader CPU](https://github.com/nickna/Conduit/actions/runs/47494234632) | Arm64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47494234632/artifacts/15923386022) | 1.0174, 0.9829 | 1.1088, 1.1103 | Pass |
| [Slow reader CPU](https://github.com/nickna/Conduit/actions/runs/47494234632) | Arm64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47494234632/artifacts/15922619300) | 0.9642, 1.0372 | 1.0872, 1.0916 | Pass |
| [Slow reader CPU](https://github.com/nickna/Conduit/actions/runs/47494234632) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47494234632/artifacts/15922326268) | 1.0112, 0.9890 | — | Pass |
| [Slow reader CPU](https://github.com/nickna/Conduit/actions/runs/47494234632) | X64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47494234632/artifacts/15922601308) | 0.9980, 1.0022 | — | Pass |
| [Slow reader CPU](https://github.com/nickna/Conduit/actions/runs/47494234632) | X64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47494234632/artifacts/15922528532) | 0.9819, 1.0184 | 1.0346, 1.0537 | Pass |
| [Slow reader CPU](https://github.com/nickna/Conduit/actions/runs/47494234632) | X64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47494234632/artifacts/15923266286) | 0.9912, 1.0089 | 1.1366, 1.1524 | Pass |
| [Paced precise](https://github.com/nickna/Conduit/actions/runs/47494535884) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47494535884/artifacts/15921628974) | 1.0003, 0.9997 | — | Pass |
| [Paced precise](https://github.com/nickna/Conduit/actions/runs/47494535884) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47494535884/artifacts/15922022528) | 1.0001, 0.9999 | — | Pass |
| [Paced precise](https://github.com/nickna/Conduit/actions/runs/47494535884) | Arm64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47494535884/artifacts/15923107414) | 1.0032, 0.9968 | 1.0894, 1.0907 | Pass |
| [Paced precise](https://github.com/nickna/Conduit/actions/runs/47494535884) | Arm64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47494535884/artifacts/15922133362) | 1.0020, 0.9980 | 1.0918, 1.0893 | Pass |
| [Paced precise](https://github.com/nickna/Conduit/actions/runs/47494535884) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47494535884/artifacts/15922860457) | 1.0011, 0.9989 | — | Pass |
| [Paced precise](https://github.com/nickna/Conduit/actions/runs/47494535884) | X64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47494535884/artifacts/15921933162) | 0.9998, 1.0002 | — | Pass |
| [Paced precise](https://github.com/nickna/Conduit/actions/runs/47494535884) | X64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47494535884/artifacts/15922104685) | 1.0006, 0.9994 | 1.0854, 1.0861 | Pass |
| [Paced precise](https://github.com/nickna/Conduit/actions/runs/47494535884) | X64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47494535884/artifacts/15923101483) | 0.9959, 1.0041 | 1.0841, 1.0888 | Pass |
| [Burst precise](https://github.com/nickna/Conduit/actions/runs/47494538497) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47494538497/artifacts/15922236850) | 1.0001, 0.9999 | — | Pass |
| [Burst precise](https://github.com/nickna/Conduit/actions/runs/47494538497) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47494538497/artifacts/15922685384) | 0.9999, 1.0001 | — | Pass |
| [Burst precise](https://github.com/nickna/Conduit/actions/runs/47494538497) | Arm64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47494538497/artifacts/15922993128) | 0.9996, 1.0004 | 1.0015, 1.0018 | Pass |
| [Burst precise](https://github.com/nickna/Conduit/actions/runs/47494538497) | Arm64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47494538497/artifacts/15922777908) | 1.0000, 1.0000 | 1.0017, 1.0017 | Pass |
| [Burst precise](https://github.com/nickna/Conduit/actions/runs/47494538497) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47494538497/artifacts/15921294901) | 1.0001, 0.9999 | — | Pass |
| [Burst precise](https://github.com/nickna/Conduit/actions/runs/47494538497) | X64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47494538497/artifacts/15922072415) | 1.0001, 0.9999 | — | Pass |
| [Burst precise](https://github.com/nickna/Conduit/actions/runs/47494538497) | X64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47494538497/artifacts/15922184029) | 0.9999, 1.0001 | 1.0004, 1.0004 | Pass |
| [Burst precise](https://github.com/nickna/Conduit/actions/runs/47494538497) | X64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47494538497/artifacts/15922523194) | 1.0000, 1.0000 | 1.0008, 1.0009 | Pass |
| [Parser burst CPU](https://github.com/nickna/Conduit/actions/runs/47494748116) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47494748116/artifacts/15922755723) | 0.9700, 1.0323 | — | Pass |
| [Parser burst CPU](https://github.com/nickna/Conduit/actions/runs/47494748116) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47494748116/artifacts/15922860913) | 0.9731, 1.0279 | — | Pass |
| [Parser burst CPU](https://github.com/nickna/Conduit/actions/runs/47494748116) | Arm64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47494748116/artifacts/15923093173) | 1.0056, 0.9947 | 0.8085, 0.7849 | Pass |
| [Parser burst CPU](https://github.com/nickna/Conduit/actions/runs/47494748116) | Arm64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47494748116/artifacts/15923271232) | 1.0501, 0.9523 | 0.8010, 0.7933 | Fail |
| [Parser burst CPU](https://github.com/nickna/Conduit/actions/runs/47494748116) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47494748116/artifacts/15921982915) | 0.9778, 1.0228 | — | Pass |
| [Parser burst CPU](https://github.com/nickna/Conduit/actions/runs/47494748116) | X64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47494748116/artifacts/15922845773) | 1.0217, 0.9796 | — | Pass |
| [Parser burst CPU](https://github.com/nickna/Conduit/actions/runs/47494748116) | X64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47494748116/artifacts/15923385070) | 1.0078, 0.9923 | 0.4422, 0.4387 | Pass |
| [Parser burst CPU](https://github.com/nickna/Conduit/actions/runs/47494748116) | X64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47494748116/artifacts/15922737468) | 0.9607, 1.0410 | 0.4604, 0.4646 | Pass |
| [Parser paced CPU](https://github.com/nickna/Conduit/actions/runs/47494750447) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47494750447/artifacts/15922770438) | 1.0051, 0.9949 | — | Pass |
| [Parser paced CPU](https://github.com/nickna/Conduit/actions/runs/47494750447) | X64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47494750447/artifacts/15922172756) | 1.0188, 0.9816 | — | Pass |
| [Parser paced CPU](https://github.com/nickna/Conduit/actions/runs/47494750447) | X64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47494750447/artifacts/15923196309) | 0.9715, 1.0295 | 1.0673, 1.0895 | Pass |
| [Parser paced CPU](https://github.com/nickna/Conduit/actions/runs/47494750447) | X64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47494750447/artifacts/15921959496) | 0.9753, 1.0254 | 1.1225, 1.1499 | Pass |
| [Parser extended paced CPU](https://github.com/nickna/Conduit/actions/runs/47494753021) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47494753021/artifacts/15922702341) | 1.0030, 0.9970 | — | Pass |
| [Parser extended paced CPU](https://github.com/nickna/Conduit/actions/runs/47494753021) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47494753021/artifacts/15922632316) | 0.9999, 1.0001 | — | Pass |
| [Parser extended paced CPU](https://github.com/nickna/Conduit/actions/runs/47494753021) | Arm64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47494753021/artifacts/15923732164) | 0.9946, 1.0055 | 1.1276, 1.1390 | Pass |
| [Parser extended paced CPU](https://github.com/nickna/Conduit/actions/runs/47494753021) | Arm64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47494753021/artifacts/15923499067) | 0.9824, 1.0180 | 0.9114, 0.9236 | Pass |
| [Parser slow reader CPU](https://github.com/nickna/Conduit/actions/runs/47494755380) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47494755380/artifacts/15923022280) | 1.0310, 0.9700 | — | Pass |
| [Parser slow reader CPU](https://github.com/nickna/Conduit/actions/runs/47494755380) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47494755380/artifacts/15923081221) | 1.0197, 0.9807 | — | Pass |
| [Parser slow reader CPU](https://github.com/nickna/Conduit/actions/runs/47494755380) | Arm64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47494755380/artifacts/15924535293) | 1.0017, 0.9984 | 1.1337, 1.1378 | Pass |
| [Parser slow reader CPU](https://github.com/nickna/Conduit/actions/runs/47494755380) | Arm64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47494755380/artifacts/15924092738) | 0.9915, 1.0086 | 1.0564, 1.0947 | Pass |
| [Parser slow reader CPU](https://github.com/nickna/Conduit/actions/runs/47494755380) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47494755380/artifacts/15922831511) | 1.0037, 0.9963 | — | Pass |
| [Parser slow reader CPU](https://github.com/nickna/Conduit/actions/runs/47494755380) | X64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47494755380/artifacts/15922662729) | 1.0038, 0.9963 | — | Pass |
| [Parser slow reader CPU](https://github.com/nickna/Conduit/actions/runs/47494755380) | X64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47494755380/artifacts/15923528639) | 1.0019, 0.9983 | 1.0299, 1.0167 | Pass |
| [Parser slow reader CPU](https://github.com/nickna/Conduit/actions/runs/47494755380) | X64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47494755380/artifacts/15924236394) | 0.9764, 1.0243 | 0.9961, 1.0226 | Pass |
| [Parser paced precise](https://github.com/nickna/Conduit/actions/runs/47495360329) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47495360329/artifacts/15922806888) | 1.0026, 0.9974 | — | Pass |
| [Parser paced precise](https://github.com/nickna/Conduit/actions/runs/47495360329) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47495360329/artifacts/15922747283) | 1.0026, 0.9974 | — | Pass |
| [Parser paced precise](https://github.com/nickna/Conduit/actions/runs/47495360329) | Arm64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47495360329/artifacts/15923129191) | 0.9964, 1.0036 | 0.8697, 0.8722 | Pass |
| [Parser paced precise](https://github.com/nickna/Conduit/actions/runs/47495360329) | Arm64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47495360329/artifacts/15923004419) | 1.0015, 0.9985 | 0.8792, 0.8778 | Pass |
| [Parser paced precise](https://github.com/nickna/Conduit/actions/runs/47495360329) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47495360329/artifacts/15922881887) | 1.0007, 0.9993 | — | Pass |
| [Parser paced precise](https://github.com/nickna/Conduit/actions/runs/47495360329) | X64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47495360329/artifacts/15922153723) | 0.9977, 1.0023 | — | Pass |
| [Parser paced precise](https://github.com/nickna/Conduit/actions/runs/47495360329) | X64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47495360329/artifacts/15923815279) | 0.9989, 1.0011 | 0.8758, 0.8775 | Pass |
| [Parser paced precise](https://github.com/nickna/Conduit/actions/runs/47495360329) | X64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47495360329/artifacts/15923795343) | 0.9973, 1.0027 | 0.8782, 0.8797 | Pass |
| [Parser burst precise](https://github.com/nickna/Conduit/actions/runs/47495362984) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47495362984/artifacts/15922413164) | 1.0000, 1.0000 | — | Pass |
| [Parser burst precise](https://github.com/nickna/Conduit/actions/runs/47495362984) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47495362984/artifacts/15922537967) | 1.0000, 1.0000 | — | Pass |
| [Parser burst precise](https://github.com/nickna/Conduit/actions/runs/47495362984) | Arm64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47495362984/artifacts/15923657452) | 1.0001, 0.9999 | 0.7167, 0.7164 | Pass |
| [Parser burst precise](https://github.com/nickna/Conduit/actions/runs/47495362984) | Arm64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47495362984/artifacts/15923682041) | 0.9996, 1.0004 | 0.7163, 0.7166 | Pass |
| [Parser burst precise](https://github.com/nickna/Conduit/actions/runs/47495362984) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47495362984/artifacts/15922647584) | 1.0002, 0.9998 | — | Pass |
| [Parser burst precise](https://github.com/nickna/Conduit/actions/runs/47495362984) | X64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47495362984/artifacts/15922208608) | 1.0002, 0.9998 | — | Pass |
| [Parser burst precise](https://github.com/nickna/Conduit/actions/runs/47495362984) | X64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47495362984/artifacts/15923990316) | 0.9997, 1.0003 | 0.7110, 0.7112 | Pass |
| [Parser burst precise](https://github.com/nickna/Conduit/actions/runs/47495362984) | X64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47495362984/artifacts/15922369681) | 0.9998, 1.0002 | 0.7144, 0.7145 | Pass |
| [Combined extended burst CPU](https://github.com/nickna/Conduit/actions/runs/47496086836) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47496086836/artifacts/15923580854) | 1.0473, 0.9640 | — | Pass |
| [Combined extended burst CPU](https://github.com/nickna/Conduit/actions/runs/47496086836) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47496086836/artifacts/15922439197) | 1.0484, 0.9546 | — | Pass |
| [Combined extended burst CPU](https://github.com/nickna/Conduit/actions/runs/47496086836) | Arm64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47496086836/artifacts/15924296613) | 0.9741, 1.0277 | 0.8234, 0.8094 | Pass |
| [Combined extended burst CPU](https://github.com/nickna/Conduit/actions/runs/47496086836) | Arm64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47496086836/artifacts/15924326585) | 1.0229, 0.9782 | 0.8316, 0.8233 | Pass |
| [Combined extended burst CPU](https://github.com/nickna/Conduit/actions/runs/47496086836) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47496086836/artifacts/15923570852) | 0.9978, 1.0023 | — | Pass |
| [Combined extended burst CPU](https://github.com/nickna/Conduit/actions/runs/47496086836) | X64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47496086836/artifacts/15923666124) | 1.0028, 0.9973 | — | Pass |
| [Combined extended burst CPU](https://github.com/nickna/Conduit/actions/runs/47496086836) | X64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47496086836/artifacts/15923759746) | 0.9965, 1.0035 | 0.7261, 0.7300 | Pass |
| [Combined extended burst CPU](https://github.com/nickna/Conduit/actions/runs/47496086836) | X64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47496086836/artifacts/15924211390) | 0.9856, 1.0148 | 0.9269, 0.9425 | Pass |
| [Combined extended paced CPU](https://github.com/nickna/Conduit/actions/runs/47497813522) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47497813522/artifacts/15923692885) | 1.0103, 0.9898 | — | Pass |
| [Combined extended paced CPU](https://github.com/nickna/Conduit/actions/runs/47497813522) | X64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47497813522/artifacts/15923249585) | 1.0046, 0.9955 | — | Pass |
| [Combined extended paced CPU](https://github.com/nickna/Conduit/actions/runs/47497813522) | X64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47497813522/artifacts/15925080251) | 1.0072, 0.9928 | 1.0698, 1.0604 | Pass |
| [Combined extended paced CPU](https://github.com/nickna/Conduit/actions/runs/47497813522) | X64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47497813522/artifacts/15924771827) | 0.9907, 1.0094 | 1.0598, 1.0686 | Pass |
| [Combined longer burst CPU](https://github.com/nickna/Conduit/actions/runs/47497910809) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47497910809/artifacts/15923407832) | 1.0338, 0.9674 | — | Pass |
| [Combined longer burst CPU](https://github.com/nickna/Conduit/actions/runs/47497910809) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47497910809/artifacts/15923472786) | 0.9699, 1.0313 | — | Pass |
| [Combined longer burst CPU](https://github.com/nickna/Conduit/actions/runs/47497910809) | Arm64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47497910809/artifacts/15924585466) | 1.0402, 0.9614 | 0.7418, 0.7127 | Pass |
| [Combined longer burst CPU](https://github.com/nickna/Conduit/actions/runs/47497910809) | Arm64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47497910809/artifacts/15923618164) | 0.9823, 1.0180 | 1.0154, 1.0503 | Pass |
| [Combined paced CPU threads](https://github.com/nickna/Conduit/actions/runs/47498075826) | X64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47498075826/artifacts/15923672438) | 0.9957, 1.0045 | — | Pass |
| [Combined paced CPU threads](https://github.com/nickna/Conduit/actions/runs/47498075826) | X64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47498075826/artifacts/15923527917) | 1.0313, 0.9697 | — | Pass |
| [Combined paced CPU threads](https://github.com/nickna/Conduit/actions/runs/47498075826) | X64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47498075826/artifacts/15924248160) | 1.0072, 0.9930 | 1.0785, 1.0656 | Pass |
| [Combined paced CPU threads](https://github.com/nickna/Conduit/actions/runs/47498075826) | X64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47498075826/artifacts/15924566013) | 1.0128, 0.9874 | 1.1073, 1.0958 | Pass |
| [Release slow reader CPU threads](https://github.com/nickna/Conduit/actions/runs/47500012601) | Arm64 | Control | [1](https://github.com/nickna/Conduit/actions/runs/47500012601/artifacts/15924658521) | 0.9874, 1.0128 | — | Pass |
| [Release slow reader CPU threads](https://github.com/nickna/Conduit/actions/runs/47500012601) | Arm64 | Control | [2](https://github.com/nickna/Conduit/actions/runs/47500012601/artifacts/15924548696) | 1.0026, 0.9974 | — | Pass |
| [Release slow reader CPU threads](https://github.com/nickna/Conduit/actions/runs/47500012601) | Arm64 | Comparison | [1](https://github.com/nickna/Conduit/actions/runs/47500012601/artifacts/15925656900) | 0.9892, 1.0112 | 1.0406, 1.0625 | Pass |
| [Release slow reader CPU threads](https://github.com/nickna/Conduit/actions/runs/47500012601) | Arm64 | Comparison | [2](https://github.com/nickna/Conduit/actions/runs/47500012601/artifacts/15926230428) | 0.9946, 1.0054 | 1.0609, 1.0568 | Pass |

All listed blocks passed wire validation and exact financial replay, including separate warmups and live known-spend drains. Each arm settled 120 requests for 0.00900000 in paced blocks, 144 for 0.01080000 in burst blocks, 336 for 0.02520000 in longer burst windows, 480 for 0.03600000 in extended paced blocks, 576 for 0.04320000 in slow-reader blocks or 2,496 for 0.18720000 in extended burst blocks. No failed response, missing charge or hold was observed in these completed blocks. Historical unresolved holds remain separate.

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
| Extended paced CPU [1](https://github.com/nickna/Conduit/actions/runs/47492365129/artifacts/15922173194) | Arm64 | 1.82, 1.82, 1.79 | 381.15, 377.63, 348.11 | 20.34, 20.75, 22.83 | 2193.78, 2194.79, 2211.91 | 366.75, 355.12, 373.98 |
| Extended paced CPU [2](https://github.com/nickna/Conduit/actions/runs/47492365129/artifacts/15922647073) | Arm64 | 1.83, 1.83, 1.80 | 349.85, 351.54, 307.45 | 17.24, 17.67, 18.82 | 2177.31, 2172.10, 2216.38 | 366.08, 365.39, 354.29 |
| Extended burst CPU [1](https://github.com/nickna/Conduit/actions/runs/47493169949/artifacts/15923042347) | Arm64 | 15.20, 15.01, 14.49 | 147.22, 148.09, 158.33 | 35.47, 37.50, 37.16 | 256.88, 258.60, 264.77 | 390.09, 378.80, 387.29 |
| Extended burst CPU [2](https://github.com/nickna/Conduit/actions/runs/47493169949/artifacts/15922952776) | Arm64 | 14.12, 14.64, 14.45 | 162.78, 157.63, 159.28 | 37.74, 39.62, 39.55 | 274.40, 265.35, 265.10 | 381.92, 384.90, 381.64 |
| Extended burst CPU [1](https://github.com/nickna/Conduit/actions/runs/47493169949/artifacts/15922363996) | X64 | 15.58, 15.61, 16.76 | 125.25, 124.41, 112.93 | 37.79, 39.08, 40.04 | 245.56, 248.38, 230.44 | 372.30, 377.13, 389.49 |
| Extended burst CPU [2](https://github.com/nickna/Conduit/actions/runs/47493169949/artifacts/15922957293) | X64 | 16.93, 16.93, 17.66 | 118.36, 116.35, 105.30 | 35.25, 35.14, 36.11 | 229.83, 227.85, 216.98 | 371.23, 370.38, 378.74 |
| Slow reader CPU [1](https://github.com/nickna/Conduit/actions/runs/47494234632/artifacts/15923386022) | Arm64 | 2.04, 2.04, 2.04 | 130.48, 131.16, 145.39 | 30.46, 29.43, 32.24 | 3920.06, 3905.33, 3908.15 | 393.86, 391.70, 395.63 |
| Slow reader CPU [2](https://github.com/nickna/Conduit/actions/runs/47494234632/artifacts/15922619300) | Arm64 | 2.03, 2.03, 2.02 | 152.63, 151.51, 164.96 | 36.10, 35.65, 41.79 | 3930.82, 3927.92, 3947.23 | 392.13, 385.77, 397.36 |
| Slow reader CPU [1](https://github.com/nickna/Conduit/actions/runs/47494234632/artifacts/15922528532) | X64 | 2.05, 2.06, 2.05 | 121.30, 119.74, 125.96 | 28.02, 26.01, 28.65 | 3900.57, 3871.55, 3889.28 | 380.01, 379.40, 389.87 |
| Slow reader CPU [2](https://github.com/nickna/Conduit/actions/runs/47494234632/artifacts/15923266286) | X64 | 2.06, 2.06, 2.06 | 111.31, 110.08, 126.32 | 26.04, 27.23, 28.43 | 3868.70, 3866.63, 3874.89 | 377.75, 376.30, 387.10 |
| Parser burst CPU [1](https://github.com/nickna/Conduit/actions/runs/47494748116/artifacts/15923093173) | Arm64 | 11.49, 10.92, 12.79 | 186.39, 187.16, 146.91 | 35.37, 37.76, 42.10 | 334.63, 347.38, 285.98 | 314.10, 321.29, 335.23 |
| Parser burst CPU [2](https://github.com/nickna/Conduit/actions/runs/47494748116/artifacts/15923271232) | Arm64 | 4.54, 4.37, 5.26 | 646.83, 675.91, 532.34 | 57.00, 52.88, 55.39 | 848.36, 871.93, 698.10 | 326.13, 326.36, 334.23 |
| Parser burst CPU [1](https://github.com/nickna/Conduit/actions/runs/47494748116/artifacts/15923385070) | X64 | 5.49, 5.64, 8.18 | 476.50, 474.76, 212.39 | 48.98, 50.88, 58.71 | 703.70, 711.34, 441.65 | 315.42, 314.32, 330.14 |
| Parser burst CPU [2](https://github.com/nickna/Conduit/actions/runs/47494748116/artifacts/15922737468) | X64 | 5.65, 5.92, 8.46 | 468.84, 449.78, 209.69 | 47.20, 42.37, 54.67 | 646.82, 670.70, 423.64 | 313.91, 314.21, 329.41 |
| Parser paced CPU [1](https://github.com/nickna/Conduit/actions/runs/47494750447/artifacts/15923196309) | X64 | 1.84, 1.84, 1.81 | 419.18, 396.47, 443.41 | 15.29, 16.36, 17.95 | 2161.38, 2150.78, 2158.54 | 334.68, 334.62, 343.46 |
| Parser paced CPU [2](https://github.com/nickna/Conduit/actions/runs/47494750447/artifacts/15921959496) | X64 | 1.84, 1.84, 1.81 | 405.94, 391.23, 458.20 | 15.15, 14.84, 18.61 | 2147.91, 2144.94, 2156.31 | 333.91, 335.57, 345.25 |
| Parser extended paced CPU [1](https://github.com/nickna/Conduit/actions/runs/47494753021/artifacts/15923732164) | Arm64 | 1.83, 1.83, 1.82 | 158.88, 158.61, 180.91 | 11.45, 10.87, 12.33 | 2189.40, 2186.32, 2192.69 | 356.43, 365.36, 373.50 |
| Parser extended paced CPU [2](https://github.com/nickna/Conduit/actions/runs/47494753021/artifacts/15923499067) | Arm64 | 1.81, 1.81, 1.78 | 380.19, 372.25, 346.96 | 20.68, 20.79, 23.02 | 2197.62, 2193.36, 2236.74 | 365.85, 366.13, 374.29 |
| Parser slow reader CPU [1](https://github.com/nickna/Conduit/actions/runs/47494755380/artifacts/15924535293) | Arm64 | 2.07, 2.07, 2.07 | 81.92, 82.24, 93.13 | 21.36, 21.03, 20.84 | 3848.48, 3869.75, 3854.60 | 391.28, 386.26, 390.14 |
| Parser slow reader CPU [2](https://github.com/nickna/Conduit/actions/runs/47494755380/artifacts/15924092738) | Arm64 | 2.03, 2.04, 2.03 | 141.87, 138.86, 152.30 | 32.43, 31.08, 36.22 | 3931.94, 3932.94, 3925.88 | 383.78, 384.51, 392.99 |
| Parser slow reader CPU [1](https://github.com/nickna/Conduit/actions/runs/47494755380/artifacts/15923528639) | X64 | 2.04, 2.04, 2.04 | 130.30, 130.33, 132.59 | 31.31, 31.69, 32.21 | 3895.41, 3901.01, 3900.67 | 382.79, 377.29, 385.00 |
| Parser slow reader CPU [2](https://github.com/nickna/Conduit/actions/runs/47494755380/artifacts/15924236394) | X64 | 2.01, 2.03, 2.02 | 171.01, 165.66, 168.71 | 33.28, 33.75, 35.44 | 3957.77, 3919.09, 3950.21 | 376.58, 380.06, 383.13 |
| Combined extended burst CPU [1](https://github.com/nickna/Conduit/actions/runs/47496086836/artifacts/15924296613) | Arm64 | 14.29, 14.23, 16.04 | 163.24, 162.03, 132.76 | 38.03, 37.14, 44.36 | 273.20, 277.12, 245.27 | 380.70, 380.01, 402.22 |
| Combined extended burst CPU [2](https://github.com/nickna/Conduit/actions/runs/47496086836/artifacts/15924326585) | Arm64 | 14.22, 13.97, 15.73 | 158.22, 162.80, 137.51 | 40.58, 40.24, 43.73 | 274.50, 278.18, 244.96 | 375.61, 375.11, 397.45 |
| Combined extended burst CPU [1](https://github.com/nickna/Conduit/actions/runs/47496086836/artifacts/15923759746) | X64 | 13.35, 13.22, 15.61 | 156.37, 154.46, 112.96 | 40.57, 41.96, 47.75 | 293.45, 297.90, 246.46 | 373.89, 370.31, 387.22 |
| Combined extended burst CPU [2](https://github.com/nickna/Conduit/actions/runs/47496086836/artifacts/15924211390) | X64 | 18.12, 18.37, 19.89 | 109.99, 107.77, 101.82 | 40.32, 39.42, 38.92 | 217.19, 214.29, 195.70 | 354.88, 355.74, 368.77 |
| Combined extended paced CPU [1](https://github.com/nickna/Conduit/actions/runs/47497813522/artifacts/15925080251) | X64 | 1.86, 1.85, 1.85 | 211.64, 212.62, 226.35 | 14.17, 14.32, 15.99 | 2149.52, 2155.50, 2154.25 | 346.93, 355.47, 355.77 |
| Combined extended paced CPU [2](https://github.com/nickna/Conduit/actions/runs/47497813522/artifacts/15924771827) | X64 | 1.85, 1.86, 1.85 | 208.97, 207.64, 221.28 | 14.39, 13.80, 15.66 | 2149.53, 2145.92, 2153.14 | 355.39, 355.69, 363.43 |
| Combined longer burst CPU [1](https://github.com/nickna/Conduit/actions/runs/47497910809/artifacts/15924585466) | Arm64 | 13.03, 12.85, 15.53 | 185.05, 192.76, 135.29 | 33.17, 35.59, 37.04 | 297.49, 295.54, 244.36 | 325.29, 326.95, 338.30 |
| Combined longer burst CPU [2](https://github.com/nickna/Conduit/actions/runs/47497910809/artifacts/15923618164) | Arm64 | 5.85, 5.90, 5.72 | 516.68, 510.93, 532.40 | 47.09, 47.19, 51.75 | 606.43, 571.67, 683.87 | 328.17, 325.88, 335.41 |
| Combined paced CPU threads [1](https://github.com/nickna/Conduit/actions/runs/47498075826/artifacts/15924248160) | X64 | 1.84, 1.84, 1.81 | 424.09, 435.29, 457.41 | 17.25, 18.17, 18.17 | 2152.96, 2155.29, 2162.20 | 334.96, 333.98, 343.98 |
| Combined paced CPU threads [2](https://github.com/nickna/Conduit/actions/runs/47498075826/artifacts/15924566013) | X64 | 1.84, 1.83, 1.81 | 432.26, 438.73, 473.73 | 17.52, 17.18, 19.60 | 2152.54, 2156.42, 2161.13 | 334.47, 334.52, 343.04 |
| Release slow reader CPU threads [1](https://github.com/nickna/Conduit/actions/runs/47500012601/artifacts/15925656900) | Arm64 | 2.03, 2.03, 2.03 | 150.17, 146.16, 155.91 | 37.35, 35.91, 37.38 | 3950.32, 3938.20, 3929.22 | 394.13, 389.09, 395.16 |
| Release slow reader CPU threads [2](https://github.com/nickna/Conduit/actions/runs/47500012601/artifacts/15926230428) | Arm64 | 2.04, 2.04, 2.04 | 139.95, 139.53, 148.39 | 30.97, 30.92, 33.41 | 3917.09, 3925.06, 3908.19 | 385.25, 385.79, 393.88 |

Extended burst CPU Arm64 block [1](https://github.com/nickna/Conduit/actions/runs/47493169949/artifacts/15923042347) warmups lasted 28.4–30.4 / 27.7–29.0 / 29.1–31.5 seconds (A / B / C, range of six client intervals).

Extended burst CPU Arm64 block [2](https://github.com/nickna/Conduit/actions/runs/47493169949/artifacts/15922952776) warmups lasted 27.8–31.4 / 28.5–30.0 / 29.8–33.2 seconds (A / B / C, range of six client intervals).

Extended burst CPU X64 block [1](https://github.com/nickna/Conduit/actions/runs/47493169949/artifacts/15922363996) warmups lasted 26.9–29.1 / 27.1–28.4 / 28.1–29.2 seconds (A / B / C, range of six client intervals).

Extended burst CPU X64 block [2](https://github.com/nickna/Conduit/actions/runs/47493169949/artifacts/15922957293) warmups lasted 26.5–27.0 / 26.3–27.1 / 26.7–27.5 seconds (A / B / C, range of six client intervals).

Combined extended burst CPU Arm64 block [1](https://github.com/nickna/Conduit/actions/runs/47496086836/artifacts/15924296613) warmups lasted 29.2–30.5 / 28.2–32.5 / 26.9–30.0 seconds (A / B / C, range of six client intervals).

Combined extended burst CPU Arm64 block [2](https://github.com/nickna/Conduit/actions/runs/47496086836/artifacts/15924326585) warmups lasted 29.8–31.7 / 29.5–31.3 / 28.1–29.9 seconds (A / B / C, range of six client intervals).

Combined extended burst CPU X64 block [1](https://github.com/nickna/Conduit/actions/runs/47496086836/artifacts/15923759746) warmups lasted 30.4–32.7 / 31.7–32.6 / 28.5–31.1 seconds (A / B / C, range of six client intervals).

Combined extended burst CPU X64 block [2](https://github.com/nickna/Conduit/actions/runs/47496086836/artifacts/15924211390) warmups lasted 24.6–25.9 / 24.2–25.7 / 23.0–24.2 seconds (A / B / C, range of six client intervals).

### Native thread diagnostic

Each cell gives the median CPU milliseconds per validated stream for A, B and C. The ordinary process window remains the comparison metric. The outer process and tiered compiler thread observations use Linux ticks immediately outside that window. Other threads can compile code and the tiered thread can do other work. Its time is included in the ordinary CPU cost.

| Block | Inner process | Outer process | Tiered thread | Longest combined extra wall interval |
| --- | --- | --- | --- | ---: |
| Combined paced CPU threads X64 [1](https://github.com/nickna/Conduit/actions/runs/47498075826/artifacts/15924248160) | 424.09, 435.29, 457.41 | 424.17, 435.00, 457.50 | 245.00, 258.75, 260.42 | 43.3 ms |
| Combined paced CPU threads X64 [2](https://github.com/nickna/Conduit/actions/runs/47498075826/artifacts/15924566013) | 432.26, 438.73, 473.73 | 432.92, 439.58, 473.75 | 256.25, 260.83, 261.25 | 41.0 ms |
| Release slow reader CPU threads Arm64 [1](https://github.com/nickna/Conduit/actions/runs/47500012601/artifacts/15925656900) | 150.17, 146.16, 155.91 | 150.25, 146.31, 156.00 | 73.69, 72.19, 86.25 | 51.8 ms |
| Release slow reader CPU threads Arm64 [2](https://github.com/nickna/Conduit/actions/runs/47500012601/artifacts/15926230428) | 139.95, 139.53, 148.39 | 140.00, 139.69, 148.50 | 69.75, 69.25, 82.50 | 50.4 ms |

The next table compares C with A and B in that order. Each value is a median of six same-run differences in CPU milliseconds per stream. The inner total determines the usual CPU ratios. For the outer window, subtract each dedicated thread's user and system ticks from the corresponding process ticks to isolate the remaining threads. Independent medians need not add up. These categories cannot identify a method or assign all compilation work to one thread.

| Block | Inner process | Outer process | Tiered thread | Other user CPU | Other system CPU |
| --- | --- | --- | --- | --- | --- |
| Combined paced CPU threads X64 [1](https://github.com/nickna/Conduit/actions/runs/47498075826/artifacts/15924248160) | +33.63, +29.44 | +32.92, +29.58 | +2.92, +2.92 | +52.50, +52.92 | -24.58, -24.17 |
| Combined paced CPU threads X64 [2](https://github.com/nickna/Conduit/actions/runs/47498075826/artifacts/15924566013) | +45.96, +41.39 | +46.25, +41.25 | +5.42, +5.00 | +61.25, +60.00 | -23.75, -25.00 |
| Release slow reader CPU threads Arm64 [1](https://github.com/nickna/Conduit/actions/runs/47500012601/artifacts/15925656900) | +6.13, +9.09 | +6.25, +9.12 | +12.56, +14.06 | +3.69, +4.44 | -9.44, -8.19 |
| Release slow reader CPU threads Arm64 [2](https://github.com/nickna/Conduit/actions/runs/47500012601/artifacts/15926230428) | +8.50, +7.97 | +8.56, +8.06 | +13.06, +13.44 | +4.81, +3.62 | -9.25, -8.88 |

### Allocations

The calibrated precise method below reports median managed bytes per validated stream across six processes per arm. Each job separately demonstrates the omitted bytes and verifies the corrected total against the allocating threads. The compact evidence retains calibration attempts and each endpoint's raw and retired bytes.

| Block | Host | A | B | C |
| --- | --- | ---: | ---: | ---: |
| Paced precise [1](https://github.com/nickna/Conduit/actions/runs/47494535884/artifacts/15923107414) | Arm64 | 7,998,854 | 8,005,779 | 8,731,997 |
| Paced precise [2](https://github.com/nickna/Conduit/actions/runs/47494535884/artifacts/15922133362) | Arm64 | 7,993,763 | 8,020,610 | 8,720,651 |
| Paced precise [1](https://github.com/nickna/Conduit/actions/runs/47494535884/artifacts/15922104685) | X64 | 8,008,942 | 8,010,094 | 8,698,988 |
| Paced precise [2](https://github.com/nickna/Conduit/actions/runs/47494535884/artifacts/15923101483) | X64 | 8,025,769 | 7,994,663 | 8,702,296 |
| Burst precise [1](https://github.com/nickna/Conduit/actions/runs/47494538497/artifacts/15922993128) | Arm64 | 60,251,492 | 60,233,431 | 60,346,187 |
| Burst precise [2](https://github.com/nickna/Conduit/actions/runs/47494538497/artifacts/15922777908) | Arm64 | 60,224,311 | 60,232,798 | 60,327,702 |
| Burst precise [1](https://github.com/nickna/Conduit/actions/runs/47494538497/artifacts/15922184029) | X64 | 59,950,030 | 59,950,574 | 59,972,990 |
| Burst precise [2](https://github.com/nickna/Conduit/actions/runs/47494538497/artifacts/15922523194) | X64 | 60,231,359 | 60,222,581 | 60,287,320 |
| Parser paced precise [1](https://github.com/nickna/Conduit/actions/runs/47495360329/artifacts/15923129191) | Arm64 | 8,016,585 | 7,982,900 | 6,974,576 |
| Parser paced precise [2](https://github.com/nickna/Conduit/actions/runs/47495360329/artifacts/15923004419) | Arm64 | 8,009,022 | 8,011,894 | 7,032,624 |
| Parser paced precise [1](https://github.com/nickna/Conduit/actions/runs/47495360329/artifacts/15923815279) | X64 | 7,982,408 | 7,984,069 | 6,998,632 |
| Parser paced precise [2](https://github.com/nickna/Conduit/actions/runs/47495360329/artifacts/15923795343) | X64 | 8,012,278 | 7,996,254 | 7,024,457 |
| Parser burst precise [1](https://github.com/nickna/Conduit/actions/runs/47495362984/artifacts/15923657452) | Arm64 | 60,235,390 | 60,240,116 | 43,164,830 |
| Parser burst precise [2](https://github.com/nickna/Conduit/actions/runs/47495362984/artifacts/15923682041) | Arm64 | 60,240,207 | 60,234,940 | 43,153,583 |
| Parser burst precise [1](https://github.com/nickna/Conduit/actions/runs/47495362984/artifacts/15923990316) | X64 | 60,238,692 | 60,223,711 | 42,836,119 |
| Parser burst precise [2](https://github.com/nickna/Conduit/actions/runs/47495362984/artifacts/15922369681) | X64 | 59,950,370 | 59,941,251 | 42,824,361 |

Calibration covers every listed precise block, including controls. The largest discrepancy compares the restored total with independently counted thread bytes over **all** calibration attempts. The final column counts .NET 10 service windows whose inactive contribution changed. A zero change is possible even when the active heap count changed during the interval.

| Host | Calibrations | Attempts per job | Largest discrepancy | Windows with changed contribution |
| --- | ---: | ---: | ---: | ---: |
| X64 | 16 | 1–11 | 0.00055% | 0/192 |
| Arm64 | 16 | 2–8 | 0.00082% | 0/192 |

In X64 paced precise stream-control block [1](https://github.com/nickna/Conduit/actions/runs/47494535884/artifacts/15922860457), the final calibration attempt reported -1,628,968,528 raw bytes and 2,251,816,032 restored bytes. The allocating threads counted 2,251,812,304 bytes.

In Arm64 paced precise stream-control block [1](https://github.com/nickna/Conduit/actions/runs/47494535884/artifacts/15921628974), the final calibration attempt reported 636,076,808 raw bytes and 2,251,820,960 restored bytes. The allocating threads counted 2,251,817,232 bytes.

Only the independent callback counter is used below. Each column gives the median profiled managed bytes per validated stream across six fresh processes. The last column gives the largest observed absolute difference from the .NET 11 precise process delta in any candidate window.

| Block | Host | A | B | C | Largest difference |
| --- | --- | ---: | ---: | ---: | ---: |
| Burst callbacks [1](https://github.com/nickna/Conduit/actions/runs/47491952176/artifacts/15921887602) | Arm64 | 60,201,251 | 60,209,498 | 60,320,038 | 0.074% |
| Burst callbacks [2](https://github.com/nickna/Conduit/actions/runs/47491952176/artifacts/15921124949) | Arm64 | 60,199,718 | 60,209,270 | 60,311,323 | 0.073% |
| Burst callbacks [1](https://github.com/nickna/Conduit/actions/runs/47491952176/artifacts/15921945165) | X64 | 59,914,211 | 59,922,602 | 59,938,612 | 0.072% |
| Burst callbacks [2](https://github.com/nickna/Conduit/actions/runs/47491952176/artifacts/15920883991) | X64 | 59,926,580 | 59,932,028 | 59,940,478 | 0.072% |

## Local method check

### CPU during short paced windows

The [six local sequences](jit-diagnostics/paced.json) used the same published builds as
the local JIT investigation. Each fresh WSL2 Gateway processed eight warmups followed
by four consecutive 12-request paced batches. Read the Linux process and persistent
tiered compilation thread user and system ticks around each client. Across all six
processes that thread consumed **41–61%** of CPU in batch 1 and **7–12%** in batch 4.
Batch 3 also had substantial compilation activity. The cost did not decline uniformly.
Each process passed the live drain with 56 logged requests and an exact 0.00420000 debit.

Host variability was large. Even the two .NET 10 processes used 2.95 and 4.95 CPU
seconds in batch 1. These observations identify a possible contributor to early CPU
cost. They cannot attribute the difference on the hosted Xeons or waive a missed limit.

For reproduction, follow the [local launch instructions](dotnet11-jit-diagnostics.md#reproduction)
and run `taskset -c 8-11 bash "$lab/run.sh" "$work" fixed 4 paced "$out/fixed"`.
Repeat with the corresponding `candidate` published inputs. Use fresh output paths in
the recorded order (fixed, parser, original, original, parser, fixed). The replay helper
retains the selected task counters in JSON. Verify a stable thread ID and creation tick,
then divide the difference in user plus system ticks by the recorded ticks per second.

### Identical-copy checks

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

The follow-up `paced48` quadrupled warmup and measured request counts. It preserved the
original concurrency, provider pacing, default GC, six repetitions and 5% threshold.
Both independent controls and both comparison controls passed on ARM64. Before the parser
change, CPU ratios were 0.9204/0.9204 and 0.8770/0.8772. This supports the longer-window
comparison. The short-window ARM64 result remains unqualified.

### Variation after 320 warmups

Both initial ARM64 extended burst controls passed before the parser change, though the
larger directional ratios were already 1.0423 and 1.0441. In the second
[comparison block](https://github.com/nickna/Conduit/actions/runs/47493169949/artifacts/15922952776),
A/B reached **1.0571**. The identical copies also crossed the throughput and completion
p50 limits. A consumed more CPU in four pairs, including instances where it ran first and
where it ran last. Across both copies CPU ranged from 147 to 185 ms per stream and
validated throughput ranged from 12.82 to 15.17 streams/s on the same Neoverse-N2 host.
Warmup took 27.8–31.4 seconds for the copies. The fixed warmup and balanced ordering
left substantial variation. No single cause follows from these measurements. Keep the
short-window miss and repeat the full independent controls for the changed application.

## Other release considerations

The [wider matrix](dotnet11-runtime-matrix.md) covers Admin, additional Gateway cases
and constrained receive buffers. Its large transfers with a 64 KiB receive buffer use
a different workload from the 1,000-chunk slow reader above. Keep both results when
estimating CPU headroom. See the [release decision](managed-release.md) for how these
measurements, the pricing review and the packaged rehearsals affect rollout.
