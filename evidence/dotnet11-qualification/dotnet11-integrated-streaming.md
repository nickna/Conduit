# Streaming after integrating batch inference

All 18 primary workload and architecture results met their limits with valid controls. **One secondary result was mixed.** For the short x64 burst, one of four candidate peak working set comparisons exceeded the 1.10 limit. The identical-copy controls held. These measurements grant no exception.

* In the short burst, validated throughput rose by 51–72% on x64 and 32–43% on ARM64. Managed allocation fell by about 29% per validated stream on both architectures.
* In the paced 1,000-chunk workload, managed allocation fell by about 24% per stream on both targets. Completion p50 stayed within 3% of the reference across all eight comparisons.
* The two-reader CPU ratios were 0.51–0.57 on x64 and 0.53 on ARM64. The 18-round studies use the same per-metric limits as the shorter studies.

The [integrated revision](https://github.com/nickna/Conduit/commit/d5a5852bea5ca3b6428d71ad0c912c580ca655f1) supplies both the .NET 11.0.0 candidate and the [measurement harness](https://github.com/nickna/Conduit/tree/d5a5852bea5ca3b6428d71ad0c912c580ca655f1/scripts/qualification). These synthetic streaming workloads exercise the managed Release Gateway after integration. Batch inference traffic is outside their scope. All comparisons use two identical copies of [corrected .NET 10.0.15](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) on the same native Linux host.

As in the [earlier filtered trial](dotnet11-filtered-streaming.md), the Gateway excludes the async profiler from the Prometheus EventCounter subscription. Only the candidate Gateway sets `System.Runtime.TieredPGO=false` in published configurations. This check covers published files. It does not probe every possible environment override.

## Primary results

The four-client short runs send eight warmups followed by 12 paced streams of 1,000 chunks or 16 bursts of 10,000 chunks. The sustained burst uses 320 warmups and 96 measured streams. The slow readers use two clients (1 warmup, 10 measured) or eight (16 warmups, 80 measured). The standard64 and enhanced64 cases each transfer one 10,000-chunk stream without warmup, requesting a 64 KiB receive buffer. Linux reported 128 KiB. The [index](dotnet11-integrated-streaming.json) retains each full workload definition.

Each complete set uses two independent control jobs and two comparison jobs. The two-reader, sustained burst and standard64 sets use 18 paired rounds per job by design. Other sets use six. Every six-round cycle balances launch order. Each arm starts a new Gateway process per round. Keep each host and each reference comparison separate.

The two cost columns span the per-arm medians in comparison jobs. CPU is process milliseconds per validated stream, allocation is managed bytes per validated stream and peak is sampled working set in MiB. The ratio range covers four medians of within-round candidate/reference ratios. CPU and allocation allow 1.05, peak allows 1.10. Largest control covers both reference directions across all available jobs. A dash indicates missing comparisons.

| Workload | Target | Rounds | Metric | .NET 10 | .NET 11 | Candidate ratio | Largest control | Result |
| --- | --- | ---: | --- | ---: | ---: | ---: | ---: | --- |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47572201370) | Arm64 | 6 | CPU | 586.09–675.22 | 392.68–444.50 | 0.6379–0.6700 | 1.04166 | within |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47572201370) | X64 | 6 | CPU | 470.65–865.32 | 171.39–437.14 | 0.3566–0.5131 | 1.01212 | within |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47572204632) | Arm64 | 6 | bytes | 60,227,142–60,232,220 | 42,564,266–42,576,231 | 0.7067–0.7068 | 1.00025 | within |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47572204632) | X64 | 6 | bytes | 59,902,540–59,921,185 | 42,740,168–42,745,483 | 0.7131–0.7134 | 1.00026 | within |
| [burstWarm](https://github.com/nickna/Conduit/actions/runs/47572399025) | Arm64 | 18 | CPU | 146.85–165.45 | 98.18–102.56 | 0.6548–0.6738 | 1.03972 | within |
| [burstWarm](https://github.com/nickna/Conduit/actions/runs/47572399025) | X64 | 18 | CPU | 129.00–224.64 | 89.84–149.40 | 0.6635–0.6926 | 1.01035 | within |
| [enhanced64](https://github.com/nickna/Conduit/actions/runs/47572411187) | Arm64 | 6 | peak | 330.05–330.66 | 347.18–347.50 | 1.0469–1.0558 | 1.00821 | within |
| [enhanced64](https://github.com/nickna/Conduit/actions/runs/47572411187) | X64 | 6 | peak | 319.93–321.37 | 334.71–336.21 | 1.0428–1.0479 | 1.02782 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47572208122) | Arm64 | 6 | CPU | 579.04–592.95 | 315.39–320.01 | 0.5329–0.5449 | 1.02846 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47572208122) | X64 | 6 | CPU | 525.85–603.14 | 224.25–286.66 | 0.4238–0.4840 | 1.02483 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47572211993) | Arm64 | 6 | bytes | 7,980,235–7,998,482 | 6,065,914–6,083,015 | 0.7581–0.7602 | 1.00186 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47572211993) | X64 | 6 | bytes | 7,983,132–8,018,735 | 6,069,185–6,104,633 | 0.7602–0.7636 | 1.00153 | within |
| [slowPair](https://github.com/nickna/Conduit/actions/runs/47572197790) | Arm64 | 18 | CPU | 582.06–613.02 | 305.15–325.13 | 0.5257–0.5318 | 1.00550 | within |
| [slowPair](https://github.com/nickna/Conduit/actions/runs/47572197790) | X64 | 18 | CPU | 452.61–569.41 | 258.37–289.14 | 0.5067–0.5662 | 1.01317 | within |
| [slowReader](https://github.com/nickna/Conduit/actions/runs/47572402054) | Arm64 | 6 | CPU | 134.46–136.78 | 76.50–78.05 | 0.5676–0.5709 | 1.01819 | within |
| [slowReader](https://github.com/nickna/Conduit/actions/runs/47572402054) | X64 | 6 | CPU | 93.98–110.72 | 54.42–62.02 | 0.5616–0.5793 | 1.01721 | within |
| [standard64](https://github.com/nickna/Conduit/actions/runs/47572407000) | Arm64 | 18 | CPU | 7745.34–8085.64 | 6098.54–6218.81 | 0.7660–0.7895 | 1.01872 | within |
| [standard64](https://github.com/nickna/Conduit/actions/runs/47572407000) | X64 | 18 | CPU | 6133.50–9372.73 | 4576.56–6620.13 | 0.6957–0.7414 | 1.04560 | within |

## Other limits

The [agreed limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929) require validated rate of at least 0.95. Completion p50 allows the larger of 5% or 2 ms. Readiness allows the larger of 10% or 50 ms. Apply the absolute allowances per pair before taking medians. A control above 1.05 leaves that metric unresolved throughout its set. The index records each numerical decision separately. Only the dedicated instrumented jobs qualify managed bytes.

| Workload | Target | CPU | Rate | Completion p50 | Readiness | Peak |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| burst10000 | Arm64 | 0.6379–0.6700 | 1.3249–1.4263 | 0.7024–0.7354 | 1.0160–1.0472 | 1.0156–1.0779 |
| burst10000 | X64 | 0.3566–0.5131 | 1.5113–1.7150 | 0.5289–0.6602 | 0.9979–1.0214 | 1.0128–1.1155 |
| burstWarm | Arm64 | 0.6548–0.6738 | 1.2670–1.2939 | 0.7576–0.7740 | 1.0176–1.0308 | 0.9551–0.9837 |
| burstWarm | X64 | 0.6635–0.6926 | 1.2029–1.2739 | 0.7586–0.7842 | 1.0077–1.0254 | 0.9772–1.0010 |
| enhanced64 | Arm64 | 0.6500–0.6658 | 0.9973–1.0027 | 0.9974–1.0028 | 1.0180–1.0597 | 1.0469–1.0558 |
| enhanced64 | X64 | 0.5589–0.6125 | 0.9890–1.0024 | 0.9979–1.0112 | 0.9715–1.0150 | 1.0428–1.0479 |
| paced1000 | Arm64 | 0.5329–0.5449 | 0.9744–1.0007 | 1.0031–1.0288 | 1.0281–1.0435 | 0.9854–1.0106 |
| paced1000 | X64 | 0.4238–0.4840 | 0.9799–0.9911 | 1.0126–1.0232 | 0.9979–1.0260 | 0.9854–0.9879 |
| slowPair | Arm64 | 0.5257–0.5318 | 0.9971–0.9986 | 1.0009–1.0015 | 1.0119–1.0242 | 0.9732–0.9789 |
| slowPair | X64 | 0.5067–0.5662 | 0.9788–1.0095 | 0.9820–1.0233 | 1.0037–1.0207 | 0.9792–0.9838 |
| slowReader | Arm64 | 0.5676–0.5709 | 0.9993–1.0004 | 1.0000–1.0045 | 1.0167–1.0486 | 0.9393–0.9612 |
| slowReader | X64 | 0.5616–0.5793 | 0.9787–1.0101 | 0.9909–1.0343 | 0.9847–1.0133 | 0.9351–0.9658 |
| standard64 | Arm64 | 0.7660–0.7895 | 1.0001–1.0019 | 0.9981–0.9999 | 1.0159–1.0443 | 1.0067–1.0147 |
| standard64 | X64 | 0.6957–0.7414 | 0.9827–1.0002 | 0.9998–1.0176 | 1.0010–1.0222 | 1.0087–1.0116 |

### Time to first content

First content has no release threshold. Identical copies can vary substantially here. The local client measures from request start to first content read. For each process, sort the validated elapsed times and take rank ceil(count / 2). Each time range covers host and arm medians of the process p50s in comparison jobs. Compute ratios within launch rounds before taking their median. The largest control covers both directions in every available job. Keep the instrumented bytes jobs separate.

| Workload | Target | .NET 10 ms | .NET 11 ms | Candidate ratio | Largest control |
| --- | --- | ---: | ---: | ---: | ---: |
| burst10000 | Arm64 | 43.47–55.19 | 45.24–51.81 | 0.8982–1.0892 | 1.20116 |
| burst10000 | X64 | 48.17–58.18 | 47.19–55.03 | 0.9661–1.0429 | 1.11823 |
| burst10000 bytes | Arm64 | 46.20–52.03 | 41.76–44.59 | 0.8378–0.9578 | 1.23518 |
| burst10000 bytes | X64 | 44.31–52.15 | 39.64–43.05 | 0.7961–0.9111 | 1.14191 |
| burstWarm | Arm64 | 35.05–39.81 | 33.87–38.44 | 0.9672–0.9810 | 1.02648 |
| burstWarm | X64 | 38.72–43.40 | 36.87–42.34 | 0.9162–0.9895 | 1.02289 |
| enhanced64 | Arm64 | 884.37–931.26 | 823.51–848.64 | 0.9182–0.9306 | 1.01273 |
| enhanced64 | X64 | 531.95–769.12 | 513.27–706.44 | 0.9077–0.9264 | 1.06574 |
| paced1000 | Arm64 | 21.05–22.96 | 16.17–17.03 | 0.7508–0.8034 | 1.07523 |
| paced1000 | X64 | 16.32–20.49 | 14.06–16.65 | 0.7961–0.8652 | 1.12077 |
| paced1000 bytes | Arm64 | 19.26–21.52 | 16.26–17.08 | 0.7719–0.9278 | 1.09078 |
| paced1000 bytes | X64 | 16.47–21.98 | 13.73–16.63 | 0.7181–0.8025 | 1.13850 |
| slowPair | Arm64 | 27.17–29.39 | 26.27–27.87 | 0.9315–0.9942 | 1.06099 |
| slowPair | X64 | 25.21–27.43 | 25.18–26.55 | 0.9379–1.0276 | 1.06524 |
| slowReader | Arm64 | 29.62–30.77 | 27.57–30.11 | 0.8970–1.0366 | 1.08191 |
| slowReader | X64 | 21.07–26.94 | 20.75–25.26 | 0.9112–1.0155 | 1.07373 |
| standard64 | Arm64 | 906.42–943.25 | 823.52–862.55 | 0.9093–0.9232 | 1.00626 |
| standard64 | X64 | 638.72–976.35 | 608.88–919.60 | 0.9247–0.9423 | 1.01587 |

### x64 burst memory

In the short burst, the Xeon 6975P-C comparison had a 339.3 MiB median candidate peak. Paired increases were 29.3 and 34.8 MiB. Against each copy, three of six individual ratios exceeded 1.10. The medians fell on different sides of that limit. Against the copy that missed, the median of candidate peak minus 1.10 times reference peak was +4.4 MiB. The decision uses the ratio.

Much of the difference was present after the eight warmups. Against that same copy, the median starting difference was +27.3 MiB and the median difference in growth during measurement was +3.9 MiB. The most recent GC reported more committed memory at the start on the candidate. That snapshot does not account for all resident memory or identify the cause. Both EPYC 7763 ratios passed.

The sustained comparison jobs used the same two processor models on separate runners. After 320 warmups the Xeon peak differences were −8.6 and −3.5 MiB. The EPYC differences were +0.4 and −2.2 MiB. All four sustained ratios met the limit. Those longer windows leave the original short-window miss open.

Each row compares the candidate with one reference on one host. The two peak columns report medians of the process peaks. Differences use paired values in MiB. Growth is peak minus the working set at the start of that measured window, after warmup. Medians of these differences need not add up. The [observer](../../scripts/qualification/ObserverV2/StartupHook.cs) takes the maximum across start, end and periodic samples at a requested 100 ms interval. It can miss shorter spikes. The index includes every peak and launch order. The short and sustained runs use separate processes. Their windows also differ in length.

| Job | Reference | Reference peak MiB | Candidate peak MiB | Start difference | Peak difference | Growth difference | Peak ratio | Rounds above 1.10 |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| burst10000 15957570994 | fixed | 316.7 | 322.7 | +5.1 | +5.8 | +1.3 | 1.01846 | 1/6 |
| burst10000 15957570994 | copy | 317.8 | 322.7 | +5.2 | +4.1 | +0.6 | 1.01279 | 0/6 |
| burst10000 15957390916 | fixed | 313.8 | 339.3 | +21.8 | +29.3 | +4.4 | 1.09489 | 3/6 |
| burst10000 15957390916 | copy | 304.3 | 339.3 | +27.3 | +34.8 | +3.9 | 1.11550 | 3/6 |
| burstWarm 15959712424 | fixed | 367.9 | 366.3 | -1.7 | -8.6 | +4.2 | 0.97715 | 0/18 |
| burstWarm 15959712424 | copy | 370.8 | 366.3 | -1.9 | -3.5 | -2.9 | 0.99062 | 0/18 |
| burstWarm 15960126363 | fixed | 371.2 | 371.9 | -10.1 | +0.4 | +6.8 | 1.00101 | 1/18 |
| burstWarm 15960126363 | copy | 374.5 | 371.9 | -7.3 | -2.2 | +4.8 | 0.99417 | 0/18 |

## Exceptions

Fixed and copy are the identical references. Every required control passed. In the mixed x64 short burst, the largest paired peak ratio between the copies was 1.00636 against the control limit of 1.05.

| Workload | Target | ZIP | Metric | Pair | Median | Control range |
| --- | --- | --- | --- | --- | ---: | ---: |
| burst10000 | X64 | [15957390916](https://github.com/nickna/Conduit/actions/runs/47572201370/artifacts/15957390916) | peak | candidate/copy | 1.115503 | — |

### Candidate observations outside budget

For each affected job, both reference comparisons are shown. The cost columns are separate arm medians. The difference and ratio columns use paired observations before taking medians. Negative cost differences mean the candidate used less. The recorded rounds remain in launch order.

| ZIP | Metric | Reference | .NET 10 | .NET 11 | Difference | Ratio | Ratios by round |
| --- | --- | --- | ---: | ---: | ---: | ---: | --- |
| 15957390916 | peak (MiB) | fixed | 313.83 | 339.25 | +29.28 | 1.094890 | 1.0862, 1.1123, 1.1035, 1.0678, 1.0796, 1.1521 |
| 15957390916 | peak (MiB) | copy | 304.26 | 339.25 | +34.82 | 1.115503 | 1.0192, 1.1849, 1.1822, 1.0791, 1.0818, 1.1492 |

## Native hosts

Links open original job archives in block order. Repeated model names identify separate jobs. The index retains the full processor descriptions and counts.

| Workload | Target | Control hosts | Comparison hosts |
| --- | --- | --- | --- |
| burst10000 | Arm64 | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572201370/artifacts/15956296900), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572201370/artifacts/15955299912) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572201370/artifacts/15957301781), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572201370/artifacts/15956303742) |
| burst10000 | X64 | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47572201370/artifacts/15955393022), [Xeon 6973P-C](https://github.com/nickna/Conduit/actions/runs/47572201370/artifacts/15956316529) | [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47572201370/artifacts/15957570994), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47572201370/artifacts/15957390916) |
| burst10000 bytes | Arm64 | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572204632/artifacts/15955914333), [Neoverse-V3](https://github.com/nickna/Conduit/actions/runs/47572204632/artifacts/15956081733) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572204632/artifacts/15956637959), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572204632/artifacts/15957053356) |
| burst10000 bytes | X64 | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47572204632/artifacts/15956052169), [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47572204632/artifacts/15955732929) | [EPYC 9V45](https://github.com/nickna/Conduit/actions/runs/47572204632/artifacts/15956868236), [EPYC 9V45](https://github.com/nickna/Conduit/actions/runs/47572204632/artifacts/15956707779) |
| burstWarm | Arm64 | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572399025/artifacts/15957900601), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572399025/artifacts/15957344590) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572399025/artifacts/15959598928), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572399025/artifacts/15958979020) |
| burstWarm | X64 | [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47572399025/artifacts/15956949884), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47572399025/artifacts/15957781211) | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47572399025/artifacts/15959712424), [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47572399025/artifacts/15960126363) |
| enhanced64 | Arm64 | [Neoverse-V3](https://github.com/nickna/Conduit/actions/runs/47572411187/artifacts/15956566089), [Neoverse-V3](https://github.com/nickna/Conduit/actions/runs/47572411187/artifacts/15956128128) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572411187/artifacts/15957198198), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572411187/artifacts/15957394266) |
| enhanced64 | X64 | [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47572411187/artifacts/15957105435), [EPYC 9V45](https://github.com/nickna/Conduit/actions/runs/47572411187/artifacts/15955479592) | [EPYC 9V74](https://github.com/nickna/Conduit/actions/runs/47572411187/artifacts/15958215252), [EPYC 9V45](https://github.com/nickna/Conduit/actions/runs/47572411187/artifacts/15956894338) |
| paced1000 | Arm64 | [Neoverse-V3](https://github.com/nickna/Conduit/actions/runs/47572208122/artifacts/15955907933), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572208122/artifacts/15955969186) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572208122/artifacts/15957880401), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572208122/artifacts/15956699952) |
| paced1000 | X64 | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47572208122/artifacts/15956560121), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47572208122/artifacts/15956545413) | [EPYC 9V74](https://github.com/nickna/Conduit/actions/runs/47572208122/artifacts/15956868515), [Xeon Platinum 8370C](https://github.com/nickna/Conduit/actions/runs/47572208122/artifacts/15957079292) |
| paced1000 bytes | Arm64 | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572211993/artifacts/15956293538), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572211993/artifacts/15956004401) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572211993/artifacts/15958265178), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572211993/artifacts/15957334857) |
| paced1000 bytes | X64 | [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47572211993/artifacts/15955804938), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47572211993/artifacts/15955653594) | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47572211993/artifacts/15957816342), [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47572211993/artifacts/15956639778) |
| slowPair | Arm64 | [Neoverse-V3](https://github.com/nickna/Conduit/actions/runs/47572197790/artifacts/15956407742), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572197790/artifacts/15956502124) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572197790/artifacts/15957918817), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572197790/artifacts/15957928514) |
| slowPair | X64 | [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47572197790/artifacts/15955879597), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47572197790/artifacts/15956332530) | [EPYC 9V74](https://github.com/nickna/Conduit/actions/runs/47572197790/artifacts/15958352725), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47572197790/artifacts/15958292349) |
| slowReader | Arm64 | [Neoverse-V3](https://github.com/nickna/Conduit/actions/runs/47572402054/artifacts/15956414303), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572402054/artifacts/15956991076) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572402054/artifacts/15957279664), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572402054/artifacts/15958033410) |
| slowReader | X64 | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47572402054/artifacts/15955909375), [Xeon 6973P-C](https://github.com/nickna/Conduit/actions/runs/47572402054/artifacts/15956279714) | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47572402054/artifacts/15957418992), [EPYC 9V45](https://github.com/nickna/Conduit/actions/runs/47572402054/artifacts/15958311137) |
| standard64 | Arm64 | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572407000/artifacts/15957755445), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572407000/artifacts/15957091548) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572407000/artifacts/15958777701), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47572407000/artifacts/15958992556) |
| standard64 | X64 | [EPYC 9V74](https://github.com/nickna/Conduit/actions/runs/47572407000/artifacts/15956912033), [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47572407000/artifacts/15956623527) | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47572407000/artifacts/15958931456), [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47572407000/artifacts/15958229244) |

## Verification

Across 72 measured jobs, all 54,960 measured requests validated. Including 121,320 warmups across all arms, the drained ledger debit and logged cost each matched USD 13.22100000 at USD 0.000075 per request. No held balance, indeterminate cost or missing known provider charge remained. Allocation checks use the [pinned calibration and heap correction](../../scripts/qualification/Allocation/README.md), which depends on unsupported runtime internals.

The [replay index](dotnet11-integrated-streaming.json) links every original ZIP and binds its digest, source, harness, host, financials and per-metric result. Use LF catalogs and the [offline verifier](https://github.com/nickna/Conduit/blob/d5a5852bea5ca3b6428d71ad0c912c580ca655f1/scripts/qualification/replay_stream.py) with each completed archive. The command reproduces recorded decisions, including failures. Some downloads reused identical bytes from previous ZIPs. Every complete ZIP matched the original GitHub byte count and SHA-256 before replay.

```sh
python3 scripts/qualification/replay_stream.py --index evidence/dotnet11-qualification/dotnet11-integrated-streaming.json ORIGINAL.zip
```
