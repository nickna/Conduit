# Four short Gateway cases with independent controls

**Only ARM64 CPU for the 1 MiB audio upload met its limit among the five earlier concerns.** The x64 Chat p95 estimate exceeded its allowance against all four references. One reference control also exceeded 1.05, leaving that decision unresolved. The larger audio upload and the fast transfer gave mixed results.

These four cases accounted for five measurements outside their limits in the [broad matrix](dotnet11-provider-matrix.md). That study used five pairs per host and ran other cases in the same process. The new comparisons isolate each case in fresh processes. The original findings still apply to their traffic histories.

| Original signal | Target | Broad ratio | Isolated ratio | Worst isolated control | Decision |
| --- | --- | ---: | --- | ---: | --- |
| chat-json p95 | x64 | 1.4478 | 1.1190 to 1.3177 | 1.0505 | Control failed |
| audio-8MiB-c4 p50 | x64 | 1.1910 | 0.8900 to 1.0830 | 1.0325 | Mixed |
| audio-1MiB-c1 CPU | ARM64 | 1.1002 | 0.9784 to 1.0121 | 1.0473 | Within |
| pressure-standard-fast Rate | ARM64 | 0.8953 | 0.9178 to 1.0953 | 1.0159 | Mixed |
| pressure-standard-fast p50 | ARM64 | 1.1268 | 0.9107 to 1.0913 | 1.0168 | Mixed |

The [measured revision](https://github.com/nickna/Conduit/commit/3db56e803c7b3d2898f32ee41c520f4c28a63cba) uses the same combined provider read as the [broad trial](https://github.com/nickna/Conduit/commit/aa77c9b3d0bf3834a0657e046908819582873b91). The only production C# change between them forwards the optional selection contract through Configuration. The [qualification checkout](https://github.com/nickna/Conduit/commit/493b2c817441d6a78a38aaea006248d34f71bce4) adds the isolated cases. Both trials use SDK 11.0.100 and runtime 11.0.0. Only the candidate Gateway runtime configuration sets `System.Runtime.TieredPGO=false`. The harness does not inspect the effective setting in process. The [corrected reference](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) uses SDK 10.0.404 and runtime 10.0.15.

## Decision rules

All four workflows succeeded. Each started with two independent native Linux hosts comparing the reference with a byte-identical copy. CPU is the primary metric. Both dedicated CPU controls passed in each workflow, allowing two more hosts to compare the candidate alongside both references. Workflow success checks collection and CPU controls. Each metric has a separate decision.

Each host runs 18 fresh processes per build in three balanced launch cycles. Use all 18 pairs, without pooling hosts or selecting cycles. Keep the original workload, warmups and request markers for corresponding run numbers. The second digit in runs 10–18 is common to all builds.

For each metric separately, both directional reference medians must be at most 1.05 in all four blocks. The control column shows the largest available directional median. Require candidate rate at least 0.95, process CPU per validated call at most 1.05, and sampled peak working set at most 1.10. Allow the larger of 5% or 2 ms for completion and the larger of 10% or 50 ms for readiness. Apply time allowances per pair before taking the median. Use unrounded values.

With valid controls, all four candidate comparisons within limits count as within, four misses as a repeated miss and a split as mixed. Failed controls, absent comparisons and mixed results remain undecided. Ranges cover the candidate against both references on each comparison host. Differences subtract the reference. A dash means no candidate observation.

Only Chat has the 100 measured requests per process needed for p95. No case has the 1,000 needed for p99. Smaller samples remain descriptive in the index. First-content timing is descriptive and separate from completion. Missing values stay unavailable.

Across all 21 eligible decisions, 14 met their limits, four were mixed and three had failed controls. CPU, sampled peak working set and readiness met their limits in every case. No result received a waiver.

## chat-json on x64

The [isolated workflow](https://github.com/nickna/Conduit/actions/runs/47547129484) used 20 warmups and 100 measured requests per process with concurrency 4. The [broad job](https://github.com/nickna/Conduit/actions/runs/47538596558/job/145731522837) used AMD EPYC 9V45 96-Core Processor. Broad readiness covers the entire process.

| Metric | Broad ratio | Isolated ratio | Difference | Worst control | Decision |
| --- | ---: | --- | --- | ---: | --- |
| Rate | 1.0135 | 1.0971 to 1.1371 | +9.76 to +15 requests/s | 1.0214 | Within |
| CPU | 0.8367 | 0.8570 to 0.8973 | -2.67 to -2.41 ms/request | 1.0070 | Within |
| Peak | 0.9066 | 0.9705 to 0.9944 | -9.16 to -1.71 MiB | 1.0037 | Within |
| p50 | 0.9402 | 0.8197 to 0.8548 | -5.27 to -3.63 ms | 1.0429 | Within |
| p95 | 1.4478 | 1.1190 to 1.3177 | +11.4 to +21.9 ms | 1.0505 | Control failed |
| Ready | 0.9899 | 0.9452 to 0.9533 | -94.1 to -86.1 ms | 1.0025 | Within |

p95 controls exceeded 1.05 in [comparison 1](https://github.com/nickna/Conduit/actions/runs/47547129484/job/145765039093) copy/fixed 1.0505.

The largest control ratio was 1.0505164672507115. The unrounded value exceeds 1.05. Both comparisons still show adverse p95 timing against each copy, including the host with valid controls. The index retains the numerical budget checks separately.

| Archive | CPU model | Worst CPU control | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47547129484/artifacts/15943784721) | AMD EPYC 9V74 80-Core Processor | 1.0005 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47547129484/artifacts/15944956218) | Intel(R) Xeon(R) 6975P-C | 1.0070 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47547129484/artifacts/15946775418) | Intel(R) Xeon(R) 6975P-C | 1.0021 | p95 |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47547129484/artifacts/15946356471) | AMD EPYC 9V45 96-Core Processor | 1.0054 | None |

