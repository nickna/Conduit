# Streaming after the Prometheus scrape fix

With default tiering, 15 of 18 workload, target and primary metric combinations met the limits with valid controls, counting the complete replacement allocation set. Three CPU results remained open in these six-pair collections. This report preserves the original controls and grants no exception.

* On x64, the two-reader CPU control passed. The Xeon Platinum 8573C comparison used 7.05% more CPU than one reference and 4.30% more than the other. The Xeon 6975P-C comparison used 1.75–3.37% more. One of four results exceeded the agreed 5% limit.
* On x64, standard64 CPU reached 1.0553 against one copy. The two copies differed by 9.31% on that host, so this set cannot resolve the CPU result.
* On ARM64, the sustained burst failed identical-copy checks for CPU, validated rate, completion p50 and readiness. The workflow skipped the comparisons. See the [longer runs](dotnet11-scrape-extended.md) for separate coverage of the ARM64 sustained burst and x64 two-reader results.

The original x64 burst allocation set stopped during calibration on one host. The replacement repeats both controls and both comparisons. Its ratios use only the replacement jobs. Across both targets the candidate used about 24–25% fewer managed bytes per paced stream and 29% fewer per burst stream.

[Managed Gateway e6f0ba205](https://github.com/nickna/Conduit/commit/e6f0ba205750b620195840225b13a104eae9316a) keeps the provider snapshot, excludes the .NET 11 async profiler from the Prometheus EventCounter subscription and uses normal runtime tiering. In every published Gateway configuration, both `System.Runtime.TieredPGO` and `System.Runtime.TieredCompilation` are absent. The [local trace](dotnet11-scrape-local.md) explains why enabling the profiler at scrape time can change the cost of later requests.

Both this trial and the [earlier provider trial](dotnet11-provider-streaming.md) compare .NET 11.0.0 with [corrected .NET 10.0.15](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) on native Linux. Earlier results used the original subscription and disabled dynamic PGO. The table compares each candidate to its own reference. Different hosts and the two changes prevent attribution to either change alone. A dash means there was no matching comparison. The earlier x64 standard64 CPU and peak, ARM64 burstWarm p50 and ARM64 slowReader readiness controls failed.

## Primary results

Each complete row contains two independent control jobs and two comparison jobs. Each comparison runs all six launch orders and measures the candidate against both identical copies of .NET 10. The range covers those four paired medians. The largest control includes both directions in all four jobs. CPU and managed bytes allow 1.05. Sampled peak working set allows 1.10. The workload links open the runs.

| Workload | Target | Metric | Earlier | Current | Earlier control | Current control | Current result |
| --- | --- | --- | ---: | ---: | ---: | ---: | --- |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47554031024) | Arm64 | CPU | — | 0.7502–0.8056 | — | 1.02614 | within |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47554031024) | X64 | CPU | — | 0.4412–0.7235 | — | 1.03881 | within |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47554040968) | Arm64 | bytes | 0.7077–0.7084 | 0.7074–0.7115 | 1.00033 | 1.00062 | within |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47554040968) | X64 | bytes | 0.7110–0.7116 | — | 1.00009 | 1.00001 | incomplete |
| [burst10000 replacement](https://github.com/nickna/Conduit/actions/runs/47556785267) | X64 | bytes | 0.7110–0.7116 | 0.7096–0.7102 | 1.00009 | 1.00038 | within |
| [burstWarm](https://github.com/nickna/Conduit/actions/runs/47554026240) | Arm64 | CPU | 0.6173–0.6766 | — | 1.03550 | 1.09700 | failed control |
| [burstWarm](https://github.com/nickna/Conduit/actions/runs/47554026240) | X64 | CPU | 0.6750–0.7534 | 0.7188–0.8461 | 1.00785 | 1.01895 | within |
| [enhanced64](https://github.com/nickna/Conduit/actions/runs/47554035875) | Arm64 | peak | 1.0283–1.0508 | 1.0173–1.0836 | 1.01097 | 1.02057 | within |
| [enhanced64](https://github.com/nickna/Conduit/actions/runs/47554035875) | X64 | peak | 1.0323–1.0415 | 1.0433–1.0575 | 1.02227 | 1.02069 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47553761604) | Arm64 | CPU | 0.6077–0.6738 | 0.8226–0.8681 | 1.03459 | 1.03126 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47553761604) | X64 | CPU | 0.5154–0.6045 | 0.7890–0.8605 | 1.02940 | 1.04519 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47554038429) | Arm64 | bytes | 0.8454–0.8490 | 0.7573–0.7585 | 1.00417 | 1.00200 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47554038429) | X64 | bytes | 0.8448–0.8478 | 0.7544–0.7562 | 1.00327 | 1.00304 | within |
| [slowPair](https://github.com/nickna/Conduit/actions/runs/47553754186) | Arm64 | CPU | 0.5741–0.5804 | 0.9973–1.0113 | 1.01525 | 1.02475 | within |
| [slowPair](https://github.com/nickna/Conduit/actions/runs/47553754186) | X64 | CPU | 0.5556–0.6030 | 1.0175–1.0705 | 1.03171 | 1.03183 | mixed |
| [slowReader](https://github.com/nickna/Conduit/actions/runs/47554028410) | Arm64 | CPU | 0.6101–0.6384 | 0.9295–0.9739 | 1.02648 | 1.03388 | within |
| [slowReader](https://github.com/nickna/Conduit/actions/runs/47554028410) | X64 | CPU | 0.5428–0.5554 | 0.9796–0.9947 | 1.01210 | 1.02457 | within |
| [standard64](https://github.com/nickna/Conduit/actions/runs/47554033463) | Arm64 | CPU | 0.8027–0.8401 | 1.0080–1.0462 | 1.03327 | 1.03164 | within |
| [standard64](https://github.com/nickna/Conduit/actions/runs/47554033463) | X64 | CPU | 0.7593–0.8254 | 0.9377–1.0553 | 1.05638 | 1.09307 | failed control |

## Other limits

The [agreed limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929) require validated rate of at least 0.95. Completion p50 allows the larger of 5% or 2 ms. Readiness allows the larger of 10% or 50 ms. Apply the absolute allowances per pair before taking medians. A control above 1.05 leaves that metric unresolved throughout its set. The ranges below include such observations. Only the dedicated instrumented jobs qualify managed bytes.

| Workload | Target | CPU | Rate | Completion p50 | Readiness | Peak |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| burst10000 | Arm64 | 0.7502–0.8056 | 1.1562–1.2220 | 0.7811–0.8861 | 1.0390–1.0765 | 1.0055–1.0268 |
| burst10000 | X64 | 0.4412–0.7235 | 1.2207–1.5342 | 0.6036–0.8302 | 1.0271–1.0445 | 1.0070–1.0238 |
| burstWarm | Arm64 | — | — | — | — | — |
| burstWarm | X64 | 0.7188–0.8461 | 1.1141–1.1941 | 0.8051–0.8379 | 1.0083–1.0447 | 1.0083–1.0307 |
| enhanced64 | Arm64 | 0.8014–0.8527 | 0.9992–1.0049 | 0.9951–1.0008 | 1.0108–1.0671 | 1.0173–1.0836 |
| enhanced64 | X64 | 0.7674–0.8042 | 1.0017–1.0029 | 0.9971–0.9981 | 1.0076–1.0408 | 1.0433–1.0575 |
| paced1000 | Arm64 | 0.8226–0.8681 | 0.9890–0.9993 | 1.0024–1.0098 | 1.0119–1.0374 | 1.0160–1.0212 |
| paced1000 | X64 | 0.7890–0.8605 | 0.9998–1.0053 | 1.0006–1.0015 | 1.0125–1.0367 | 1.0109–1.0216 |
| slowPair | Arm64 | 0.9973–1.0113 | 1.0009–1.0044 | 0.9897–1.0014 | 1.0220–1.0482 | 1.0018–1.0168 |
| slowPair | X64 | 1.0175–1.0705 | 0.9873–1.0050 | 0.9893–1.0155 | 1.0144–1.0467 | 0.9987–1.0267 |
| slowReader | Arm64 | 0.9295–0.9739 | 0.9982–1.0041 | 0.9978–1.0004 | 1.0079–1.0942 | 0.9774–0.9871 |
| slowReader | X64 | 0.9796–0.9947 | 1.0034–1.0056 | 0.9942–0.9987 | 1.0089–1.0502 | 0.9824–1.0028 |
| standard64 | Arm64 | 1.0080–1.0462 | 0.9987–1.0047 | 0.9952–1.0013 | 1.0348–1.0696 | 1.0046–1.0210 |
| standard64 | X64 | 0.9377–1.0553 | 0.9828–1.0069 | 0.9931–1.0174 | 1.0127–1.0449 | 1.0143–1.0208 |

### Time to first content on 10,000-chunk streams

These observations are descriptive. The local client measures from request start to first content read. For each process, sort the validated elapsed times and take rank ceil(count / 2). Each time range covers host and arm medians of six process p50s in comparison jobs. Compute ratios within launch rounds before taking their median. The largest control covers both directions in every available job. Keep the instrumented bytes jobs separate.

| Workload | Target | .NET 10 ms | .NET 11 ms | Candidate ratio | Largest control |
| --- | --- | ---: | ---: | ---: | ---: |
| burst10000 | Arm64 | 40.59–57.31 | 33.63–49.30 | 0.7654–0.8756 | 1.17701 |
| burst10000 | X64 | 45.67–62.33 | 49.77–55.39 | 0.9102–1.0678 | 1.14096 |
| burst10000 bytes | Arm64 | 36.71–54.30 | 40.68–46.68 | 0.7939–1.0066 | 1.17323 |
| burst10000 bytes | X64 | — | — | — | 1.09156 |
| burst10000 bytes replacement | X64 | 44.97–51.46 | 53.14–54.01 | 1.0116–1.1539 | 1.15618 |
| burstWarm | Arm64 | — | — | — | 1.08959 |
| burstWarm | X64 | 36.39–38.68 | 32.35–37.58 | 0.8682–1.0000 | 1.06471 |

### Exceptions

Fixed and copy are the identical references. Each failed control shows the spread across all six observations. The index retains launch order, values, dispersion and every individual decision.

| Workload | Target | ZIP | Metric | Pair | Median | Control range |
| --- | --- | --- | --- | --- | ---: | ---: |
| burstWarm | Arm64 | [15947901624](https://github.com/nickna/Conduit/actions/runs/47554026240/artifacts/15947901624) | cpu | fixed/copy | 1.096996 | 1.0406–1.1797 |
| burstWarm | Arm64 | [15947901624](https://github.com/nickna/Conduit/actions/runs/47554026240/artifacts/15947901624) | rate | copy/fixed | 1.074915 | 1.0268–1.1068 |
| burstWarm | Arm64 | [15947901624](https://github.com/nickna/Conduit/actions/runs/47554026240/artifacts/15947901624) | p50 | fixed/copy | 1.079204 | 1.0278–1.1503 |
| burstWarm | Arm64 | [15948060711](https://github.com/nickna/Conduit/actions/runs/47554026240/artifacts/15948060711) | ready | fixed/copy | 1.076716 | 0.9405–1.9027 |
| slowPair | X64 | [15948179735](https://github.com/nickna/Conduit/actions/runs/47553754186/artifacts/15948179735) | cpu | candidate/fixed | 1.070487 | — |
| standard64 | X64 | [15949652127](https://github.com/nickna/Conduit/actions/runs/47554033463/artifacts/15949652127) | cpu | fixed/copy | 1.093067 | 0.9113–1.1440 |
| standard64 | X64 | [15949652127](https://github.com/nickna/Conduit/actions/runs/47554033463/artifacts/15949652127) | cpu | candidate/copy | 1.055272 | — |

The table below keeps all six observations for each failed control, in run order. A is fixed, B is copy and C is the candidate. The order split groups three pairs each by which reference launched first. MAD is the median absolute deviation of the six ratios. These small groups describe variation and cannot establish a cause.

| ZIP and metric | Launch order | Ratios in that order | MAD | Median A first | Median B first |
| --- | --- | --- | ---: | ---: | ---: |
| 15947901624 cpu | AB BA AB BA AB BA | 1.1196, 1.1670, 1.1797, 1.0516, 1.0406, 1.0744 | 0.0509 | 1.1196 | 1.0744 |
| 15947901624 rate | AB BA AB BA AB BA | 1.1068, 1.1062, 1.0726, 1.0773, 1.0268, 1.0434 | 0.0314 | 1.0726 | 1.0773 |
| 15947901624 p50 | AB BA AB BA AB BA | 1.0867, 1.1503, 1.0582, 1.0837, 1.0278, 1.0747 | 0.0143 | 1.0582 | 1.0837 |
| 15948060711 ready | AB BA AB BA AB BA | 1.9027, 1.1499, 1.1862, 1.0035, 1.0017, 0.9405 | 0.0923 | 1.1862 | 1.0035 |
| 15949652127 cpu | ABC CBA BCA ACB CAB BAC | 1.0203, 1.1185, 0.9113, 1.1440, 1.1412, 1.0676 | 0.0495 | 1.1412 | 1.0676 |

### Candidate CPU over the limit

Differences are medians of the six paired differences per validated stream. CPU comes from the measured window. JIT elapsed time comes from the surrounding Prometheus scrapes and can overlap across threads. It cannot apportion CPU to compilation. Ratios follow round order.

| ZIP | Pair | CPU difference ms | Compilation elapsed difference ms | CPU ratios |
| --- | --- | ---: | ---: | --- |
| 15948179735 | candidate/fixed | +38.1 | +56.2 | 1.0744, 1.0709, 1.0700, 1.0096, 1.0840, 1.0504 |
| 15949652127 | candidate/copy | +317.1 | +653.7 | 1.0462, 1.0643, 0.8707, 1.0650, 1.1805, 1.0167 |

### Skipped comparisons

* [Arm64 burstWarm](https://github.com/nickna/Conduit/actions/runs/47554026240/job/145786776742) had no comparison jobs after a control job failed. Only the available controls contribute observations. No candidate result can be inferred.
* [X64 burst10000 bytes](https://github.com/nickna/Conduit/actions/runs/47554040968/job/145789049374) had no comparison jobs after a control job failed. Only the available controls contribute observations. No candidate result can be inferred.

### Incomplete collections

* [stream-X64-burst10000-precise-stream-control-1](https://github.com/nickna/Conduit/actions/runs/47554040968/job/145780057977) stopped before measurement. The [archive](https://github.com/nickna/Conduit/actions/runs/47554040968/artifacts/15947723893) records 12 calibration attempts. All attempts agreed with independent thread counts but none exercised omitted bytes. No workload ran. The index records it separately.

## Verification

Across 71 measured jobs, all 26,016 measured requests validated. Including 32,856 warmups across all arms, the drained ledger debit and logged cost each matched 4.41540000 at 0.000075 per request. No held balance, indeterminate cost or missing known provider charge remained. Allocation checks use the [pinned calibration and heap correction](../../scripts/qualification/Allocation/README.md), which depends on unsupported runtime internals.

The [replay index](dotnet11-scrape-streaming.json) links every original ZIP and binds its digest, source, harness, host, financials and per-metric result. Use LF catalogs and the [offline verifier](https://github.com/nickna/Conduit/blob/e6f0ba205750b620195840225b13a104eae9316a/scripts/qualification/replay_stream.py) with each completed archive. The command reproduces recorded decisions, including failures.

```sh
python3 scripts/qualification/replay_stream.py --index evidence/dotnet11-qualification/dotnet11-scrape-streaming.json ORIGINAL.zip
```
