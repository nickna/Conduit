# Streaming with one provider selection read per route

Seventeen of 18 primary results met their limits with valid controls. Every measured candidate ratio was within budget. **Four metrics remain unresolved in these six-pair runs** because identical .NET 10 copies differed by more than 5%.

On x64 the [standard64 comparison](https://github.com/nickna/Conduit/actions/runs/47544111327/job/145751820819) failed its primary CPU control after measurement. A separate host failed the peak memory control for the same workload. On ARM64 the sustained burst completion p50 and eight-reader readiness controls failed. The [longer comparisons](dotnet11-provider-extended.md) evaluate these metrics separately. This report grants no exception or rollout approval.

* Both targets used about 15% fewer managed bytes per paced stream and 29% fewer per burst stream than .NET 10. The earlier candidate saved about 14% and 29% respectively.
* After 320 warmups, the sustained burst delivered 16.5–28.7% more validated streams per second on x64 and 20.1–32.7% more on ARM64 than .NET 10. Both rate controls held. The earlier x64 rate and p50 controls had failed.
* The two-reader comparison hosts on x64 were EPYC 9V45 and 7763. A Xeon 6975P-C ran an identical-copy control only for that workload.

[Managed Gateway aa77c9b3d](https://github.com/nickna/Conduit/commit/aa77c9b3d0bf3834a0657e046908819582873b91) reads provider status and credentials in one statement when the service and both repositories use the standard EF path with the same context factory. Each route gets a fresh snapshot. Explicit readers still take precedence. Both this build and the [earlier trial](dotnet11-tiered-pgo-streaming.md) disable dynamic PGO. The published configurations in these jobs set `System.Runtime.TieredPGO=false` only on the candidate Gateway.

The slowPair, paced1000, burstWarm and burst10000 collections measured `aa77c9b3d`. The slowReader, paced48, standard64 and enhanced64 collections measured [923e387f1](https://github.com/nickna/Conduit/commit/923e387f14f61927b8432c0ab68936db013e2943). The [only changes between them](https://github.com/nickna/Conduit/compare/aa77c9b3d0bf3834a0657e046908819582873b91...923e387f14f61927b8432c0ab68936db013e2943) are a type forwarder for the new selection interface and regression tests. Their harness files are identical. The index identifies each revision separately.

Both trials compare .NET 11.0.0 with [corrected .NET 10.0.15](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097). The columns show each candidate divided by its own reference. Hosts differ across trials, so changes in the margin cannot isolate the effect of the query. The earlier column uses the original two-reader set and the complete replacement x64 paced allocation set. A dash means the earlier trial lacks a matching set.

The measured query counts agree with the expected two fewer reads per route. On every paced1000 and slowPair comparison host, the median fell from eight SELECTs per validated stream to six. The single-request constrained transfers went from 23 to 21. For each window, subtract the before scrape from the after scrape for `conduit_db_query_executions_total{type="select"}` and divide by validated count. This counter includes other Gateway activity.

## Primary results

Each complete row contains two independent control jobs and two comparison jobs. Each comparison runs all six launch orders and measures the candidate against both identical copies of .NET 10. The range covers those four paired medians. The largest control includes both directions in all four jobs. CPU and managed bytes allow 1.05. Sampled peak working set allows 1.10. The workload links open the runs.

| Workload | Target | Metric | Earlier | Current | Earlier control | Current control | Current result |
| --- | --- | --- | ---: | ---: | ---: | ---: | --- |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47539246528) | Arm64 | bytes | 0.7095–0.7144 | 0.7077–0.7084 | 1.00040 | 1.00033 | within |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47539246528) | X64 | bytes | 0.7123–0.7140 | 0.7110–0.7116 | 1.00022 | 1.00009 | within |
| [burstWarm](https://github.com/nickna/Conduit/actions/runs/47539241394) | Arm64 | CPU | 0.6514–0.7050 | 0.6173–0.6766 | 1.03858 | 1.03550 | within |
| [burstWarm](https://github.com/nickna/Conduit/actions/runs/47539241394) | X64 | CPU | 0.7188–0.7457 | 0.6750–0.7534 | 1.01671 | 1.00785 | within |
| [enhanced64](https://github.com/nickna/Conduit/actions/runs/47544219079) | Arm64 | peak | 1.0237–1.0453 | 1.0283–1.0508 | 1.01329 | 1.01097 | within |
| [enhanced64](https://github.com/nickna/Conduit/actions/runs/47544219079) | X64 | peak | 1.0333–1.0418 | 1.0323–1.0415 | 1.00574 | 1.02227 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47539238708) | Arm64 | CPU | 0.6472–0.6978 | 0.6077–0.6738 | 1.02184 | 1.03459 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47539238708) | X64 | CPU | 0.5056–0.6052 | 0.5154–0.6045 | 1.03230 | 1.02940 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47539243703) | Arm64 | bytes | 0.8601–0.8657 | 0.8454–0.8490 | 1.00214 | 1.00417 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47539243703) | X64 | bytes | 0.8566–0.8615 | 0.8448–0.8478 | 1.00477 | 1.00327 | within |
| [paced48](https://github.com/nickna/Conduit/actions/runs/47544108277) | Arm64 | CPU | — | 0.7704–0.8527 | — | 1.02780 | within |
| [paced48](https://github.com/nickna/Conduit/actions/runs/47544108277) | X64 | CPU | 0.6124–0.7880 | 0.5756–0.7903 | 1.01002 | 1.01581 | within |
| [slowPair](https://github.com/nickna/Conduit/actions/runs/47539236305) | Arm64 | CPU | 0.5794–0.6697 | 0.5741–0.5804 | 1.02082 | 1.01525 | within |
| [slowPair](https://github.com/nickna/Conduit/actions/runs/47539236305) | X64 | CPU | 0.5405–0.5630 | 0.5556–0.6030 | 1.02786 | 1.03171 | within |
| [slowReader](https://github.com/nickna/Conduit/actions/runs/47544105194) | Arm64 | CPU | 0.6146–0.6381 | 0.6101–0.6384 | 1.02625 | 1.02648 | within |
| [slowReader](https://github.com/nickna/Conduit/actions/runs/47544105194) | X64 | CPU | 0.5625–0.6275 | 0.5428–0.5554 | 1.02194 | 1.01210 | within |
| [standard64](https://github.com/nickna/Conduit/actions/runs/47544111327) | Arm64 | CPU | 0.7998–0.8224 | 0.8027–0.8401 | 1.02274 | 1.03327 | within |
| [standard64](https://github.com/nickna/Conduit/actions/runs/47544111327) | X64 | CPU | 0.7441–0.7646 | 0.7593–0.8254 | 1.03328 | 1.05638 | failed control |

## Other limits

The [agreed limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929) require validated rate of at least 0.95. Completion p50 allows the larger of 5% or 2 ms. Readiness allows the larger of 10% or 50 ms. Apply the absolute allowances per pair before taking medians. A control above 1.05 leaves that metric unresolved throughout its set. The ranges below include such observations. Only the dedicated instrumented jobs qualify managed bytes.

| Workload | Target | CPU | Rate | Completion p50 | Readiness | Peak |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| burstWarm | Arm64 | 0.6173–0.6766 | 1.2008–1.3265 | 0.7253–0.8166 | 0.9400–0.9865 | 0.9426–0.9628 |
| burstWarm | X64 | 0.6750–0.7534 | 1.1652–1.2866 | 0.7599–0.8205 | 0.9724–0.9893 | 0.9213–0.9962 |
| enhanced64 | Arm64 | 0.6383–0.6985 | 0.9952–1.0015 | 0.9985–1.0048 | 0.9980–1.0001 | 1.0283–1.0508 |
| enhanced64 | X64 | 0.6247–0.6702 | 0.9757–0.9999 | 1.0001–1.0250 | 0.9492–0.9706 | 1.0323–1.0415 |
| paced1000 | Arm64 | 0.6077–0.6738 | 0.9681–0.9773 | 1.0083–1.0302 | 0.9727–1.0024 | 0.9332–0.9761 |
| paced1000 | X64 | 0.5154–0.6045 | 0.9904–1.0014 | 0.9925–1.0037 | 0.9713–0.9737 | 0.9754–0.9828 |
| paced48 | Arm64 | 0.7704–0.8527 | 0.9869–0.9968 | 1.0035–1.0104 | 0.9719–0.9928 | 0.9421–0.9466 |
| paced48 | X64 | 0.5756–0.7903 | 0.9771–1.0017 | 0.9976–1.0221 | 0.9566–0.9897 | 0.9384–0.9528 |
| slowPair | Arm64 | 0.5741–0.5804 | 0.9932–0.9965 | 0.9992–1.0046 | 0.9989–1.0045 | 0.9433–0.9786 |
| slowPair | X64 | 0.5556–0.6030 | 0.9768–0.9995 | 0.9987–1.0352 | 0.9464–0.9892 | 0.9716–0.9769 |
| slowReader | Arm64 | 0.6101–0.6384 | 0.9965–0.9986 | 0.9974–1.0021 | 0.9849–1.0188 | 0.9272–0.9520 |
| slowReader | X64 | 0.5428–0.5554 | 0.9889–1.0135 | 0.9829–1.0158 | 0.9633–0.9747 | 0.9323–0.9469 |
| standard64 | Arm64 | 0.8027–0.8401 | 0.9946–0.9977 | 1.0023–1.0054 | 0.9751–0.9978 | 0.9973–1.0069 |
| standard64 | X64 | 0.7593–0.8254 | 0.9871–1.0076 | 0.9925–1.0131 | 0.9556–0.9941 | 0.9950–1.0104 |

### Exceptions

Fixed and copy are the identical references. Each failed control shows the spread across all six observations. The index retains launch order, values, dispersion and every individual decision.

| Workload | Target | ZIP | Metric | Pair | Median | Control range |
| --- | --- | --- | --- | --- | ---: | ---: |
| burstWarm | Arm64 | [15941204964](https://github.com/nickna/Conduit/actions/runs/47539241394/artifacts/15941204964) | p50 | copy/fixed | 1.055046 | 0.9603–1.2131 |
| slowReader | Arm64 | [15944078018](https://github.com/nickna/Conduit/actions/runs/47544105194/artifacts/15944078018) | ready | fixed/copy | 1.054056 | 1.0035–1.0842 |
| standard64 | X64 | [15943486401](https://github.com/nickna/Conduit/actions/runs/47544111327/artifacts/15943486401) | peak | fixed/copy | 1.059374 | 0.9939–1.0758 |
| standard64 | X64 | [15943034610](https://github.com/nickna/Conduit/actions/runs/47544111327/artifacts/15943034610) | cpu | fixed/copy | 1.056377 | 0.8819–1.1695 |

The table below keeps all six observations for each failed control, in run order. A is fixed, B is copy and C is the candidate. The order split groups three pairs each by which reference launched first. MAD is the median absolute deviation of the six ratios. These small groups describe variation and cannot establish a cause.

| ZIP and metric | Launch order | Ratios in that order | MAD | Median A first | Median B first |
| --- | --- | --- | ---: | ---: | ---: |
| 15941204964 p50 | AB BA AB BA AB BA | 1.0283, 1.0635, 1.2131, 1.0466, 0.9603, 1.1823 | 0.0607 | 1.0283 | 1.0635 |
| 15944078018 ready | ABC CBA BCA ACB CAB BAC | 1.0748, 1.0035, 1.0334, 1.0842, 1.0051, 1.0833 | 0.0297 | 1.0748 | 1.0334 |
| 15943486401 peak | AB BA AB BA AB BA | 1.0549, 0.9939, 0.9959, 1.0758, 1.0750, 1.0638 | 0.0160 | 1.0549 | 1.0638 |
| 15943034610 cpu | ABC CBA BCA ACB CAB BAC | 1.0090, 1.1512, 1.0762, 1.0366, 0.8819, 1.1695 | 0.0711 | 1.0090 | 1.1512 |

### Incomplete collections

The [first enhanced64 dispatch](https://github.com/nickna/Conduit/actions/runs/47544114298) incorrectly requested CPU. Input validation rejected all four jobs before any measurements. Their harness archives are recorded separately in the index. Only the [corrected peak dispatch](https://github.com/nickna/Conduit/actions/runs/47544219079) contributes measurements.

## First content for 10,000-chunk streams

First content is descriptive. In every row, at least one identical-copy ratio exceeded 1.05. These observations do not establish a change in first-content latency. Keep the sustained timing runs (320 warmups, 96 measured) separate from the instrumented allocation runs (8 warmups, 16 measured).

| Workload | Target | Reference p50 (ms) | Candidate p50 (ms) | Candidate / reference | Largest control |
| --- | --- | ---: | ---: | ---: | ---: |
| burstWarm | Arm64 | 27.29–36.98 | 26.73–35.25 | 0.9383–1.0141 | 1.0590 |
| burstWarm | X64 | 35.13–47.60 | 34.51–44.44 | 0.9580–0.9803 | 1.1003 |
| burst10000 | Arm64 | 51.44–57.48 | 45.82–47.24 | 0.8171–0.8682 | 1.1350 |
| burst10000 | X64 | 45.21–50.39 | 44.31–47.55 | 0.9221–1.0790 | 1.0757 |

For each measured request, subtract the client’s `requestStartTicks` from `firstContentReadTicks` and multiply by 1,000 divided by `stopwatchFrequency`. This measures when the client first read content. Sort the validated times within each run and take the 48th of 96 or the 8th of 16. This reproduces `firstContentP50Milliseconds` in `summary.json`.

The millisecond ranges span the median of six run p50s for each cohort on the two comparison hosts. For ratios, divide the matched p50s within each run before taking the median of six. The candidate range covers both references on both comparison hosts. The largest control covers both directions on all four hosts. The [index](dotnet11-provider-streaming.json) records these values by archive ID under `firstContentDiagnostics`.

## Verification

Across 72 measured jobs, all 33,120 measured requests validated. Including 47,160 warmups across all arms, the drained ledger debit and logged cost each matched 6.02100000 at 0.000075 per request. No held balance, indeterminate cost or missing known provider charge remained. Allocation checks use the [pinned calibration and heap correction](../../scripts/qualification/Allocation/README.md), which depends on unsupported runtime internals.

The [replay index](dotnet11-provider-streaming.json) links every original ZIP and binds its digest, source, harness, host, financials and per-metric result. Use LF catalogs and the [offline verifier](https://github.com/nickna/Conduit/blob/aa77c9b3d0bf3834a0657e046908819582873b91/scripts/qualification/replay_stream.py) with each completed archive. The command reproduces recorded decisions, including failures.

```sh
python3 scripts/qualification/replay_stream.py --index evidence/dotnet11-qualification/dotnet11-provider-streaming.json ORIGINAL.zip
```