First-content durations were present for 18,000 of 18,000 measured calls. Including 3,600 warmups, this study settled 1.62000000 USD.

## audio-8MiB-c4 on x64

The [isolated workflow](https://github.com/nickna/Conduit/actions/runs/47547139684) used 1 warmups and 10 measured requests per process with concurrency 4. The [broad job](https://github.com/nickna/Conduit/actions/runs/47538596558/job/145731522837) used AMD EPYC 9V45 96-Core Processor. Broad readiness covers the entire process.

| Metric | Broad ratio | Isolated ratio | Difference | Worst control | Decision |
| --- | ---: | --- | --- | ---: | --- |
| Rate | 0.9686 | 0.9282 to 0.9797 | -0.915 to -0.225 requests/s | 1.0178 | Mixed |
| CPU | 0.7866 | 0.9531 to 1.0130 | -4.91 to +1.93 ms/request | 1.0359 | Within |
| Peak | 0.9084 | 1.0125 to 1.0388 | +4.55 to +14 MiB | 1.0220 | Within |
| p50 | 1.1910 | 0.8900 to 1.0830 | -32.3 to +20.5 ms | 1.0325 | Mixed |
| Ready | 0.9899 | 0.9358 to 0.9632 | -105 to -82.4 ms | 1.0039 | Within |

Rate missed in comparison 2/fixed (0.9282, -0.915 requests/s). p50 missed in comparison 2/fixed (1.0830, +20.5 ms), 2/copy (1.0563, +15.4 ms).

| Archive | CPU model | Worst CPU control | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47547139684/artifacts/15945175111) | AMD EPYC 9V74 80-Core Processor | 1.0214 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47547139684/artifacts/15944302710) | Intel(R) Xeon(R) 6975P-C | 1.0037 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47547139684/artifacts/15946435980) | AMD EPYC 9V74 80-Core Processor | 1.0019 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47547139684/artifacts/15945494047) | AMD EPYC 9V45 96-Core Processor | 1.0359 | None |

First-content durations were present for 1,800 of 1,800 measured calls. Including 180 warmups, this study settled 2.47500000 USD.

## audio-1MiB-c1 on ARM64

