# Native managed Gateway results with dynamic PGO disabled

All 18 complete workload and architecture sets met their primary limits. Every observed candidate comparison was inside its numerical budget, including the secondary metrics. **Five x64 secondary decisions remain unresolved here** because identical copies differed by more than 5%. One original x64 allocation set stopped short of a complete comparison. These measurements grant no exception or rollout approval.

* **Linux ARM64.** Both Neoverse N2 and V3 used less CPU than .NET 10 with two readers, eight readers and the large constrained standard transfer. These were the three repeatable CPU misses on the prior candidate. The sustained burst also stayed within every limit.
* **Linux x64.** Both paced windows included a Xeon 6975P-C comparison and met the CPU limit. Two slow readers also met it on the original EPYC hosts and on the independent EPYC 9V45 and Xeon Platinum 8573C follow-up. Neither two-reader set repeated the prior 6975P-C host model. The original set met readiness limits. The follow-up had a failed readiness control.
* **Sustained traffic.** On Xeon 6975P-C, the measured CPU advantage over .NET 10 narrowed from 27.8–29.9% to 25.4–28.1%. Both ranges met the budget. The x64 throughput and completion ratios remained numerically favorable, but their controls failed. Keep those metrics unresolved in this set. On ARM64, validated throughput rose 20.5–27.4% over .NET 10 with valid controls.
* **Allocation and peak memory.** Measured managed bytes fell by about 14% for paced streams and 29% for burst streams on both targets. The fresh x64 paced set independently passed after the original set lost one job to calibration. No blocks were pooled across attempts. Both enhanced transfers stayed below the sampled peak limit. The x64 enhanced CPU control and the short x64 paced readiness control failed.

## What changed

