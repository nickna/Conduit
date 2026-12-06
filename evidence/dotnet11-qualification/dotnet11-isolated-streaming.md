# Streaming after isolating the read pool

The managed Gateway's CPU and managed-allocation gains persisted with the private read pool. Five CPU workloads and two allocation workloads each have a complete primary comparison on both architectures. Within sets that passed their primary controls, the 40 median CPU ratios range from 0.355 to 0.726 against corrected .NET 10. The 16 allocation ratios range from 0.704 to 0.743. All allocation probes passed on the first attempt.

The first Arm64 short and sustained burst sets missed CPU controls. Independent 18-round repeats met their CPU limits at 0.6504–0.6584 and 0.6228–0.6713 respectively. All four short-repeat hosts were Neoverse-N2, so that repeat does not establish a result for the original Neoverse-V3 host with the failed control. The x64 two-reader peak remains undecided because its reference control failed. Every candidate peak median there was below the reference. The x64 short-burst peak met its limit with little margin. Individual job receipts and all exceptions follow.

The [private-pool revision](https://github.com/nickna/Conduit/commit/4f333a6d6886411af1243c46863d04d9b4b26c32) supplies both the .NET 11.0.0 candidate and the [measurement harness](https://github.com/nickna/Conduit/tree/4f333a6d6886411af1243c46863d04d9b4b26c32/scripts/qualification). In the managed Release Gateway, the [default EF store](https://github.com/nickna/Conduit/blob/4f333a6d6886411af1243c46863d04d9b4b26c32/Shared/ConduitLLM.Configuration/Repositories/EfVirtualKeyRuntimeStore.cs) leases a pooled context for each detached spend read. The [registration](https://github.com/nickna/Conduit/blob/4f333a6d6886411af1243c46863d04d9b4b26c32/Shared/ConduitLLM.Configuration/Repositories/ReadContextFactoryExtensions.cs) now uses a private key so an unrelated pool cannot redirect those reads. Each read still queries the database. All comparisons use two identical copies of [corrected .NET 10.0.15](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) on the same native Linux host.

As in the [preceding pooled study](dotnet11-pooled-streaming.md), the Gateway excludes the async profiler from the Prometheus EventCounter subscription. In these jobs only the candidate Gateway sets `System.Runtime.TieredPGO=false` in published configurations. This check covers published files. It does not probe every possible environment override.

## Primary results

The four-client short runs send eight warmups followed by 12 paced streams of 1,000 chunks or 16 bursts of 10,000 chunks. The sustained burst uses 320 warmups and 96 measured streams. The slow readers use two clients (1 warmup, 10 measured) or eight (16 warmups, 80 measured). The [index](dotnet11-isolated-streaming.json) retains each full workload definition.

This follow-up covers CPU and allocation. It leaves the separate receive-buffer cases to the broader matrix. Each complete set uses two independent control jobs and two comparison jobs. Before collection we chose 18 paired rounds for two readers and both burst timing windows, where prior studies showed variation. Each allocation job and the other timing jobs use six. Every six-round cycle balances launch order. Each arm starts a new Gateway process per round. Keep each host and each reference comparison separate.

The original Arm64 sustained burst stopped at a reference CPU control. The two Neoverse-N2 control jobs reached 1.054047 and 1.037026 against the 1.05 limit. The original Arm64 short burst also failed a reference CPU control in a comparison job. We retained both studies and launched independent 18-round repeats with the same source, workloads and limits. No observations are pooled across studies.

The two cost columns span the per-arm medians in comparison jobs. CPU is process milliseconds per validated stream, allocation is managed bytes per validated stream and peak is sampled working set in MiB. The candidate ratio range covers four medians of within-round candidate/reference ratios. The prior range uses the matching complete set from the preceding study, including its fourth x64 paced allocation set. Both ranges compare to corrected .NET 10 on each job’s own host. The host mix can differ between studies, so these ranges cannot isolate the cost of private registration. CPU and allocation allow 1.05, peak allows 1.10. Largest control covers both reference directions across all available jobs. A dash indicates missing comparisons.

| Workload | Target | Rounds | Metric | .NET 10 | .NET 11 | Candidate ratio | Prior ratio | Largest control | Result |
| --- | --- | ---: | --- | ---: | ---: | ---: | ---: | ---: | --- |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47598593299) | Arm64 | 18 | CPU | 188.44–700.28 | 122.02–439.02 | 0.6297–0.6425 | 0.6549–0.6652 | 1.06294 | failed control |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47598593299) | X64 | 18 | CPU | 460.90–467.80 | 164.72–165.27 | 0.3548–0.3604 | 0.3515–0.3699 | 1.02237 | within |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47598584179) | Arm64 | 6 | bytes | 60,229,328–60,242,351 | 42,401,380–42,414,189 | 0.7039–0.7042 | 0.7041–0.7095 | 1.00018 | within |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47598584179) | X64 | 6 | bytes | 59,936,084–60,303,065 | 42,415,150–42,720,304 | 0.7076–0.7085 | 0.7071–0.7087 | 1.00024 | within |
| [burst10000 repeat](https://github.com/nickna/Conduit/actions/runs/47604953501) | Arm64 | 18 | CPU | 641.55–690.39 | 420.48–449.07 | 0.6504–0.6584 | 0.6549–0.6652 | 1.04459 | within |
| [burstWarm](https://github.com/nickna/Conduit/actions/runs/47598587193) | Arm64 | 18 | CPU | — | — | — | 0.6249–0.6873 | 1.05405 | failed control |
| [burstWarm](https://github.com/nickna/Conduit/actions/runs/47598587193) | X64 | 18 | CPU | 118.79–230.53 | 87.16–156.39 | 0.6691–0.7260 | 0.6870–0.7533 | 1.01089 | within |
| [burstWarm repeat](https://github.com/nickna/Conduit/actions/runs/47603729734) | Arm64 | 18 | CPU | 158.07–167.90 | 103.69–108.58 | 0.6228–0.6713 | 0.6249–0.6873 | 1.04261 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47598596364) | Arm64 | 6 | CPU | 254.99–584.13 | 172.56–328.37 | 0.5552–0.6710 | 0.5418–0.5618 | 1.02976 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47598596364) | X64 | 6 | CPU | 591.63–687.42 | 276.54–306.25 | 0.4449–0.4707 | 0.4393–0.5195 | 1.01436 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47598580881) | Arm64 | 6 | bytes | 7,981,987–8,016,656 | 5,903,863–5,939,804 | 0.7396–0.7429 | 0.7389–0.7401 | 1.00243 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47598580881) | X64 | 6 | bytes | 7,978,019–8,005,029 | 5,895,417–5,904,563 | 0.7359–0.7397 | 0.7341–0.7409 | 1.00206 | within |
| [slowPair](https://github.com/nickna/Conduit/actions/runs/47598590064) | Arm64 | 18 | CPU | 316.69–320.87 | 197.40–200.70 | 0.6222–0.6290 | 0.5287–0.5353 | 1.00690 | within |
| [slowPair](https://github.com/nickna/Conduit/actions/runs/47598590064) | X64 | 18 | CPU | 480.32–730.47 | 269.55–367.10 | 0.4961–0.5587 | 0.4870–0.5806 | 1.01615 | within |
| [slowReader](https://github.com/nickna/Conduit/actions/runs/47598601382) | Arm64 | 6 | CPU | 84.57–131.40 | 48.08–74.44 | 0.5658–0.5863 | 0.5691–0.5800 | 1.01983 | within |
| [slowReader](https://github.com/nickna/Conduit/actions/runs/47598601382) | X64 | 6 | CPU | 146.56–169.41 | 83.70–87.08 | 0.5140–0.5757 | 0.5182–0.5632 | 1.01876 | within |

## Other limits

The [agreed limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929) require validated rate of at least 0.95. Completion p50 allows the larger of 5% or 2 ms. Readiness allows the larger of 10% or 50 ms. Apply the absolute allowances per pair before taking medians. A control above 1.05 leaves that metric unresolved throughout its set. The last column gives the largest control ratio across these five metrics, both directions and all jobs in the set. The x64 two-reader peak ratios remain descriptive because a peak control exceeded the limit. The index records each numerical decision separately. Only the dedicated instrumented jobs qualify managed bytes.

| Workload | Target | CPU | Rate | Completion p50 | Readiness | Peak | Largest control |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| burst10000 | Arm64 | 0.6297–0.6425 | 1.2716–1.4176 | 0.6958–0.7974 | 1.0177–1.0488 | 1.0160–1.0743 | 1.06294 |
| burst10000 | X64 | 0.3548–0.3604 | 1.6338–1.6800 | 0.5802–0.6090 | 1.0075–1.0108 | 1.0693–1.0920 | 1.03223 |
| burst10000 repeat | Arm64 | 0.6504–0.6584 | 1.3525–1.3701 | 0.7062–0.7347 | 1.0157–1.0264 | 1.0118–1.0148 | 1.04459 |
| burstWarm | Arm64 | — | — | — | — | — | 1.05405 |
| burstWarm | X64 | 0.6691–0.7260 | 1.1888–1.2628 | 0.7760–0.8090 | 1.0045–1.0194 | 0.9884–0.9955 | 1.01288 |
| burstWarm repeat | Arm64 | 0.6228–0.6713 | 1.2567–1.3308 | 0.7423–0.7771 | 1.0400–1.0473 | 0.9611–0.9792 | 1.04261 |
| paced1000 | Arm64 | 0.5552–0.6710 | 0.9891–0.9983 | 1.0026–1.0141 | 1.0109–1.0262 | 0.9813–0.9906 | 1.02976 |
| paced1000 | X64 | 0.4449–0.4707 | 0.9980–1.0072 | 0.9950–1.0094 | 1.0014–1.0384 | 0.9891–1.0139 | 1.01436 |
| slowPair | Arm64 | 0.6222–0.6290 | 0.9982–1.0015 | 0.9989–1.0053 | 1.0057–1.0189 | 0.9753–0.9869 | 1.00690 |
| slowPair | X64 | 0.4961–0.5587 | 0.9858–1.0132 | 0.9853–1.0123 | 1.0111–1.0210 | 0.9762–0.9826 | 1.05033 |
| slowReader | Arm64 | 0.5658–0.5863 | 0.9975–1.0026 | 0.9919–1.0036 | 1.0162–1.0304 | 0.9380–0.9523 | 1.01983 |
| slowReader | X64 | 0.5140–0.5757 | 0.9783–1.0004 | 0.9939–1.0157 | 0.9948–1.0272 | 0.9346–0.9519 | 1.01876 |

### Time to first content

First content has no release threshold. Identical copies can vary substantially here. The local client measures from request start to first content read. For each process, sort the validated elapsed times and take rank ceil(count / 2). Each time range covers host and arm medians of the process p50s in comparison jobs. Compute ratios within launch rounds before taking their median. The largest control covers both directions in every available job. Keep the instrumented bytes jobs separate. First-content control ratios are descriptive even above 1.05.

| Workload | Target | .NET 10 ms | .NET 11 ms | Candidate ratio | Largest control |
| --- | --- | ---: | ---: | ---: | ---: |
| burst10000 | Arm64 | 39.41–56.36 | 37.86–54.13 | 0.8991–0.9966 | 1.06402 |
| burst10000 | X64 | 45.23–50.92 | 45.18–46.07 | 0.9336–0.9877 | 1.10900 |
| burst10000 bytes | Arm64 | 45.57–48.43 | 41.87–49.03 | 0.8783–1.0109 | 1.05408 |
| burst10000 bytes | X64 | 39.87–64.77 | 42.95–64.44 | 0.9781–1.1075 | 1.22320 |
| burst10000 repeat | Arm64 | 49.24–56.05 | 47.29–50.58 | 0.8878–0.9720 | 1.04762 |
| burstWarm | Arm64 | — | — | — | 1.03171 |
| burstWarm | X64 | 36.20–44.56 | 33.67–43.61 | 0.9497–0.9847 | 1.02017 |
| burstWarm repeat | Arm64 | 37.57–39.83 | 35.69–38.41 | 0.9189–0.9769 | 1.04036 |
| paced1000 | Arm64 | 12.11–22.05 | 10.67–16.95 | 0.7693–0.8696 | 1.06131 |
| paced1000 | X64 | 20.42–23.27 | 15.81–16.28 | 0.7293–0.7869 | 1.08309 |
| paced1000 bytes | Arm64 | 18.15–26.52 | 15.22–20.23 | 0.7510–0.8507 | 1.04304 |
| paced1000 bytes | X64 | 16.23–17.03 | 12.98–14.00 | 0.7906–0.8209 | 1.04985 |
| slowPair | Arm64 | 19.61–20.60 | 18.93–19.84 | 0.9484–0.9937 | 1.04577 |
| slowPair | X64 | 25.85–32.88 | 23.97–28.54 | 0.8728–0.9481 | 1.05823 |
| slowReader | Arm64 | 20.84–28.81 | 19.72–27.84 | 0.9070–0.9928 | 1.04853 |
| slowReader | X64 | 28.97–35.36 | 26.91–31.09 | 0.8921–0.9622 | 1.08659 |

### x64 burst memory

Both short-burst comparison jobs used the Xeon 6975P-C. As in the [earlier pooled run](dotnet11-pooled-streaming.md), the candidate needed additional memory after eight warmups. The four median peak ratios ranged from 1.06933 to 1.09196, with paired increases of 22.0 to 29.2 MiB. All four passed the 1.10 limit, but the largest left little headroom. Three to seven individual ratios per comparison exceeded the limit. Include this increase in capacity planning.

After 320 warmups the separate sustained jobs on Xeon 6975P-C and EPYC 7763 had paired medians of 0.98837 to 0.99550. None of their individual peaks exceeded 1.10 times the reference. This observation is specific to that window.

Each row compares the candidate with one reference on one host. The two peak columns report medians of the process peaks. Differences use paired values in MiB. Growth is peak minus the working set at the start of that measured window, after warmup. Medians of these differences need not add up. The [observer](../../scripts/qualification/ObserverV2/StartupHook.cs) takes the maximum across start, end and periodic samples at a requested 100 ms interval. It can miss shorter spikes. The index includes every peak and launch order. The short and sustained runs use separate processes. Their windows also differ in length.

| Job | Reference | Reference peak MiB | Candidate peak MiB | Start difference | Peak difference | Growth difference | Peak ratio | Rounds above 1.10 |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| burst10000 15968935319 | fixed | 314.5 | 337.5 | +18.0 | +23.4 | +5.3 | 1.07413 | 3/18 |
| burst10000 15968935319 | copy | 314.8 | 337.5 | +15.3 | +22.0 | +5.3 | 1.06933 | 5/18 |
| burst10000 15968319278 | fixed | 314.6 | 342.3 | +21.9 | +29.2 | +6.9 | 1.09196 | 7/18 |
| burst10000 15968319278 | copy | 314.7 | 342.3 | +22.4 | +27.2 | +6.8 | 1.08652 | 6/18 |
| burstWarm 15969474091 | fixed | 367.9 | 366.0 | -0.3 | -4.0 | +1.2 | 0.98935 | 0/18 |
| burstWarm 15969474091 | copy | 366.8 | 366.0 | -0.6 | -4.4 | -1.5 | 0.98837 | 0/18 |
| burstWarm 15970456648 | fixed | 371.6 | 370.5 | -8.8 | -1.7 | +0.1 | 0.99550 | 0/18 |
| burstWarm 15970456648 | copy | 372.1 | 370.5 | -2.1 | -2.1 | +0.7 | 0.99444 | 0/18 |

### x64 two-reader memory

In [control 15967083990](https://github.com/nickna/Conduit/actions/runs/47598590064/artifacts/15967083990), the identical .NET 10 copies differed by 16.32 MiB at peak. The paired median ratio was 1.050330, above 1.05. All 23 processes without a generation 1 collection during the measured window peaked at 338.04–344.39 MiB. All 13 with one such collection peaked at 320.09–324.45 MiB. The fixed reference had 15 higher observations out of 18, while its copy had eight. This association does not establish why collection timing differed.

This peak result remains undecided. The candidate comparisons below are descriptive. Median paired differences were 5.91 to 8.06 MiB below the corresponding reference. While awaiting both comparisons, we chose to repeat this case if any peak median exceeded 1.08. None did. That follow-up choice does not change the 1.05 control limit or grant acceptance. The index records the generation 1 counts beside each peak in launch-round order.

| Job | CPU model | Reference | Reference peak MiB | Candidate peak MiB | Paired difference MiB | Ratio |
| --- | --- | --- | ---: | ---: | ---: | ---: |
| 15968459272 | AMD EPYC 7763 64-Core Processor | fixed | 338.12 | 329.36 | -8.06 | 0.976175 |
| 15968459272 | AMD EPYC 7763 64-Core Processor | copy | 338.81 | 329.36 | -7.63 | 0.977339 |
| 15968298883 | Intel(R) Xeon(R) 6975P-C | fixed | 339.10 | 332.85 | -5.91 | 0.982648 |
| 15968298883 | Intel(R) Xeon(R) 6975P-C | copy | 339.73 | 332.85 | -6.96 | 0.979547 |

## Exceptions

Fixed and copy are the identical references. Each failed control shows the spread across all observations. The index retains launch order and dispersion for failed controls, plus every individual decision.

| Workload | Target | ZIP | Metric | Pair | Median | Control range |
| --- | --- | --- | --- | --- | ---: | ---: |
| burst10000 | Arm64 | [15968821338](https://github.com/nickna/Conduit/actions/runs/47598593299/artifacts/15968821338) | cpu | copy/fixed | 1.062942 | 0.8973–1.1779 |
| burstWarm | Arm64 | [15966834881](https://github.com/nickna/Conduit/actions/runs/47598587193/artifacts/15966834881) | cpu | fixed/copy | 1.054047 | 0.8950–1.2231 |
| slowPair | X64 | [15967083990](https://github.com/nickna/Conduit/actions/runs/47598590064/artifacts/15967083990) | peak | fixed/copy | 1.050330 | 0.9325–1.0667 |

The table below keeps all observations for each failed control, in run order. A is fixed, B is copy and C is the candidate. The order split groups pairs by which reference launched first. MAD is the median absolute deviation of the ratios. These small groups describe variation and cannot establish a cause.

| ZIP and metric | Launch order | Ratios in that order | MAD | Median A first | Median B first |
| --- | --- | --- | ---: | ---: | ---: |
| 15968821338 cpu | ABC CBA BCA ACB CAB BAC BAC CAB ACB BCA CBA ABC ACB CAB BAC ABC CBA BCA | 1.1201, 1.1779, 1.0641, 1.0475, 0.9979, 1.1087, 1.0902, 1.0618, 1.0358, 0.9996, 1.0957, 0.9890, 1.0796, 0.9854, 0.9378, 0.8973, 1.1116, 1.0807 | 0.0472 | 1.0358 | 1.0902 |
| 15966834881 cpu | AB BA AB BA AB BA BA AB BA AB BA AB AB BA AB BA AB BA | 1.0772, 0.8950, 1.2231, 1.1125, 1.1481, 1.0644, 0.9773, 1.1798, 0.9120, 1.0728, 1.0474, 0.9969, 1.0006, 0.9140, 0.9609, 1.0062, 1.1731, 1.0606 | 0.0676 | 1.0772 | 1.0062 |
| 15967083990 peak | AB BA AB BA AB BA BA AB BA AB BA AB AB BA AB BA AB BA | 0.9991, 1.0667, 0.9969, 1.0558, 1.0023, 1.0562, 0.9900, 1.0586, 1.0555, 1.0531, 0.9481, 1.0608, 1.0558, 1.0576, 0.9984, 0.9325, 0.9437, 1.0475 | 0.0134 | 1.0023 | 1.0555 |

### Skipped comparisons

* [Arm64 burstWarm](https://github.com/nickna/Conduit/actions/runs/47598587193/job/145935636944) had no comparison jobs after a control job failed. Only the available controls contribute observations. This set has no candidate result.

## Native hosts

Links open original job archives in block order. Each link identifies a separate job. These runs use the general x64 and Arm64 pools. Keep processor-specific follow-ups separate. The index retains the full processor descriptions and counts.

| Workload | Target | Control hosts | Comparison hosts |
| --- | --- | --- | --- |
| burst10000 | Arm64 | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47598593299/artifacts/15966598959), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47598593299/artifacts/15966759341) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47598593299/artifacts/15969130742), [Neoverse-V3](https://github.com/nickna/Conduit/actions/runs/47598593299/artifacts/15968821338) |
| burst10000 | X64 | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47598593299/artifacts/15967621471), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47598593299/artifacts/15967188959) | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47598593299/artifacts/15968935319), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47598593299/artifacts/15968319278) |
| burst10000 bytes | Arm64 | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47598584179/artifacts/15967235409), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47598584179/artifacts/15966701074) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47598584179/artifacts/15967304369), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47598584179/artifacts/15967686700) |
| burst10000 bytes | X64 | [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47598584179/artifacts/15967056656), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47598584179/artifacts/15966268626) | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47598584179/artifacts/15967354365), [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47598584179/artifacts/15967896214) |
| burst10000 repeat | Arm64 | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47604953501/artifacts/15969383066), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47604953501/artifacts/15969398133) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47604953501/artifacts/15970443772), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47604953501/artifacts/15970269535) |
| burstWarm | Arm64 | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47598587193/artifacts/15966834881), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47598587193/artifacts/15968055234) | — |
| burstWarm | X64 | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47598587193/artifacts/15968590230), [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47598587193/artifacts/15967642613) | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47598587193/artifacts/15969474091), [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47598587193/artifacts/15970456648) |
| burstWarm repeat | Arm64 | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47603729734/artifacts/15969184334), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47603729734/artifacts/15969274258) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47603729734/artifacts/15971990674), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47603729734/artifacts/15971082336) |
| paced1000 | Arm64 | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47598596364/artifacts/15966847609), [Neoverse-V3](https://github.com/nickna/Conduit/actions/runs/47598596364/artifacts/15967066892) | [Neoverse-V3](https://github.com/nickna/Conduit/actions/runs/47598596364/artifacts/15967800789), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47598596364/artifacts/15968300535) |
| paced1000 | X64 | [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47598596364/artifacts/15967370911), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47598596364/artifacts/15966468822) | [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47598596364/artifacts/15967851341), [XEON PLATINUM 8573C](https://github.com/nickna/Conduit/actions/runs/47598596364/artifacts/15968085282) |
| paced1000 bytes | Arm64 | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47598580881/artifacts/15967155662), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47598580881/artifacts/15966866042) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47598580881/artifacts/15967710301), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47598580881/artifacts/15966824389) |
| paced1000 bytes | X64 | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47598580881/artifacts/15967310135), [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47598580881/artifacts/15966621855) | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47598580881/artifacts/15966583775), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47598580881/artifacts/15967700080) |
| slowPair | Arm64 | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47598590064/artifacts/15966549842), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47598590064/artifacts/15967636224) | [Neoverse-V3](https://github.com/nickna/Conduit/actions/runs/47598590064/artifacts/15968267753), [Neoverse-V3](https://github.com/nickna/Conduit/actions/runs/47598590064/artifacts/15967929713) |
| slowPair | X64 | [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47598590064/artifacts/15967456649), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47598590064/artifacts/15967083990) | [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47598590064/artifacts/15968459272), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47598590064/artifacts/15968298883) |
| slowReader | Arm64 | [Neoverse-V3](https://github.com/nickna/Conduit/actions/runs/47598601382/artifacts/15966742567), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47598601382/artifacts/15967407521) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47598601382/artifacts/15967684231), [Neoverse-V3](https://github.com/nickna/Conduit/actions/runs/47598601382/artifacts/15968307097) |
| slowReader | X64 | [EPYC 9V74](https://github.com/nickna/Conduit/actions/runs/47598601382/artifacts/15966763600), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47598601382/artifacts/15967292869) | [Xeon Platinum 8370C](https://github.com/nickna/Conduit/actions/runs/47598601382/artifacts/15968630461), [EPYC 9V74](https://github.com/nickna/Conduit/actions/runs/47598601382/artifacts/15968112345) |

## Verification

Across 62 measured jobs, all 68,112 measured requests validated. Including 147,720 warmups across all arms, the drained ledger debit and logged cost each matched USD 16.18740000 at USD 0.000075 per request. No held balance, indeterminate cost or missing known provider charge remained. Allocation checks use the [pinned calibration and heap correction](../../scripts/qualification/Allocation/README.md), which depends on unsupported runtime internals.

The [replay index](dotnet11-isolated-streaming.json) links every original ZIP and binds its digest, source, harness, host, financials and per-metric result. Use LF catalogs and the [offline verifier](https://github.com/nickna/Conduit/blob/4f333a6d6886411af1243c46863d04d9b4b26c32/scripts/qualification/replay_stream.py) with each completed archive. The command reproduces recorded decisions, including failures. Some downloads reused identical bytes from previous ZIPs. Every complete ZIP matched the original GitHub byte count and SHA-256 before replay.

```sh
python3 scripts/qualification/replay_stream.py --index evidence/dotnet11-qualification/dotnet11-isolated-streaming.json ORIGINAL.zip
```