The [isolated workflow](https://github.com/nickna/Conduit/actions/runs/47547139561) used 2 warmups and 20 measured requests per process with concurrency 1. The [broad job](https://github.com/nickna/Conduit/actions/runs/47538596558/job/145731522534) used Neoverse-N2. Broad readiness covers the entire process.

| Metric | Broad ratio | Isolated ratio | Difference | Worst control | Decision |
| --- | ---: | --- | --- | ---: | --- |
| Rate | 0.9807 | 0.9494 to 0.9827 | -1.1 to -0.366 requests/s | 1.0530 | Control failed |
| CPU | 1.1002 | 0.9784 to 1.0121 | -1.45 to +0.805 ms/request | 1.0473 | Within |
| Peak | 1.0029 | 0.9975 to 1.0061 | -0.678 to +1.66 MiB | 1.0018 | Within |
| p50 | 1.0142 | 0.9851 to 1.0202 | -0.588 to +0.754 ms | 1.0565 | Control failed |
| Ready | 1.0037 | 0.9739 to 0.9992 | -74.5 to -2.13 ms | 1.0035 | Within |

Rate controls exceeded 1.05 in [control 1](https://github.com/nickna/Conduit/actions/runs/47547139561/job/145758200420) fixed/copy 1.0530. p50 controls exceeded 1.05 in [control 1](https://github.com/nickna/Conduit/actions/runs/47547139561/job/145758200420) copy/fixed 1.0565.

| Archive | CPU model | Worst CPU control | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47547139561/artifacts/15945195737) | Neoverse-N2 | 1.0473 | Rate, p50 |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47547139561/artifacts/15944966409) | Neoverse-N2 | 1.0120 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47547139561/artifacts/15946940374) | Neoverse-N2 | 1.0265 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47547139561/artifacts/15946152173) | Neoverse-N2 | 1.0005 | None |

First-content durations were present for 3,600 of 3,600 measured calls. Including 360 warmups, this study settled 4.95000000 USD.

## pressure-standard-fast on ARM64

