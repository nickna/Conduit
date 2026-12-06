# Neoverse-V3 with a private key for the read pool

**All 43 decisions fell within their limits on Neoverse-V3, with valid
identical-copy controls.** This includes CPU for Responses SSE and
both tools cases. The completed replacement study used four independent
V3 hosts. The interrupted first study produced no usable performance
measurements.

The [mixed traffic run](https://github.com/nickna/Conduit/actions/runs/47605007914)
tests the managed Linux [Gateway candidate](https://github.com/nickna/Conduit/commit/4f333a6d6886411af1243c46863d04d9b4b26c32)
with pooled EF contexts for detached spend reads, the combined provider
and credential read, dynamic PGO
disabled and a Prometheus filter excluding the async profiler event source.
The reference is [Responses-corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097).
SDK and runtime versions are 11.0.100 / 11.0.0 and 10.0.404 / 10.0.15.
Other changes between the two builds include the EF spend projection.
This comparison cannot isolate a single cause. It exercises the online
request catalog. The separate batch paths and migration rollback require
their own evidence.

See the [current matrix](dotnet11-isolated-matrix.md),
[ordinary mixed run](dotnet11-isolated-mixed.md),
[earlier V3 comparison](dotnet11-pooled-mixed-v3.md)
and [release decision](managed-release.md). No exception is granted here.

## Incomplete first study

The [first dispatch](https://github.com/nickna/Conduit/actions/runs/47598501249)
used this checkout and the same limits. Three N2 assignments stopped
before measurement. One V3 control entered measurement, but GitHub
[reported lost runner communication](https://github.com/nickna/Conduit/actions/runs/47598501249/job/145921180079).
Its upload step never ran. The annotation does not establish a cause.
No measured block archive survived, no comparison ran and the study
provides no usable performance result. The index retains the annotation,
job histories and all four verified receipts under `incompleteStudy`.

| Attempt | Control block | Observed model | Job | Assignment ZIP |
| ---: | ---: | --- | --- | --- |
| 1 | 1 | Neoverse-N2 | [no measurement](https://github.com/nickna/Conduit/actions/runs/47598501249/job/145921080509) | [receipt](https://github.com/nickna/Conduit/actions/runs/47598501249/artifacts/15966106939) |
| 1 | 2 | Neoverse-N2 | [no measurement](https://github.com/nickna/Conduit/actions/runs/47598501249/job/145921080798) | [receipt](https://github.com/nickna/Conduit/actions/runs/47598501249/artifacts/15966291808) |
| 2 | 1 | Neoverse-V3 | [lost runner during measurement](https://github.com/nickna/Conduit/actions/runs/47598501249/job/145921180079) | [receipt](https://github.com/nickna/Conduit/actions/runs/47598501249/artifacts/15966212995) |
| 2 | 2 | Neoverse-N2 | [no measurement](https://github.com/nickna/Conduit/actions/runs/47598501249/job/145921180281) | [receipt](https://github.com/nickna/Conduit/actions/runs/47598501249/artifacts/15965423730) |

## Replacement study assignments

The replacement started both controls afresh. All measurements and
decisions below belong to this independent run.

The [processor check](https://github.com/nickna/Conduit/blob/4f333a6d6886411af1243c46863d04d9b4b26c32/scripts/qualification/check_processor.py)
requires native ARM64 and exactly one observed model, Neoverse-V3.
It runs before SDK setup, tests and measurement. GitHub marks mismatches
as failed jobs. The table retains every assignment across attempts.
We verified each receipt against GitHub's ZIP digest and step history.
For measured jobs we also matched the processor identification in the
bound topology. GitHub can show a retained success under a fresh job
link on retry. The index maps these links back to the original when
runner, start and end times, steps, checkout and outcome match. Each
actual assignment appears once below. Both independent control jobs
finished before either comparison started. No measured job was discarded.

| Attempt | Phase | Block | Observed model | Job | Assignment ZIP |
| ---: | --- | ---: | --- | --- | --- |
| 1 | control | 1 | Neoverse-V3 | [measured](https://github.com/nickna/Conduit/actions/runs/47605007914/job/145941524684) | [receipt](https://github.com/nickna/Conduit/actions/runs/47605007914/artifacts/15969295185) |
| 1 | control | 2 | Neoverse-N2 | [no measurement](https://github.com/nickna/Conduit/actions/runs/47605007914/job/145941524831) | [receipt](https://github.com/nickna/Conduit/actions/runs/47605007914/artifacts/15969220242) |
| 2 | control | 2 | Neoverse-N2 | [no measurement](https://github.com/nickna/Conduit/actions/runs/47605007914/job/145949187149) | [receipt](https://github.com/nickna/Conduit/actions/runs/47605007914/artifacts/15969781690) |
| 3 | control | 2 | Neoverse-N2 | [no measurement](https://github.com/nickna/Conduit/actions/runs/47605007914/job/145949351093) | [receipt](https://github.com/nickna/Conduit/actions/runs/47605007914/artifacts/15970290032) |
| 4 | comparison | 1 | Neoverse-N2 | [no measurement](https://github.com/nickna/Conduit/actions/runs/47605007914/job/145957496753) | [receipt](https://github.com/nickna/Conduit/actions/runs/47605007914/artifacts/15970637968) |
| 4 | comparison | 2 | Neoverse-N2 | [no measurement](https://github.com/nickna/Conduit/actions/runs/47605007914/job/145957496732) | [receipt](https://github.com/nickna/Conduit/actions/runs/47605007914/artifacts/15971145862) |
| 4 | control | 2 | Neoverse-V3 | [measured](https://github.com/nickna/Conduit/actions/runs/47605007914/job/145949525336) | [receipt](https://github.com/nickna/Conduit/actions/runs/47605007914/artifacts/15970360082) |
| 5 | comparison | 1 | Neoverse-N2 | [no measurement](https://github.com/nickna/Conduit/actions/runs/47605007914/job/145957801549) | [receipt](https://github.com/nickna/Conduit/actions/runs/47605007914/artifacts/15970304738) |
| 5 | comparison | 2 | Neoverse-V3 | [measured](https://github.com/nickna/Conduit/actions/runs/47605007914/job/145957801620) | [receipt](https://github.com/nickna/Conduit/actions/runs/47605007914/artifacts/15970818585) |
| 6 | comparison | 1 | Neoverse-N2 | [no measurement](https://github.com/nickna/Conduit/actions/runs/47605007914/job/145968581443) | [receipt](https://github.com/nickna/Conduit/actions/runs/47605007914/artifacts/15972551516) |
| 7 | comparison | 1 | Neoverse-V3 | [measured](https://github.com/nickna/Conduit/actions/runs/47605007914/job/145968753598) | [receipt](https://github.com/nickna/Conduit/actions/runs/47605007914/artifacts/15972601506) |

## Primary result

The [protocol](../../scripts/qualification/README.md) selects validated
Chat JSON requests/s. Each host runs two byte-identical copies of the
reference, called fixed and copy. Only the comparison hosts also run the
candidate. Each ratio below is the median of twelve paired ratios on that host.
Both reference directions must be at most 1.05 on each host. The candidate
must reach at least 0.95 against each copy on both comparison hosts.

| Target | Host job | CPU model | Copy / fixed | Fixed / copy | Candidate / fixed | Candidate / copy |
| --- | --- | --- | ---: | ---: | ---: | ---: |
| ARM64 | [control 1](https://github.com/nickna/Conduit/actions/runs/47605007914/job/145941524684) | Neoverse-V3 | 1.0034 | 0.9966 | — | — |
| ARM64 | [control 2](https://github.com/nickna/Conduit/actions/runs/47605007914/job/145949525336) | Neoverse-V3 | 1.0029 | 0.9971 | — | — |
| ARM64 | [comparison 1](https://github.com/nickna/Conduit/actions/runs/47605007914/job/145968753598) | Neoverse-V3 | 0.9944 | 1.0056 | 1.1067 | 1.1253 |
| ARM64 | [comparison 2](https://github.com/nickna/Conduit/actions/runs/47605007914/job/145957801620) | Neoverse-V3 | 1.0027 | 0.9973 | 1.1192 | 1.1136 |

Across seven attempts, seven N2 assignments stopped before measurement
and four V3 assignments were measured. Chat rate improved by 10.7–12.5%
against both copies on both comparison hosts. The largest primary control
ratio was 1.0056.

## Comparison with the preceding V3 run

The [earlier V3 study](dotnet11-pooled-mixed-v3.md) used the same reference,
selection rule and 12 rotations. The product now registers the EF read
pool under a private key. This prevents an embedding host's unkeyed pool
from redirecting reads to another database. Each study used separate
hosts. Keep the decisions independent.

Each candidate Gateway publication contained 120 files. Its runtime
configuration matched the previous V3 study byte for byte, including
disabled dynamic PGO. Both new publications differ from the earlier
comparison host 1 in 30 file hashes. The index records the changed
paths and hashes. Among non-documentation files under Services and
Shared, only the read factory registration source changed.

Each cell spans four candidate/reference medians. The table includes
all rates and CPU measurements plus any other metric that lacked a
clear result within limits in either study.

| Target | Case | Metric | Earlier V3 | Private key on V3 |
| --- | --- | --- | --- | --- |
| ARM64 | chat-json | Rate | 1.1032 to 1.1513, within | 1.1067 to 1.1253, within |
| ARM64 | chat-json | CPU | 0.8417 to 0.8741, within | 0.8524 to 0.8715, within |
| ARM64 | chat-json | p99 | 0.9420 to 1.0378, control failed | 0.9737 to 1.0394, within |
| ARM64 | standard-short | Rate | 1.0363 to 1.0515, within | 1.0264 to 1.0312, within |
| ARM64 | standard-short | CPU | 0.9198 to 0.9521, within | 0.9118 to 1.0124, within |
| ARM64 | enhanced-short | Rate | 1.0161 to 1.0576, within | 1.0277 to 1.0377, within |
| ARM64 | enhanced-short | CPU | 0.8136 to 0.8662, within | 0.8475 to 0.9262, within |
| ARM64 | standard-tools | Rate | 1.0256 to 1.0526, within | 1.0255 to 1.0386, within |
| ARM64 | standard-tools | CPU | 0.9247 to 0.9853, within | 0.9778 to 0.9973, within |
| ARM64 | standard-tools | p99 | 0.9229 to 1.0520, mixed | 0.9705 to 1.0027, within |
| ARM64 | enhanced-tools | Rate | 1.0435 to 1.0553, within | 1.0265 to 1.0328, within |
| ARM64 | enhanced-tools | CPU | 0.9477 to 0.9720, within | 0.9780 to 1.0160, within |
| ARM64 | responses-json | Rate | 1.1463 to 1.1634, within | 1.1274 to 1.1497, within |
| ARM64 | responses-json | CPU | 0.8074 to 0.8461, within | 0.8145 to 0.8310, within |
| ARM64 | responses-json | p99 | 0.9261 to 0.9767, control failed | 0.9234 to 0.9890, within |
| ARM64 | responses-sse | Rate | 1.0319 to 1.0587, within | 1.0292 to 1.0428, within |
| ARM64 | responses-sse | CPU | 0.9291 to 0.9810, within | 0.9814 to 1.0189, within |

## Why process history matters

Each fresh Gateway serves seven cases before exit. Four clients issue
100 warmups and 1,000 measured requests per case. Each arm uses 12 fresh
Gateways per host. The first case advances one
place in catalog order through six rotations. The next six repeat these
case orders with the list of launch permutations reversed. Each arm
appears equally often in each launch slot within a cycle. All decisions
use the 12 pairs on each host together.

Chat JSON appears in positions 1, 7, 6, 5, 4 and 3. The process has served
100 requests before measurement at position 1, 2,300 at position 3 and
3,400–6,700 at positions 4–7. The table describes these positions.
Only the full set of 12 rotations has a decision rule. Higher CPU
means more process CPU per validated request.

| Target | Host | Copy | Cycle | Rate 1 | Rate 3 | Rate 4–7 | CPU 1 | CPU 3 | CPU 4–7 |
| --- | ---: | --- | ---: | ---: | ---: | --- | ---: | ---: | --- |
| ARM64 | 1 | fixed | 1 | 1.3457 | 1.2844 | 1.0860 to 1.1308 | 0.6523 | 0.6283 | 0.8399 to 0.9105 |
| ARM64 | 1 | fixed | 2 | 1.3097 | 1.2794 | 1.0923 to 1.1130 | 0.6440 | 0.6331 | 0.8497 to 0.9142 |
| ARM64 | 1 | copy | 1 | 1.3728 | 1.2493 | 1.0381 to 1.1364 | 0.6238 | 0.6508 | 0.8088 to 0.9408 |
| ARM64 | 1 | copy | 2 | 1.3179 | 1.2991 | 1.0995 to 1.1578 | 0.6353 | 0.6123 | 0.8171 to 0.9170 |
| ARM64 | 2 | fixed | 1 | 1.3798 | 1.2654 | 1.0748 to 1.1207 | 0.6168 | 0.6344 | 0.8300 to 0.9006 |
| ARM64 | 2 | fixed | 2 | 1.3637 | 1.3123 | 1.0481 to 1.1328 | 0.6365 | 0.6080 | 0.8408 to 0.9244 |
| ARM64 | 2 | copy | 1 | 1.3115 | 1.3059 | 1.0577 to 1.1353 | 0.6519 | 0.6228 | 0.8404 to 0.9315 |
| ARM64 | 2 | copy | 2 | 1.3352 | 1.2821 | 1.0876 to 1.1372 | 0.6576 | 0.6062 | 0.8237 to 0.9165 |

Chat gained throughput in every listed pair. At position 1 the rate
ratios were 1.3097–1.3798. After 3,400 or more earlier requests the
gains were smaller, 1.0381–1.1578. Every Chat pair used less CPU.

Streaming CPU followed a different pattern. At positions 4–7,
Responses SSE used 2.5–4.5% more CPU, standard tools 0.2–3.0% more
and enhanced tools 0.6–3.2% more. All three had used less CPU at
positions 1–3. These later medians warrant staging checks on sustained
traffic, particularly for Responses SSE. They remain below the late
8.5–9.2% Responses SSE excess on the integrated V3 build without
pooled spend reads. Position subsets have no separate decision rule.

Earlier provider trials raised questions about CPU on ARM64. For tools and
Responses SSE, split the observations by process position to see what
the full median combines. Each cell spans two descriptive medians, one
against each copy on that host. Positions 1–3 have at most 2,300 earlier
requests and positions 4–7 have at least 3,400. Each case visits six of
the seven positions twice. These subsets have no separate control or
decision rule.

| Target | Host | Case | CPU 1–3 | CPU 4–7 | Rate 1–3 | Rate 4–7 |
| --- | ---: | --- | --- | --- | --- | --- |
| ARM64 | 1 | standard-tools | 0.7196 to 0.7272 | 1.0254 to 1.0302 | 1.0865 to 1.1008 | 1.0213 to 1.0230 |
| ARM64 | 1 | enhanced-tools | 0.7226 to 0.7303 | 1.0288 to 1.0323 | 1.0876 to 1.0945 | 1.0195 to 1.0200 |
| ARM64 | 1 | responses-sse | 0.6891 to 0.6978 | 1.0299 to 1.0323 | 1.1143 to 1.1173 | 1.0215 to 1.0284 |
| ARM64 | 2 | standard-tools | 0.6935 to 0.7018 | 1.0017 to 1.0243 | 1.0779 to 1.0903 | 1.0156 to 1.0194 |
| ARM64 | 2 | enhanced-tools | 0.7283 to 0.7337 | 1.0062 to 1.0153 | 1.0648 to 1.0961 | 1.0144 to 1.0233 |
| ARM64 | 2 | responses-sse | 0.7081 to 0.7163 | 1.0248 to 1.0454 | 1.1160 to 1.1236 | 1.0229 to 1.0378 |

Order, prior traffic and elapsed time change together. Two first-position
observations per arm on each host cannot establish a cold-start distribution.
CPU covers the complete measured server window, including client startup,
observation and background activity. The index also records durations and
descriptive timing for the first and last 250 requests sorted by start time.
It cannot split server CPU within a case.

## Neoverse-V3 CPU across builds

Each row covers a single V3 comparison host. The ranges span its two
full-rotation CPU ratios against the same corrected .NET 10 reference
build. The number in the study name gives rotations per arm. The 1.05
CPU limit applies to each ratio. A failed copy control anywhere in that
study leaves the metric undecided. Each study still uses all its ARM64
hosts for the decision. These rows help assess capacity on V3 specifically.

| Study | Host | Standard tools | Enhanced tools | Responses SSE |
| --- | ---: | --- | --- | --- |
| [Provider, PGO off, six](dotnet11-provider-mixed.md) | [1](https://github.com/nickna/Conduit/actions/runs/47538594045/job/145738425497) | 1.0795–1.0801 (control failed) | 1.1110–1.1230 | 1.0801–1.0842 |
| [Provider, PGO off, twelve](dotnet11-provider-mixed-extended.md) | [2](https://github.com/nickna/Conduit/actions/runs/47544454593/job/145763788872) | 1.0456–1.0505 | 1.0348–1.0398 | 1.0539–1.0582 |
| [300-call threshold, six](dotnet11-mixed-tiering.md) | [2](https://github.com/nickna/Conduit/actions/runs/47542628064/job/145750955788) | 0.9707–1.0151 | 0.9891–1.0045 | 1.0415–1.0469 |
| [Filtered, default PGO, six](dotnet11-scrape-mixed.md) | [2](https://github.com/nickna/Conduit/actions/runs/47553759262/job/145786098382) | 0.9506–0.9592 | 0.9280–0.9342 | 0.9837–0.9942 |
| [Integrated, PGO off, twelve](dotnet11-integrated-mixed.md) | [1](https://github.com/nickna/Conduit/actions/runs/47572185122/job/145849867237) | 1.0442–1.0564 | 1.0037–1.0115 | 1.0663–1.0741 |
| [Pooled, PGO off, twelve](dotnet11-pooled-mixed-v3.md) | [1](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145901830479) | 0.9247–0.9544 | 0.9553–0.9600 | 0.9722–0.9810 |
| [Pooled, PGO off, twelve](dotnet11-pooled-mixed-v3.md) | [2](https://github.com/nickna/Conduit/actions/runs/47585807803/job/145920653520) | 0.9637–0.9853 | 0.9477–0.9720 | 0.9291–0.9613 |
| Private pool key, PGO off, twelve | [1](https://github.com/nickna/Conduit/actions/runs/47605007914/job/145968753598) | 0.9873–0.9973 | 1.0067–1.0160 | 1.0185–1.0189 |
| Private pool key, PGO off, twelve | [2](https://github.com/nickna/Conduit/actions/runs/47605007914/job/145957801620) | 0.9778–0.9881 | 0.9780–0.9969 | 0.9814–0.9998 |

All six Responses SSE CPU ratios on three earlier V3 comparison hosts
without pooled spend reads exceeded 1.05. On the preceding pooled build
the range was 0.9291–0.9810. Here the four ratios were 0.9814–1.0189,
or −0.128 to +0.129 CPU ms per validated request. Standard tools stayed
within 0.9778–0.9973 and enhanced tools within 0.9780–1.0160. This
replicates the pooled build's CPU result with the private key in place.
It establishes the specified 5% bound for this protocol. The separate
builds and hosts do not establish a causal estimate for the key change.

The earlier filtered studies with PGO off ran their candidate comparisons
only on Neoverse-N2. Hosts, builds and process histories differ across
studies. These observations cannot isolate a runtime setting or predict
production utilization.

## Decisions by metric

ARM64 has 42 case metrics and one process readiness metric. Check
the 1.05 two-way copy limit separately for each metric. A failed control
leaves that metric undecided even when all candidate results point in one
direction. With valid controls, four in bounds means **Within**, four outside
means **Miss**, and any split is **Mixed**. A missing comparison leaves the
decision open. Controls and CPU models from one job cannot qualify another.

| Target | Within | Miss | Mixed | Control failed | No comparison |
| --- | ---: | ---: | ---: | ---: | ---: |
| ARM64 | 43 | 0 | 0 | 0 | 0 |

The three previously open V3 p99 checks now have valid controls and
are within limits. Standard tools p99 changed by −1.23 to +0.106 ms,
Chat by −0.607 to +0.888 ms and Responses JSON by −2.23 to −0.250 ms.
These V3 results do not change the two N2 p99 splits in the ordinary
study. Readiness and sampled peak working set were also within limits
on the selected V3 hosts. Managed allocation remains outside this
protocol.

Rate must reach 0.95 of reference. CPU must stay within 1.05 and sampled
peak working set within 1.10. Allow the larger of 5% or 2 ms for completion
percentiles and 10% or 50 ms for readiness. For these timing checks divide
by the allowed value within each pair before taking the median. Bounds use
unrounded values.

The tables show the largest control ratio, then ranges of candidate ratios
and signed differences across both copies and comparison hosts. Differences
are paired medians in requests/s, CPU ms per validated request, MiB for peak
and ms for completion or readiness. Treat values with invalid controls as
descriptive. First content remains descriptive. These runs cannot qualify
managed allocation.

<details>
<summary>ARM64 measurements</summary>

| Case | Metric | Max control | Candidate ratio | Difference | Decision |
| --- | --- | ---: | --- | --- | --- |
| chat-json | Rate | 1.0056 | 1.1067 to 1.1253 | +39.7 to +45.6 | Within |
| chat-json | CPU | 1.0160 | 0.8524 to 0.8715 | -0.662 to -0.56 | Within |
| chat-json | Peak | 1.0102 | 0.9774 to 1.0113 | -8.29 to +3.91 | Within |
| chat-json | p50 | 1.0081 | 0.8789 to 0.8976 | -1.24 to -1.03 | Within |
| chat-json | p95 | 1.0138 | 0.8792 to 0.8992 | -1.82 to -1.5 | Within |
| chat-json | p99 | 1.0476 | 0.9737 to 1.0394 | -0.607 to +0.888 | Within |
| standard-short | Rate | 1.0122 | 1.0264 to 1.0312 | +3.64 to +4.26 | Within |
| standard-short | CPU | 1.0137 | 0.9118 to 1.0124 | -0.651 to +0.0855 | Within |
| standard-short | Peak | 1.0272 | 0.9837 to 1.0182 | -6 to +6.38 | Within |
| standard-short | p50 | 1.0094 | 0.9737 to 0.9775 | -0.752 to -0.648 | Within |
| standard-short | p95 | 1.0076 | 0.9475 to 0.9633 | -1.73 to -1.19 | Within |
| standard-short | p99 | 1.0294 | 0.9716 to 1.0242 | -1.16 to +0.919 | Within |
| enhanced-short | Rate | 1.0092 | 1.0277 to 1.0377 | +3.77 to +5.12 | Within |
| enhanced-short | CPU | 1.0257 | 0.8475 to 0.9262 | -1.31 to -0.67 | Within |
| enhanced-short | Peak | 1.0095 | 0.9805 to 0.9904 | -7.15 to -3.52 | Within |
| enhanced-short | p50 | 1.0099 | 0.9674 to 0.9716 | -0.938 to -0.814 | Within |
| enhanced-short | p95 | 1.0221 | 0.9210 to 0.9473 | -2.75 to -1.72 | Within |
| enhanced-short | p99 | 1.0251 | 0.9436 to 0.9803 | -2.44 to -0.826 | Within |
| standard-tools | Rate | 1.0081 | 1.0255 to 1.0386 | +3.48 to +5.15 | Within |
| standard-tools | CPU | 1.0128 | 0.9778 to 0.9973 | -0.156 to -0.0193 | Within |
| standard-tools | Peak | 1.0111 | 0.9586 to 0.9798 | -15.2 to -7.02 | Within |
| standard-tools | p50 | 1.0063 | 0.9649 to 0.9769 | -1.03 to -0.66 | Within |
| standard-tools | p95 | 1.0124 | 0.9478 to 0.9640 | -1.75 to -1.15 | Within |
| standard-tools | p99 | 1.0249 | 0.9705 to 1.0027 | -1.23 to +0.106 | Within |
| enhanced-tools | Rate | 1.0120 | 1.0265 to 1.0328 | +3.64 to +4.47 | Within |
| enhanced-tools | CPU | 1.0130 | 0.9780 to 1.0160 | -0.153 to +0.111 | Within |
| enhanced-tools | Peak | 1.0329 | 0.9741 to 1.0128 | -9.46 to +4.49 | Within |
| enhanced-tools | p50 | 1.0090 | 0.9704 to 0.9761 | -0.848 to -0.683 | Within |
| enhanced-tools | p95 | 1.0239 | 0.9477 to 0.9663 | -1.72 to -1.07 | Within |
| enhanced-tools | p99 | 1.0309 | 0.9900 to 1.0172 | -0.395 to +0.667 | Within |
| responses-json | Rate | 1.0116 | 1.1274 to 1.1497 | +47.9 to +55.1 | Within |
| responses-json | CPU | 1.0178 | 0.8145 to 0.8310 | -0.852 to -0.761 | Within |
| responses-json | Peak | 1.0042 | 0.9926 to 1.0053 | -2.75 to +1.92 | Within |
| responses-json | p50 | 1.0158 | 0.8658 to 0.8806 | -1.35 to -1.18 | Within |
| responses-json | p95 | 1.0242 | 0.8487 to 0.8776 | -2.66 to -1.93 | Within |
| responses-json | p99 | 1.0344 | 0.9234 to 0.9890 | -2.23 to -0.25 | Within |
| responses-sse | Rate | 1.0156 | 1.0292 to 1.0428 | +4.04 to +5.84 | Within |
| responses-sse | CPU | 1.0233 | 0.9814 to 1.0189 | -0.128 to +0.129 | Within |
| responses-sse | Peak | 1.0218 | 0.9701 to 0.9836 | -10.8 to -5.88 | Within |
| responses-sse | p50 | 1.0137 | 0.9581 to 0.9745 | -1.21 to -0.718 | Within |
| responses-sse | p95 | 1.0252 | 0.9438 to 0.9666 | -1.86 to -1.05 | Within |
| responses-sse | p99 | 1.0285 | 0.9449 to 1.0297 | -2.25 to +1.14 | Within |
| process | Ready | 1.0042 | 1.0027 to 1.0075 | +3.98 to +11 | Within |

</details>

## Correctness and replay

All 10 arms across four jobs validated 92,400 calls each, including
warmups. Each store reconciled fully. Expected recorded cost, logs and
ledger debit agreed at 6.93000000 per arm and 69.30000000 across
924,000 calls. No holds, known indeterminate costs or missing known
charges remained in this workload. Cancellation accounting requires
the separate matrix.

All 168 candidate scrapes before measurement and 168 after reported
five connected event sources, managed memory and processor count.
Runtime CPU, GC heap and HTTP started samples appeared in 120 before
and 144 after. The connected count alone cannot identify each source.

The [index](dotnet11-isolated-mixed-v3.json) preserves every block,
including invalid controls, job and archive links, SHA-256 digests, process
order, per-run values and paired decisions. We checked archive digests,
source and published file bindings and runtime configuration. Replay
reproduced summaries, reconciliation and the recorded decisions. We
also checked process identity, the chronological sequence of warmups
and measurements, request counts, percentiles, rates and server CPU
from the individual windows.

For offline replay keep the original ZIPs and the LF files from
[harness `4f333a6d6`](https://github.com/nickna/Conduit/commit/4f333a6d6886411af1243c46863d04d9b4b26c32).
From that checkout run the following with the saved index and one measured
block ZIP. Check the separate assignment ZIPs against the digests under
`processorAssignments` and compare their `processor.json` with each saved
receipt.

```sh
python scripts/qualification/replay_stream.py --index /path/to/dotnet11-isolated-mixed-v3.json BLOCK.zip
```