[The trial](https://github.com/nickna/Conduit/commit/a846e7697daf7ccc55ee5fc5ddd8b283de279fbc) sets `System.Runtime.TieredPGO` to `false` by default for the managed Release Gateway. This disables dynamic profile collection while keeping tiered compilation. The project respects an explicit build override. The [previous candidate](https://github.com/nickna/Conduit/commit/bd5ae502ac47358e69bb68513de308d18553b084) used runtime defaults. The Gateway project setting is the only product source difference.

Each comparison uses [Responses-corrected .NET 10.0.15](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) as A, its byte-identical copy as B and .NET 11.0.0 as C. Each complete set has two independent A/B control jobs and two A/B/C comparison jobs. The latter cover all six launch orders on each host. Every ratio and absolute difference is a separate median of six matched observations.

The prior and trial columns each compare their own candidate with .NET 10. They ran on different hosts. The ranges show how the margin against .NET 10 changed. They cannot isolate the effect of the setting in a direct A/B test. Prior results come from the [streaming trials](dotnet11-projection-streaming.md), [two-reader receipts](https://github.com/nickna/Conduit/actions/runs/47518936412) and [ARM64 large-transfer receipts](dotnet11-billing-trial.md). A dash in the prior column means no matching controlled result for that candidate. The [additional x64 two-reader run](https://github.com/nickna/Conduit/actions/runs/47534443075) sought Xeon coverage. Evaluate it separately from the original EPYC jobs.

## Limits and interpretation

Apply the [existing limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929) to each metric independently. Both directions of the identical-copy comparison must be at most 1.05 in all four jobs. An invalid control leaves that metric unresolved regardless of the candidate ratios. A mixed result also stays open. Miss counts cover the four candidate comparisons in a complete set and the two observed comparisons in the incomplete set. Threshold checks use full precision.

* CPU covers the whole Gateway during the measured client window. It includes background work and excludes warmup. The maximum ratio per validated stream is 1.05.
* Validated throughput must reach 0.95 of each reference. Completion p50 allows the larger of 5% or 2 ms. Readiness allows the larger of 10% or 50 ms. Apply each allowance within each matched pair before taking the median.
* Sampled peak working set may increase by 10%. First content is descriptive. These windows do not qualify p95 or p99.
* Only the dedicated allocation trials assess managed bytes. Their limit is 1.05. Keep timing and memory observations from those instrumented trials separate.

The paced cases use 8 warmups then 12 measured streams, or 32 then 48. The two-reader case uses 1 then 10, the eight-reader case 16 then 80. Each constrained transfer uses one request, no warmup and a requested 64 KiB receive buffer. The operating system reported 128 KiB throughout. The sustained burst uses 320 warmups then 96 measured 10,000-chunk streams. The burst allocation trial uses 8 then 16. Warmup ranges below cover median client seconds on comparison hosts. Each fresh process runs only its assigned case.

## Primary outcomes

| Workload | Target | Metric | Largest control | Prior C/reference | Trial C/reference | Trial misses | Outcome |
| --- | --- | --- | ---: | ---: | ---: | ---: | --- |
| burst10000 bytes | Arm64 | allocation | 1.00040 | 0.7119–0.7144 | 0.7095–0.7144 | 0 | within |
| burst10000 bytes | X64 | allocation | 1.00022 | 0.7121–0.7126 | 0.7123–0.7140 | 0 | within |
| burstWarm | Arm64 | CPU | 1.03858 | 0.6611–0.8195 | 0.6514–0.7050 | 0 | within |
| burstWarm | X64 | CPU | 1.01671 | 0.7014–0.7220 | 0.7188–0.7457 | 0 | within |
| enhanced64 | Arm64 | peak | 1.01329 | — | 1.0237–1.0453 | 0 | within |
| enhanced64 | X64 | peak | 1.00574 | — | 1.0333–1.0418 | 0 | within |
| paced1000 | Arm64 | CPU | 1.02184 | — | 0.6472–0.6978 | 0 | within |
| paced1000 | X64 | CPU | 1.03230 | 0.9522–1.0803 | 0.5056–0.6052 | 0 | within |
| paced1000 bytes | Arm64 | allocation | 1.00214 | 0.8619–0.8666 | 0.8601–0.8657 | 0 | within |
| paced1000 bytes | X64 | allocation | 1.00131 | 0.8615–0.8641 | 0.8600–0.8608 | 0 | incomplete |
| paced1000 bytes fresh | X64 | allocation | 1.00477 | 0.8615–0.8641 | 0.8566–0.8615 | 0 | within |
| paced48 | X64 | CPU | 1.01002 | 0.8757–1.0629 | 0.6124–0.7880 | 0 | within |
| slowPair | Arm64 | CPU | 1.02082 | 1.0906–1.1494 | 0.5794–0.6697 | 0 | within |
| slowPair | X64 | CPU | 1.02786 | 1.1321–1.1712 | 0.5405–0.5630 | 0 | within |
| slowPair follow-up | X64 | CPU | 1.04461 | 1.1321–1.1712 | 0.5667–0.5829 | 0 | within |
| slowReader | Arm64 | CPU | 1.02625 | 1.0706–1.1289 | 0.6146–0.6381 | 0 | within |
| slowReader | X64 | CPU | 1.02194 | — | 0.5625–0.6275 | 0 | within |
| standard64 | Arm64 | CPU | 1.02274 | 1.0903–1.1034 | 0.7998–0.8224 | 0 | within |
| standard64 | X64 | CPU | 1.03328 | — | 0.7441–0.7646 | 0 | within |

## Other candidate ratios

Each range spans the four comparisons against the two .NET 10 copies. The following exceptions table records every control and candidate miss. CPU is primary except for enhanced64 on ordinary runs. The [replay index](dotnet11-tiered-pgo-streaming.json) includes the separate decisions, measured ratios, absolute budget checks, runtime configuration hashes and original archive digests.

| Workload | Target | CPU | Validated rate | Completion p50 | Readiness | Sampled peak |
| --- | --- | --- | --- | --- | --- | --- |
| burstWarm | Arm64 | 0.6514–0.7050 | 1.2047–1.2743 | 0.7715–0.8139 | 0.9401–1.0016 | 0.9421–0.9865 |
| burstWarm | X64 | 0.7188–0.7457 | 1.1555–1.2402 | 0.7934–0.8481 | 0.9484–0.9689 | 0.9805–1.0108 |
| enhanced64 | Arm64 | 0.6910–0.6990 | 0.9911–0.9974 | 1.0025–1.0090 | 0.9733–0.9987 | 1.0237–1.0453 |
| enhanced64 | X64 | 0.6264–0.6680 | 0.9671–1.0036 | 0.9967–1.0340 | 0.9431–0.9528 | 1.0333–1.0418 |
| paced1000 | Arm64 | 0.6472–0.6978 | 0.9645–0.9723 | 1.0168–1.0267 | 0.9702–0.9967 | 0.9741–0.9780 |
| paced1000 | X64 | 0.5056–0.6052 | 0.9624–0.9829 | 1.0025–1.0398 | 0.9478–0.9851 | 0.9691–0.9840 |
| paced48 | X64 | 0.6124–0.7880 | 0.9839–1.0002 | 0.9995–1.0148 | 0.9475–1.0026 | 0.9448–0.9662 |
| slowPair | Arm64 | 0.5794–0.6697 | 0.9813–0.9973 | 0.9983–1.0173 | 0.9632–1.0001 | 0.9744–1.0178 |
| slowPair | X64 | 0.5405–0.5630 | 0.9876–0.9980 | 0.9986–1.0127 | 0.9718–0.9986 | 0.9746–0.9769 |
| slowPair follow-up | X64 | 0.5667–0.5829 | 0.9879–1.0049 | 0.9898–1.0071 | 0.9214–0.9958 | 0.9516–1.0083 |
| slowReader | Arm64 | 0.6146–0.6381 | 0.9937–0.9996 | 1.0017–1.0115 | 0.9677–1.0020 | 0.9338–0.9489 |
| slowReader | X64 | 0.5625–0.6275 | 0.9939–1.0097 | 0.9864–1.0059 | 0.9524–0.9901 | 0.9415–0.9474 |
| standard64 | Arm64 | 0.7998–0.8224 | 0.9958–1.0004 | 0.9995–1.0042 | 0.9430–0.9893 | 1.0116–1.0422 |
| standard64 | X64 | 0.7441–0.7646 | 1.0006–1.0188 | 0.9817–0.9994 | 0.9487–0.9542 | 1.0017–1.0068 |

### Exceptions by block

A failed A/B or B/A control affects the entire four-block result for that metric, workload, target and dispatch. Keep the observed candidate comparisons visible. The decision uses unrounded numbers.

| Workload | Target | ZIP | Metric | Pair | Ratio |
| --- | --- | --- | --- | --- | ---: |
| burstWarm | X64 | [15938517846](https://github.com/nickna/Conduit/actions/runs/47531834035/artifacts/15938517846) | rate | fixed/copy | 1.066506 |
| burstWarm | X64 | [15938517846](https://github.com/nickna/Conduit/actions/runs/47531834035/artifacts/15938517846) | p50 | copy/fixed | 1.059231 |
| enhanced64 | X64 | [15938483912](https://github.com/nickna/Conduit/actions/runs/47534099335/artifacts/15938483912) | cpu | fixed/copy | 1.055284 |
| paced1000 | X64 | [15938003529](https://github.com/nickna/Conduit/actions/runs/47532223042/artifacts/15938003529) | ready | fixed/copy | 1.058613 |
| slowPair follow-up | X64 | [15939831357](https://github.com/nickna/Conduit/actions/runs/47534443075/artifacts/15939831357) | ready | copy/fixed | 1.050993 |

### Variation across the six launch orders

Each row follows the failing direction in run order. The last two columns split the same ratios by which copy launched first. MAD is the median absolute deviation from the six-pair median. Each subgroup contains only three pairs. These splits describe the variation and do not establish a cause. No observations were removed. The index retains the underlying numerator and denominator for every pair.

| ZIP | Metric and direction | Order | Six paired ratios | MAD | A earlier | B earlier |
| --- | --- | --- | --- | ---: | ---: | ---: |
| [15938517846](https://github.com/nickna/Conduit/actions/runs/47531834035/artifacts/15938517846) | rate A/B | ABC CBA BCA ACB CAB BAC | 0.9741, 1.1075, 1.1019, 1.0257, 1.0693, 1.0637 | 0.0381 | 1.0257 | 1.1019 |
| [15938517846](https://github.com/nickna/Conduit/actions/runs/47531834035/artifacts/15938517846) | p50 B/A | ABC CBA BCA ACB CAB BAC | 0.9757, 1.0816, 1.1021, 1.0220, 1.1209, 1.0369 | 0.0401 | 1.0220 | 1.0816 |
| [15938483912](https://github.com/nickna/Conduit/actions/runs/47534099335/artifacts/15938483912) | cpu A/B | AB BA AB BA AB BA | 1.0673, 1.0914, 1.0736, 0.9991, 1.0432, 1.0182 | 0.0272 | 1.0673 | 1.0182 |
| [15938003529](https://github.com/nickna/Conduit/actions/runs/47532223042/artifacts/15938003529) | ready A/B | AB BA AB BA AB BA | 1.1933, 1.1095, 1.0550, 0.9968, 1.0622, 1.0404 | 0.0345 | 1.0622 | 1.0404 |
| [15939831357](https://github.com/nickna/Conduit/actions/runs/47534443075/artifacts/15939831357) | ready B/A | ABC CBA BCA ACB CAB BAC | 0.7754, 1.0554, 1.0595, 1.1068, 1.0230, 1.0465 | 0.0182 | 1.0230 | 1.0554 |

On the noisy x64 burst host, A delivered more streams per second and lower median completion time in five of six orders. The difference was larger when B launched first. On the enhanced transfer control host the first three CPU ratios exceeded 1.05 and the last three stayed below it, despite alternating order. Both readiness failures include a large first-pair swing. These small samples leave host variation and launch order difficult to separate.

## Allocation cross-checks

The [pinned calibration](../../scripts/qualification/Allocation/README.md) checks the .NET 10 Server GC inactive heap correction against independent thread counts. Each accepted block must reproduce an omission over 1% and match the corrected value to the independent count within 1% on every attempt. The correction depends on unsupported runtime internals, the exact reviewed binaries and stable snapshots. The .NET 11 side uses the unadjusted precise total. Older uncorrected windows stay unavailable.

| Workload | Target | Calibrated blocks | Attempts per block | Largest corrected discrepancy | .NET 10 windows with changed retired bytes |
| --- | --- | ---: | ---: | ---: | ---: |
| burst10000 bytes | Arm64 | 4 | 1–4 | 0.000809% | 0/48 |
| burst10000 bytes | X64 | 4 | 6–11 | 0.000567% | 0/48 |
| paced1000 bytes | Arm64 | 4 | 2–3 | 0.000482% | 0/48 |
| paced1000 bytes | X64 | 3 | 2–9 | 0.000452% | 0/36 |
| paced1000 bytes fresh | X64 | 4 | 4–6 | 0.000824% | 0/48 |

### Incomplete collections

* [stream-X64-paced1000-precise-stream-comparison-2](https://github.com/nickna/Conduit/actions/runs/47534092149/job/145720624119) stopped before measurement. The [calibration ZIP](https://github.com/nickna/Conduit/actions/runs/47534092149/artifacts/15939610353) records 12 attempts. All attempts agreed with independent thread counts but none exercised omitted bytes. No workload ran. The index preserves its digest separately. There is no completed block to replay.

## Settlement and warmup

Across these 75 replayed blocks the clients validated 31,344 measured streams and 45,636 warmups. Every arm reconciled. Synthetic expected spend, request log totals and ledger debits each summed to 5.77350000 USD across isolated fixtures. No holds, missing known charges or indeterminate amounts remained. The separate live checks covered known persisted spend before shutdown. Warmup ranges use comparison jobs only. A fixed request count cannot establish that compilation has finished.

| Workload | Target | Validated | Warmups | Debit | Warmup A/B seconds | Warmup C seconds |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| burst10000 bytes | Arm64 | 960 | 480 | 0.10800000 | 1.45–3.26 | 1.27–2.84 |
| burst10000 bytes | X64 | 960 | 480 | 0.10800000 | 2.67–4.23 | 1.92–3.28 |
| burstWarm | Arm64 | 5,760 | 19,200 | 1.87200000 | 18.58–29.43 | 12.38–19.44 |
| burstWarm | X64 | 5,760 | 19,200 | 1.87200000 | 26.72–28.30 | 17.12–18.03 |
| enhanced64 | Arm64 | 60 | 0 | 0.00450000 | — | — |
| enhanced64 | X64 | 60 | 0 | 0.00450000 | — | — |
| paced1000 | Arm64 | 720 | 480 | 0.09000000 | 5.73–5.89 | 5.74–5.89 |
| paced1000 | X64 | 720 | 480 | 0.09000000 | 5.22–5.40 | 5.20–5.39 |
| paced1000 bytes | Arm64 | 720 | 480 | 0.09000000 | 5.55–5.62 | 5.53–5.63 |
| paced1000 bytes | X64 | 504 | 336 | 0.06300000 | 5.33–5.36 | 5.42–5.42 |
| paced1000 bytes fresh | X64 | 720 | 480 | 0.09000000 | 5.23–5.38 | 5.20–5.36 |
| paced48 | X64 | 2,880 | 1,920 | 0.36000000 | 18.13–18.94 | 18.15–19.13 |
| slowPair | Arm64 | 600 | 60 | 0.04950000 | 4.38–4.86 | 4.40–4.84 |
| slowPair | X64 | 600 | 60 | 0.04950000 | 4.70–4.98 | 4.63–4.97 |
| slowPair follow-up | X64 | 600 | 60 | 0.04950000 | 4.53–4.72 | 4.56–4.68 |
| slowReader | Arm64 | 4,800 | 960 | 0.43200000 | 8.39–9.41 | 8.42–9.22 |
| slowReader | X64 | 4,800 | 960 | 0.43200000 | 8.88–9.52 | 8.75–9.46 |
| standard64 | Arm64 | 60 | 0 | 0.00450000 | — | — |
| standard64 | X64 | 60 | 0 | 0.00450000 | — | — |

## Compilation observations

The [earlier comparison](dotnet11-tiered-pgo-local.md) found higher cumulative compilation time and more compilations than .NET 10 with two slow readers. In this trial, both differences reversed on every two-reader comparison host. The sustained burst shows why compilation count alone is a poor proxy for CPU. On x64 the candidate compiled more methods per stream and still used less CPU.

The adjacent Prometheus scrapes bracket the official CPU window. Each cell spans four paired differences per validated stream, C minus reference. The runtime sums elapsed compilation time across potentially overlapping threads. Compilation counts include recompilations. These figures are descriptive and cannot attribute CPU to individual methods.

| Workload | Target | Scraped CPU ms | JIT elapsed ms | Compilations |
| --- | --- | ---: | ---: | ---: |
| burstWarm | Arm64 | -57.84 to -27.68 | -38.24 to -19.70 | -3.78 to 12.01 |
| burstWarm | X64 | -38.02 to -31.05 | -26.72 to -20.87 | 24.00–29.89 |
| enhanced64 | Arm64 | -3143.63 to -2946.63 | -1266.96 to -1182.98 | 272.50–367.00 |
| enhanced64 | X64 | -2743.81 to -2045.77 | -1311.11 to -578.94 | 470.00–1427.00 |
| paced1000 | Arm64 | -211.78 to -184.75 | -171.88 to -151.49 | -178.25 to -145.00 |
| paced1000 | X64 | -274.70 to -167.12 | -190.35 to -162.88 | -215.08 to -150.83 |
| paced48 | X64 | -145.19 to -43.89 | -68.90 to -44.97 | -2.94 to 4.31 |
| slowPair | Arm64 | -245.27 to -112.11 | -198.89 to -102.25 | -197.05 to -30.15 |
| slowPair | X64 | -338.47 to -243.31 | -259.94 to -188.12 | -204.65 to -152.80 |
| slowPair follow-up | X64 | -247.70 to -203.98 | -219.84 to -153.07 | -174.65 to -104.90 |
| slowReader | Arm64 | -52.47 to -30.85 | -43.53 to -28.90 | -26.12 to -18.48 |
| slowReader | X64 | -74.71 to -40.30 | -55.05 to -38.44 | -27.11 to -19.90 |
| standard64 | Arm64 | -1732.01 to -859.68 | -1238.33 to -860.14 | 268.50–709.50 |
| standard64 | X64 | -1674.49 to -1529.42 | -1313.76 to -1162.84 | 242.50–768.50 |

## Receipts

The primary metric is CPU ms per stream except for enhanced64 (sampled peak MiB) and the two allocation trials (managed bytes per stream). Differences use the same units. Each ZIP contains one independent block. The last column gives the larger of its two directional controls for the primary metric.

| Workload | Target and host | ZIP | C/A, C/B | C−A, C−B | Largest control |
| --- | --- | --- | ---: | ---: | ---: |
| burst10000 bytes | X64 AMD EPYC 9V74 80-Core Processor | [15938672014](https://github.com/nickna/Conduit/actions/runs/47534096026/artifacts/15938672014) | — | — | 1.00018 |
| burst10000 bytes | X64 Intel(R) Xeon(R) 6975P-C | [15938718074](https://github.com/nickna/Conduit/actions/runs/47534096026/artifacts/15938718074) | — | — | 1.00022 |
| burst10000 bytes | X64 AMD EPYC 7763 64-Core Processor | [15939890809](https://github.com/nickna/Conduit/actions/runs/47534096026/artifacts/15939890809) | 0.71403, 0.71391 | -17235627.75, -17247143.25 | 1.00019 |
| burst10000 bytes | X64 Intel(R) Xeon(R) 6975P-C | [15939790706](https://github.com/nickna/Conduit/actions/runs/47534096026/artifacts/15939790706) | 0.71260, 0.71226 | -17224739.00, -17250722.00 | 1.00006 |
| burst10000 bytes | Arm64 Neoverse-N2 | [15938484039](https://github.com/nickna/Conduit/actions/runs/47534096026/artifacts/15938484039) | — | — | 1.00040 |
| burst10000 bytes | Arm64 Neoverse-N2 | [15938847884](https://github.com/nickna/Conduit/actions/runs/47534096026/artifacts/15938847884) | — | — | 1.00008 |
| burst10000 bytes | Arm64 Neoverse-V3 | [15939318233](https://github.com/nickna/Conduit/actions/runs/47534096026/artifacts/15939318233) | 0.71436, 0.71410 | -17169884.50, -17189318.50 | 1.00016 |
| burst10000 bytes | Arm64 Neoverse-N2 | [15938594535](https://github.com/nickna/Conduit/actions/runs/47534096026/artifacts/15938594535) | 0.70947, 0.70947 | -17505858.50, -17500298.25 | 1.00013 |
| burstWarm | X64 AMD EPYC 7763 64-Core Processor | [15938435461](https://github.com/nickna/Conduit/actions/runs/47531834035/artifacts/15938435461) | — | — | 1.00844 |
| burstWarm | X64 Intel(R) Xeon(R) 6975P-C | [15938188380](https://github.com/nickna/Conduit/actions/runs/47531834035/artifacts/15938188380) | — | — | 1.01291 |
| burstWarm | X64 Intel(R) Xeon(R) 6975P-C | [15938517846](https://github.com/nickna/Conduit/actions/runs/47531834035/artifacts/15938517846) | 0.72964, 0.71881 | -34.72, -36.83 | 1.01523 |
| burstWarm | X64 Intel(R) Xeon(R) 6975P-C | [15939470781](https://github.com/nickna/Conduit/actions/runs/47531834035/artifacts/15939470781) | 0.73085, 0.74571 | -32.49, -30.18 | 1.01671 |
| burstWarm | Arm64 Neoverse-V3 | [15938201988](https://github.com/nickna/Conduit/actions/runs/47531834035/artifacts/15938201988) | — | — | 1.00561 |
| burstWarm | Arm64 Neoverse-N2 | [15938470308](https://github.com/nickna/Conduit/actions/runs/47531834035/artifacts/15938470308) | — | — | 1.03858 |
| burstWarm | Arm64 Neoverse-V3 | [15939101198](https://github.com/nickna/Conduit/actions/runs/47531834035/artifacts/15939101198) | 0.69333, 0.68913 | -27.23, -27.72 | 1.00066 |
| burstWarm | Arm64 Neoverse-N2 | [15939086792](https://github.com/nickna/Conduit/actions/runs/47531834035/artifacts/15939086792) | 0.65143, 0.70504 | -58.03, -43.02 | 1.03099 |
| enhanced64 | X64 Intel(R) Xeon(R) 6975P-C | [15938483912](https://github.com/nickna/Conduit/actions/runs/47534099335/artifacts/15938483912) | — | — | 1.00574 |
| enhanced64 | X64 AMD EPYC 7763 64-Core Processor | [15939380762](https://github.com/nickna/Conduit/actions/runs/47534099335/artifacts/15939380762) | — | — | 1.00258 |
| enhanced64 | X64 AMD EPYC 9V45 96-Core Processor | [15939184385](https://github.com/nickna/Conduit/actions/runs/47534099335/artifacts/15939184385) | 1.03803, 1.04182 | +12.22, +13.38 | 1.00189 |
| enhanced64 | X64 Intel(R) Xeon(R) 6975P-C | [15939716177](https://github.com/nickna/Conduit/actions/runs/47534099335/artifacts/15939716177) | 1.03332, 1.04071 | +10.51, +12.78 | 1.00391 |
| enhanced64 | Arm64 Neoverse-N2 | [15938728066](https://github.com/nickna/Conduit/actions/runs/47534099335/artifacts/15938728066) | — | — | 1.00001 |
| enhanced64 | Arm64 Neoverse-N2 | [15939201264](https://github.com/nickna/Conduit/actions/runs/47534099335/artifacts/15939201264) | — | — | 1.01329 |
| enhanced64 | Arm64 Neoverse-N2 | [15939875810](https://github.com/nickna/Conduit/actions/runs/47534099335/artifacts/15939875810) | 1.04535, 1.04387 | +14.98, +14.50 | 1.00172 |
| enhanced64 | Arm64 Neoverse-N2 | [15939362971](https://github.com/nickna/Conduit/actions/runs/47534099335/artifacts/15939362971) | 1.02374, 1.02506 | +7.76, +8.10 | 1.00105 |
| paced1000 | X64 AMD EPYC 9V45 96-Core Processor | [15938003529](https://github.com/nickna/Conduit/actions/runs/47532223042/artifacts/15938003529) | — | — | 1.01183 |
| paced1000 | X64 AMD EPYC 7763 64-Core Processor | [15938545001](https://github.com/nickna/Conduit/actions/runs/47532223042/artifacts/15938545001) | — | — | 1.00582 |
| paced1000 | X64 Intel(R) Xeon(R) 6975P-C | [15938736701](https://github.com/nickna/Conduit/actions/runs/47532223042/artifacts/15938736701) | 0.60519, 0.59193 | -165.78, -178.41 | 1.03230 |
| paced1000 | X64 AMD EPYC 9V74 80-Core Processor | [15938597311](https://github.com/nickna/Conduit/actions/runs/47532223042/artifacts/15938597311) | 0.50561, 0.52277 | -269.43, -249.61 | 1.01756 |
| paced1000 | Arm64 Neoverse-N2 | [15939001510](https://github.com/nickna/Conduit/actions/runs/47534102277/artifacts/15939001510) | — | — | 1.02184 |
| paced1000 | Arm64 Neoverse-N2 | [15938492823](https://github.com/nickna/Conduit/actions/runs/47534102277/artifacts/15938492823) | — | — | 1.00928 |
| paced1000 | Arm64 Neoverse-N2 | [15940100142](https://github.com/nickna/Conduit/actions/runs/47534102277/artifacts/15940100142) | 0.64722, 0.65487 | -212.09, -205.20 | 1.01349 |
| paced1000 | Arm64 Neoverse-N2 | [15939322842](https://github.com/nickna/Conduit/actions/runs/47534102277/artifacts/15939322842) | 0.69776, 0.67591 | -184.24, -200.42 | 1.01816 |
| paced1000 bytes | X64 INTEL(R) XEON(R) PLATINUM 8573C | [15939371257](https://github.com/nickna/Conduit/actions/runs/47534092149/artifacts/15939371257) | — | — | 1.00131 |
| paced1000 bytes | X64 Intel(R) Xeon(R) 6975P-C | [15939335734](https://github.com/nickna/Conduit/actions/runs/47534092149/artifacts/15939335734) | — | — | 1.00042 |
| paced1000 bytes | X64 Intel(R) Xeon(R) 6973P-C | [15939109881](https://github.com/nickna/Conduit/actions/runs/47534092149/artifacts/15939109881) | 0.86082, 0.85995 | -1113464.67, -1121549.00 | 1.00094 |
| paced1000 bytes | Arm64 Neoverse-N2 | [15938632165](https://github.com/nickna/Conduit/actions/runs/47534092149/artifacts/15938632165) | — | — | 1.00010 |
| paced1000 bytes | Arm64 Neoverse-N2 | [15938937348](https://github.com/nickna/Conduit/actions/runs/47534092149/artifacts/15938937348) | — | — | 1.00214 |
| paced1000 bytes | Arm64 Neoverse-N2 | [15939198242](https://github.com/nickna/Conduit/actions/runs/47534092149/artifacts/15939198242) | 0.86572, 0.86519 | -1072309.00, -1077453.00 | 1.00091 |
| paced1000 bytes | Arm64 Neoverse-N2 | [15940025016](https://github.com/nickna/Conduit/actions/runs/47534092149/artifacts/15940025016) | 0.86014, 0.86064 | -1118542.00, -1115481.67 | 1.00079 |
| paced1000 bytes fresh | X64 Intel(R) Xeon(R) 6975P-C | [15939388798](https://github.com/nickna/Conduit/actions/runs/47535772439/artifacts/15939388798) | — | — | 1.00185 |
| paced1000 bytes fresh | X64 Intel(R) Xeon(R) 6975P-C | [15939427728](https://github.com/nickna/Conduit/actions/runs/47535772439/artifacts/15939427728) | — | — | 1.00477 |
| paced1000 bytes fresh | X64 AMD EPYC 9V74 80-Core Processor | [15939908481](https://github.com/nickna/Conduit/actions/runs/47535772439/artifacts/15939908481) | 0.85659, 0.85857 | -1149127.67, -1130154.33 | 1.00165 |
| paced1000 bytes fresh | X64 Intel(R) Xeon(R) 6975P-C | [15940182090](https://github.com/nickna/Conduit/actions/runs/47535772439/artifacts/15940182090) | 0.86127, 0.86149 | -1107413.33, -1106142.67 | 1.00027 |
| paced48 | X64 AMD EPYC 7763 64-Core Processor | [15938203989](https://github.com/nickna/Conduit/actions/runs/47532225651/artifacts/15938203989) | — | — | 1.00232 |
| paced48 | X64 AMD EPYC 7763 64-Core Processor | [15938565963](https://github.com/nickna/Conduit/actions/runs/47532225651/artifacts/15938565963) | — | — | 1.00355 |
| paced48 | X64 Intel(R) Xeon(R) 6975P-C | [15938503782](https://github.com/nickna/Conduit/actions/runs/47532225651/artifacts/15938503782) | 0.78352, 0.78795 | -45.93, -43.88 | 1.01002 |
| paced48 | X64 AMD EPYC 7763 64-Core Processor | [15938559178](https://github.com/nickna/Conduit/actions/runs/47532225651/artifacts/15938559178) | 0.61686, 0.61243 | -143.76, -145.42 | 1.00033 |
| slowPair | X64 AMD EPYC 9V45 96-Core Processor | [15937383667](https://github.com/nickna/Conduit/actions/runs/47531837186/artifacts/15937383667) | — | — | 1.00286 |
| slowPair | X64 AMD EPYC 9V74 80-Core Processor | [15937448492](https://github.com/nickna/Conduit/actions/runs/47531837186/artifacts/15937448492) | — | — | 1.01617 |
| slowPair | X64 AMD EPYC 7763 64-Core Processor | [15937864240](https://github.com/nickna/Conduit/actions/runs/47531837186/artifacts/15937864240) | 0.54385, 0.54784 | -335.89, -327.57 | 1.01776 |
| slowPair | X64 AMD EPYC 9V74 80-Core Processor | [15938244764](https://github.com/nickna/Conduit/actions/runs/47531837186/artifacts/15938244764) | 0.54052, 0.56299 | -260.87, -242.14 | 1.02786 |
| slowPair | Arm64 Neoverse-V3 | [15938251853](https://github.com/nickna/Conduit/actions/runs/47531837186/artifacts/15938251853) | — | — | 1.00183 |
| slowPair | Arm64 Neoverse-N2 | [15937599168](https://github.com/nickna/Conduit/actions/runs/47531837186/artifacts/15937599168) | — | — | 1.02082 |
| slowPair | Arm64 Neoverse-V3 | [15938835242](https://github.com/nickna/Conduit/actions/runs/47531837186/artifacts/15938835242) | 0.66930, 0.66972 | -111.35, -114.39 | 1.00068 |
| slowPair | Arm64 Neoverse-N2 | [15938249623](https://github.com/nickna/Conduit/actions/runs/47531837186/artifacts/15938249623) | 0.57940, 0.58174 | -242.66, -244.68 | 1.00496 |
| slowPair follow-up | X64 AMD EPYC 7763 64-Core Processor | [15939431299](https://github.com/nickna/Conduit/actions/runs/47534443075/artifacts/15939431299) | — | — | 1.00431 |
| slowPair follow-up | X64 AMD EPYC 9V45 96-Core Processor | [15938499509](https://github.com/nickna/Conduit/actions/runs/47534443075/artifacts/15938499509) | — | — | 1.00668 |
| slowPair follow-up | X64 INTEL(R) XEON(R) PLATINUM 8573C | [15940105779](https://github.com/nickna/Conduit/actions/runs/47534443075/artifacts/15940105779) | 0.58293, 0.57200 | -231.77, -245.92 | 1.02011 |
| slowPair follow-up | X64 AMD EPYC 9V45 96-Core Processor | [15939831357](https://github.com/nickna/Conduit/actions/runs/47534443075/artifacts/15939831357) | 0.56925, 0.56674 | -206.56, -202.96 | 1.04461 |
| slowReader | X64 Intel(R) Xeon(R) 6975P-C | [15938609445](https://github.com/nickna/Conduit/actions/runs/47534104974/artifacts/15938609445) | — | — | 1.00966 |
| slowReader | X64 AMD EPYC 9V74 80-Core Processor | [15939103342](https://github.com/nickna/Conduit/actions/runs/47534104974/artifacts/15939103342) | — | — | 1.00458 |
| slowReader | X64 AMD EPYC 7763 64-Core Processor | [15939399659](https://github.com/nickna/Conduit/actions/runs/47534104974/artifacts/15939399659) | 0.56278, 0.56246 | -74.31, -74.76 | 1.00179 |
| slowReader | X64 Intel(R) Xeon(R) 6975P-C | [15940475315](https://github.com/nickna/Conduit/actions/runs/47534104974/artifacts/15940475315) | 0.60802, 0.62751 | -43.67, -40.26 | 1.02194 |
| slowReader | Arm64 Neoverse-N2 | [15938640258](https://github.com/nickna/Conduit/actions/runs/47532228358/artifacts/15938640258) | — | — | 1.00461 |
| slowReader | Arm64 Neoverse-N2 | [15938690441](https://github.com/nickna/Conduit/actions/runs/47532228358/artifacts/15938690441) | — | — | 1.02625 |
| slowReader | Arm64 Neoverse-N2 | [15938973720](https://github.com/nickna/Conduit/actions/runs/47532228358/artifacts/15938973720) | 0.63806, 0.62949 | -51.21, -52.42 | 1.00069 |
| slowReader | Arm64 Neoverse-V3 | [15939555929](https://github.com/nickna/Conduit/actions/runs/47532228358/artifacts/15939555929) | 0.62330, 0.61463 | -30.79, -32.20 | 1.01942 |
| standard64 | X64 Intel(R) Xeon(R) 6975P-C | [15938153244](https://github.com/nickna/Conduit/actions/runs/47532231101/artifacts/15938153244) | — | — | 1.02946 |
| standard64 | X64 AMD EPYC 9V45 96-Core Processor | [15938013533](https://github.com/nickna/Conduit/actions/runs/47532231101/artifacts/15938013533) | — | — | 1.03241 |
| standard64 | X64 Intel(R) Xeon(R) 6975P-C | [15938716856](https://github.com/nickna/Conduit/actions/runs/47532231101/artifacts/15938716856) | 0.74406, 0.74454 | -1639.00, -1648.06 | 1.01604 |
| standard64 | X64 Intel(R) Xeon(R) 6975P-C | [15938996216](https://github.com/nickna/Conduit/actions/runs/47532231101/artifacts/15938996216) | 0.76462, 0.74687 | -1510.78, -1676.19 | 1.03328 |
| standard64 | Arm64 Neoverse-N2 | [15937483685](https://github.com/nickna/Conduit/actions/runs/47532231101/artifacts/15937483685) | — | — | 1.02274 |
| standard64 | Arm64 Neoverse-N2 | [15938062489](https://github.com/nickna/Conduit/actions/runs/47532231101/artifacts/15938062489) | — | — | 1.00693 |
| standard64 | Arm64 Neoverse-V3 | [15938971176](https://github.com/nickna/Conduit/actions/runs/47532231101/artifacts/15938971176) | 0.82236, 0.80256 | -775.14, -894.75 | 1.01395 |
| standard64 | Arm64 Neoverse-N2 | [15937724976](https://github.com/nickna/Conduit/actions/runs/47532231101/artifacts/15937724976) | 0.81084, 0.79980 | -1541.23, -1653.92 | 1.02007 |

## Reproduce the review

Use the current replay tool with LF catalogs. Catalog hashes bind the exact bytes. The [original harness](https://github.com/nickna/Conduit/tree/a846e7697daf7ccc55ee5fc5ddd8b283de279fbc/scripts/qualification) ran the first collections. The [fresh x64 allocation set](https://github.com/nickna/Conduit/actions/runs/47535772439) used [the later harness](https://github.com/nickna/Conduit/tree/3564c6aff646ab89f66c8851a2adf516853b60ff/scripts/qualification), still with six pairs and the same application revision. Download the linked originals while retained. Supply one or more completed ZIP paths after the index.

```sh
python scripts/qualification/replay_stream.py --index evidence/dotnet11-qualification/dotnet11-tiered-pgo-streaming.json BLOCK.zip
```

Replay checks archive identity, published files, workload summaries, primary and per-metric decisions, and settlement. To review the additional fields, inspect each published `work/*-gateway/ConduitLLM.Gateway.runtimeconfig.json`. Only C explicitly sets `System.Runtime.TieredPGO` and its value is false. Its other runtime options match the prior candidate. The checked migrator and tool configurations omit the setting. This checks packaged configuration in the qualification jobs. Deployment overrides require separate review.

For each comparison, join `summary.json` observations by run. Take the median of the six matched ratios separately for each direction and metric. Compute the latency and readiness allowances per pair. Read readiness from the lifecycle rows. Warmup duration comes from each warmup client’s `measured.elapsedMilliseconds`. For the diagnostics, subtract each before scrape from its corresponding after scrape for `process_cpu_seconds_total`, `system_runtime_dotnet_jit_compilation_time` and `system_runtime_dotnet_jit_compiled_methods`. Divide each change by the validated count and convert seconds to milliseconds before computing paired differences.