The [isolated workflow](https://github.com/nickna/Conduit/actions/runs/47547139375) used 0 warmups and 1 measured request per process with concurrency 1. The [broad job](https://github.com/nickna/Conduit/actions/runs/47538596558/job/145731522819) used Neoverse-V3. Broad readiness covers the entire process.

The fast reader requested a 65,536-byte receive buffer. The OS reported 131,072 bytes. Each process served one 10,000-chunk transfer. Its p50 is that one duration. This does not measure sustained capacity.

| Metric | Broad ratio | Isolated ratio | Difference | Worst control | Decision |
| --- | ---: | --- | --- | ---: | --- |
| Rate | 0.8953 | 0.9178 to 1.0953 | -0.0909 to +0.0432 requests/s | 1.0159 | Mixed |
| CPU | 0.9630 | 0.8516 to 0.8735 | -498 to -164 ms/request | 1.0234 | Within |
| Peak | 1.0202 | 0.9872 to 0.9918 | -4.15 to -2.61 MiB | 1.0016 | Within |
| p50 | 1.1268 | 0.9107 to 1.0913 | -194 to +79.9 ms | 1.0168 | Mixed |
| Ready | 0.9967 | 0.9420 to 0.9818 | -90.5 to -49.1 ms | 1.0057 | Within |

Rate missed in comparison 1/fixed (0.9178, -0.0909 requests/s). p50 missed in comparison 1/fixed (1.0913, +79.9 ms).

| Archive | CPU model | Worst CPU control | Failed controls |
| --- | --- | ---: | --- |
| [Control 1](https://github.com/nickna/Conduit/actions/runs/47547139375/artifacts/15943839421) | Neoverse-N2 | 1.0173 | None |
| [Control 2](https://github.com/nickna/Conduit/actions/runs/47547139375/artifacts/15944622521) | Neoverse-V3 | 1.0234 | None |
| [Comparison 1](https://github.com/nickna/Conduit/actions/runs/47547139375/artifacts/15945137726) | Neoverse-V3 | 1.0105 | None |
| [Comparison 2](https://github.com/nickna/Conduit/actions/runs/47547139375/artifacts/15946791212) | Neoverse-N2 | 1.0095 | None |

First-content durations were present for 180 of 180 measured calls. Including 0 warmups, this study settled 0.01350000 USD.

## Where the measured Chat and audio calls spent time

In each process select the actual call at the completion rank used above. That is the 95th of 100 Chat durations, the 10th of 20 smaller audio durations or the fifth of 10 larger audio durations, sorted from fastest to slowest. The same call supplies all three intervals. These timings describe the measured calls and carry no additional limits.

The [loopback provider](../../scripts/qualification/ProviderV2/Provider.cs) records its observation after reading the request body and decoding the marker. The first interval therefore includes work on the client, Gateway and provider, including the upload for audio. The second ends when the provider begins writing content. The last ends at client validation. These timestamps use the shared Linux monotonic clock.

Each range shows the two paired median differences against the reference and copy on that host, in milliseconds. Negative values favor the candidate. The medians need not add up to the difference in completion time.

| Case | Comparison | Start to observation | Observation to write | Write to completion |
| --- | ---: | --- | --- | --- |
| audio-1MiB-c1 | 1 | +0.403 to +1.08 | -0.236 to +0.00176 | -0.853 to +0.00228 |
| audio-1MiB-c1 | 2 | -0.448 to -0.205 | -0.382 to -0.257 | -0.0836 to +0.254 |
| audio-8MiB-c4 | 1 | -5.81 to +0.764 | -0.415 to +0.0257 | -23.7 to -18.8 |
| audio-8MiB-c4 | 2 | -7.89 to -7.12 | +0.266 to +0.361 | +5.12 to +23.3 |
| chat-json | 1 | +10.1 to +20.9 | +0.0012 to +0.00416 | +0.79 to +3.57 |
| chat-json | 2 | +11.1 to +15.1 | -0.0181 to -0.00632 | +7.8 to +7.94 |

For Chat, the time before the provider observation increased in all four comparisons. The interval inside the provider before its write changed by less than 0.02 ms in each. For the larger upload on comparison host 2, the interval before observation decreased but the final interval increased. The timestamps do not isolate a specific service operation.

## Timing of the fast transfer

Each isolated fast transfer is the first workload in a fresh process. In the broad matrix it ran first in two processes and followed other pressure cases in three. Broad median time to first content was 49.5 ms for the reference and 46.7 ms for the candidate.

Each column gives a median in milliseconds. Remaining time runs from first content to validated completion. The provider interval runs from its first content write to its last awaited flush. It can overlap client work. Medians need not add up.

| Block | Build | First content | Remaining | Completion | Provider interval |
| --- | --- | ---: | ---: | ---: | ---: |
| 1 | fixed | 503.1 | 369.8 | 875.6 | 256.4 |
| 1 | copy | 507.5 | 367.0 | 876.5 | 262.2 |
| 1 | candidate | 493.9 | 454.0 | 943.0 | 357.5 |
| 2 | fixed | 877.9 | 1191.9 | 2050.2 | 883.7 |
| 2 | copy | 883.5 | 1205.6 | 2084.4 | 894.9 |
| 2 | candidate | 865.0 | 1034.9 | 1914.9 | 766.7 |

On comparison host 1 the references had similar standalone completion medians. Pairing by run gives different outcomes. The candidate exceeded its completion allowance in 12 of 18 pairs against fixed and eight against copy. First content arrived a median 10–13 ms earlier in paired comparisons. The remaining interval rose by 97.9 ms against fixed and fell by 3.2 ms against copy. Both comparisons on host 2 met the rate and completion limits.

## Variation within failed controls

These rows retain every direction that exceeded 1.05 across 18 pairs. The three cycle medians describe variation. Each decision uses all 18 paired ratios directly. No cycle was dropped.

| Workload | Block | Metric | Direction | Six-pair cycle medians | All 18 |
| --- | --- | --- | --- | --- | ---: |
| audio-1MiB-c1 | control 1 | Rate | fixed/copy | 1.0536, 1.0584, 0.9849 | 1.0530 |
| audio-1MiB-c1 | control 1 | p50 | copy/fixed | 1.0703, 1.0666, 1.0099 | 1.0565 |
| chat-json | comparison 1 | p95 | copy/fixed | 1.0975, 1.0152, 1.0197 | 1.0505 |

## Accounting and replay

Replay verified all 16 original ZIP digests, source archives, published file and harness bindings, process order, client measurements, per-metric controls and financial receipts. Across 720 Gateway processes, 23,580 measured calls and 4,140 warmups settled. Audio cost 0.00125 USD per call. Chat and pressure cost 0.000075 USD each. Expected cost, logged cost and ledger debits each totaled 9.05850000 USD. Holds, indeterminate spend and missing known charges were zero. These figures apply only to the isolated runs. The cancellation holds in the broad matrix remain separate.

These host-published measurements grant no allocation waiver, release approval or rollout authorization.

Use Python 3.11 or newer with a clean LF checkout of the [qualification revision](https://github.com/nickna/Conduit/commit/493b2c817441d6a78a38aaea006248d34f71bce4). Save the [index](dotnet11-provider-short.json) and one or more original ZIPs in the working directory. Replay also verifies blocks with failed controls. Inspect their decisions even when reproduction succeeds.

~~~sh
python scripts/qualification/replay_stream.py --index dotnet11-provider-short.json PATH_TO_ZIP
~~~
