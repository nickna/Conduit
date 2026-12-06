# Streaming with pooled spend reads

Both architectures have complete comparisons for all seven timed workloads and the two dedicated allocation checks. Every required control and candidate limit passed in those complete sets. Across the 56 timed reference comparisons, the median paired CPU ratio per stream ranged from 0.352 to 0.778 against corrected .NET 10. The 16 allocation comparisons ranged from 0.704 to 0.741. The largest median paired ratio for sampled peak memory was 1.08345 on x64, close to the 1.10 limit. These results apply to the measured Gateway workloads and hosts.

The first three x64 paced allocation sets each stopped at a control calibration. The fourth set needed one comparison job to run again after its own calibration stopped. All four failures occurred before traffic. They remain in the record with the successful controls. The completed fourth set uses the same source, six-round design, calibration and limits. Each result below uses only its own set.

The [pooled revision](https://github.com/nickna/Conduit/commit/ba8640fa226633c96ec85fadac4de7d45111f520) supplies both the .NET 11.0.0 candidate and the [measurement harness](https://github.com/nickna/Conduit/tree/ba8640fa226633c96ec85fadac4de7d45111f520/scripts/qualification). In the managed Release Gateway, the [default EF store](https://github.com/nickna/Conduit/blob/ba8640fa226633c96ec85fadac4de7d45111f520/Shared/ConduitLLM.Configuration/Repositories/EfVirtualKeyRuntimeStore.cs) leases a pooled context for each detached spend read. Each read still queries the database. All comparisons use two identical copies of [corrected .NET 10.0.15](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097) on the same native Linux host.

As in the [preceding integrated study](dotnet11-integrated-streaming.md), the Gateway excludes the async profiler from the Prometheus EventCounter subscription. In these jobs only the candidate Gateway sets `System.Runtime.TieredPGO=false` in published configurations. This check covers published files. It does not probe every possible environment override.

## Primary results

The four-client short runs send eight warmups followed by 12 paced streams of 1,000 chunks or 16 bursts of 10,000 chunks. The sustained burst uses 320 warmups and 96 measured streams. The slow readers use two clients (1 warmup, 10 measured) or eight (16 warmups, 80 measured). The standard64 and enhanced64 cases each transfer one 10,000-chunk stream without warmup, requesting a 64 KiB receive buffer. Linux reported 128 KiB. The [index](dotnet11-pooled-streaming.json) retains each full workload definition.

For x64 paced allocation, the unnumbered row is the original study and “repeat” is the second. Each complete set uses two independent control jobs and two comparison jobs. Before collection we chose 18 paired rounds for two readers, both burst timing windows and both receive-buffer workloads, where prior studies showed variation. Each allocation job and the other timing jobs use six. Every six-round cycle balances launch order. Each arm starts a new Gateway process per round. Keep each host and each reference comparison separate.

The two cost columns span the per-arm medians in comparison jobs. CPU is process milliseconds per validated stream, allocation is managed bytes per validated stream and peak is sampled working set in MiB. The ratio range covers four medians of within-round candidate/reference ratios. CPU and allocation allow 1.05, peak allows 1.10. Largest control covers both reference directions across all available jobs. A dash indicates missing comparisons.

| Workload | Target | Rounds | Metric | .NET 10 | .NET 11 | Candidate ratio | Largest control | Result |
| --- | --- | ---: | --- | ---: | ---: | ---: | ---: | --- |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47586213953) | Arm64 | 18 | CPU | 638.54–675.34 | 419.65–432.87 | 0.6549–0.6652 | 1.01313 | within |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47586213953) | X64 | 18 | CPU | 463.86–470.82 | 167.21–169.03 | 0.3515–0.3699 | 1.02527 | within |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47586230285) | Arm64 | 6 | bytes | 60,061,162–60,238,500 | 42,413,180–42,613,437 | 0.7041–0.7095 | 1.00056 | within |
| [burst10000](https://github.com/nickna/Conduit/actions/runs/47586230285) | X64 | 6 | bytes | 59,915,111–59,938,121 | 42,377,652–42,468,741 | 0.7071–0.7087 | 1.00022 | within |
| [burstWarm](https://github.com/nickna/Conduit/actions/runs/47586216126) | Arm64 | 18 | CPU | 154.22–169.31 | 104.61–106.10 | 0.6249–0.6873 | 1.04449 | within |
| [burstWarm](https://github.com/nickna/Conduit/actions/runs/47586216126) | X64 | 18 | CPU | 108.23–127.81 | 80.63–86.59 | 0.6870–0.7533 | 1.02169 | within |
| [enhanced64](https://github.com/nickna/Conduit/actions/runs/47586222380) | Arm64 | 18 | peak | 325.05–330.36 | 343.93–347.27 | 1.0460–1.0619 | 1.01047 | within |
| [enhanced64](https://github.com/nickna/Conduit/actions/runs/47586222380) | X64 | 18 | peak | 320.13–321.52 | 338.58–339.30 | 1.0544–1.0599 | 1.00362 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47586225804) | Arm64 | 6 | CPU | 584.54–599.85 | 323.04–337.23 | 0.5418–0.5618 | 1.02408 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47586225804) | X64 | 6 | CPU | 443.16–687.76 | 230.08–299.35 | 0.4393–0.5195 | 1.03350 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47586232555) | Arm64 | 6 | bytes | 7,976,407–8,013,823 | 5,908,794–5,919,309 | 0.7389–0.7401 | 1.00221 | within |
| [paced1000](https://github.com/nickna/Conduit/actions/runs/47586232555) | X64 | 6 | bytes | — | — | — | 1.00377 | incomplete |
| [paced1000 repeat](https://github.com/nickna/Conduit/actions/runs/47587132775) | X64 | 6 | bytes | — | — | — | 1.00266 | incomplete |
| [paced1000 third](https://github.com/nickna/Conduit/actions/runs/47589552868) | X64 | 6 | bytes | — | — | — | 1.00008 | incomplete |
| [paced1000 fourth](https://github.com/nickna/Conduit/actions/runs/47592356041) | X64 | 6 | bytes | 8,001,440–8,022,978 | 5,893,131–5,912,024 | 0.7341–0.7409 | 1.00289 | within |
| [slowPair](https://github.com/nickna/Conduit/actions/runs/47586141870) | Arm64 | 18 | CPU | 591.46–596.15 | 310.25–316.23 | 0.5287–0.5353 | 1.01163 | within |
| [slowPair](https://github.com/nickna/Conduit/actions/runs/47586141870) | X64 | 18 | CPU | 431.73–703.75 | 250.90–343.61 | 0.4870–0.5806 | 1.01265 | within |
| [slowReader](https://github.com/nickna/Conduit/actions/runs/47586228075) | Arm64 | 6 | CPU | 81.44–141.38 | 46.92–79.94 | 0.5691–0.5800 | 1.02874 | within |
| [slowReader](https://github.com/nickna/Conduit/actions/runs/47586228075) | X64 | 6 | CPU | 108.18–171.48 | 60.31–90.10 | 0.5182–0.5632 | 1.02317 | within |
| [standard64](https://github.com/nickna/Conduit/actions/runs/47586218730) | Arm64 | 18 | CPU | 4220.21–8082.41 | 3258.66–6169.48 | 0.7543–0.7783 | 1.01082 | within |
| [standard64](https://github.com/nickna/Conduit/actions/runs/47586218730) | X64 | 18 | CPU | 6473.14–9106.84 | 4629.79–6374.30 | 0.6980–0.7236 | 1.02569 | within |

## Other limits

The [agreed limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929) require validated rate of at least 0.95. Completion p50 allows the larger of 5% or 2 ms. Readiness allows the larger of 10% or 50 ms. Apply the absolute allowances per pair before taking medians. A control above 1.05 leaves that metric unresolved throughout its set. The last column gives the largest control ratio across these five metrics, both directions and all jobs in the set. The index records each numerical decision separately. Only the dedicated instrumented jobs qualify managed bytes.

| Workload | Target | CPU | Rate | Completion p50 | Readiness | Peak | Largest control |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| burst10000 | Arm64 | 0.6549–0.6652 | 1.3668–1.4008 | 0.6982–0.7287 | 1.0113–1.0373 | 1.0181–1.0471 | 1.01485 |
| burst10000 | X64 | 0.3515–0.3699 | 1.6332–1.6643 | 0.5815–0.5926 | 1.0091–1.0140 | 1.0776–1.0834 | 1.02527 |
| burstWarm | Arm64 | 0.6249–0.6873 | 1.2599–1.3091 | 0.7470–0.7810 | 1.0311–1.0446 | 0.9402–0.9771 | 1.04449 |
| burstWarm | X64 | 0.6870–0.7533 | 1.1605–1.2370 | 0.7850–0.8523 | 0.9744–1.0125 | 0.9866–0.9898 | 1.02169 |
| enhanced64 | Arm64 | 0.6484–0.6736 | 0.9979–1.0017 | 0.9982–1.0021 | 1.0172–1.0408 | 1.0460–1.0619 | 1.01929 |
| enhanced64 | X64 | 0.5949–0.6153 | 0.9822–1.0200 | 0.9804–1.0181 | 1.0125–1.0162 | 1.0544–1.0599 | 1.01485 |
| paced1000 | Arm64 | 0.5418–0.5618 | 0.9953–1.0042 | 0.9982–1.0075 | 1.0288–1.0416 | 0.9883–1.0110 | 1.02408 |
| paced1000 | X64 | 0.4393–0.5195 | 0.9920–1.0045 | 0.9979–1.0124 | 1.0078–1.0428 | 0.9837–0.9933 | 1.03350 |
| slowPair | Arm64 | 0.5287–0.5353 | 0.9972–0.9980 | 1.0000–1.0029 | 1.0146–1.0405 | 0.9734–0.9812 | 1.02961 |
| slowPair | X64 | 0.4870–0.5806 | 0.9962–0.9999 | 0.9989–1.0024 | 1.0045–1.0383 | 0.9759–0.9847 | 1.01824 |
| slowReader | Arm64 | 0.5691–0.5800 | 0.9964–1.0007 | 0.9935–1.0007 | 1.0054–1.0502 | 0.9319–0.9495 | 1.02874 |
| slowReader | X64 | 0.5182–0.5632 | 1.0015–1.0147 | 0.9851–0.9977 | 1.0105–1.0346 | 0.9429–0.9611 | 1.02317 |
| standard64 | Arm64 | 0.7543–0.7783 | 0.9987–1.0009 | 0.9991–1.0013 | 1.0054–1.0400 | 1.0052–1.0144 | 1.01082 |
| standard64 | X64 | 0.6980–0.7236 | 0.9931–1.0022 | 0.9979–1.0070 | 1.0143–1.0449 | 1.0113–1.0143 | 1.02569 |

### Time to first content

First content has no release threshold. Identical copies can vary substantially here. The local client measures from request start to first content read. For each process, sort the validated elapsed times and take rank ceil(count / 2). Each time range covers host and arm medians of the process p50s in comparison jobs. Compute ratios within launch rounds before taking their median. The largest control covers both directions in every available job. Keep the instrumented bytes jobs separate. First-content control ratios are descriptive even above 1.05.

| Workload | Target | .NET 10 ms | .NET 11 ms | Candidate ratio | Largest control |
| --- | --- | ---: | ---: | ---: | ---: |
| burst10000 | Arm64 | 49.12–52.53 | 45.18–45.97 | 0.8314–0.9243 | 1.09039 |
| burst10000 | X64 | 45.00–47.73 | 43.98–47.17 | 0.9713–1.0047 | 1.08730 |
| burst10000 bytes | Arm64 | 41.71–55.48 | 38.85–47.87 | 0.8476–0.8921 | 1.19149 |
| burst10000 bytes | X64 | 46.87–52.14 | 47.07–51.00 | 0.8845–1.0792 | 1.11712 |
| burstWarm | Arm64 | 36.16–38.60 | 34.04–37.77 | 0.9054–0.9831 | 1.01463 |
| burstWarm | X64 | 38.03–41.48 | 35.89–37.90 | 0.9190–0.9561 | 1.06420 |
| enhanced64 | Arm64 | 827.83–948.41 | 775.23–871.14 | 0.9268–0.9379 | 1.01686 |
| enhanced64 | X64 | 657.49–665.14 | 620.07–620.57 | 0.9264–0.9501 | 1.00675 |
| paced1000 | Arm64 | 20.32–24.97 | 16.77–18.60 | 0.7425–0.8289 | 1.10342 |
| paced1000 | X64 | 16.56–21.01 | 14.89–15.96 | 0.7635–0.8497 | 1.06608 |
| paced1000 bytes | Arm64 | 18.77–21.53 | 15.73–17.44 | 0.8246–0.8618 | 1.13559 |
| paced1000 bytes | X64 | — | — | — | 1.01603 |
| paced1000 bytes repeat | X64 | — | — | — | 1.08625 |
| paced1000 bytes third | X64 | — | — | — | 1.03548 |
| paced1000 bytes fourth | X64 | 20.17–22.49 | 16.60–16.80 | 0.7297–0.8665 | 1.13013 |
| slowPair | Arm64 | 27.48–28.44 | 26.18–27.00 | 0.9162–0.9641 | 1.04760 |
| slowPair | X64 | 24.16–30.45 | 23.87–27.95 | 0.8708–0.9854 | 1.02991 |
| slowReader | Arm64 | 19.41–32.39 | 19.09–29.91 | 0.9200–0.9943 | 1.04309 |
| slowReader | X64 | 24.45–35.42 | 23.60–33.35 | 0.9506–1.0088 | 1.07525 |
| standard64 | Arm64 | 483.42–949.96 | 467.35–864.75 | 0.9199–0.9622 | 1.01055 |
| standard64 | X64 | 659.81–924.13 | 620.80–875.92 | 0.9251–0.9618 | 1.01414 |

### x64 burst memory

The [earlier short burst](dotnet11-integrated-streaming.md) had one Xeon 6975P-C comparison above 1.10. Its separate [18-round follow-up](dotnet11-integrated-burst.md) met the limit with little margin. Both pooled short-burst comparison jobs also used the Xeon 6975P-C. Here all four medians met the limit, with increases of 7.76% to 8.34% (24.4 to 26.2 MiB). Median differences at the start of the measured window were already 19.1 to 21.6 MiB. Four or five of 18 individual ratios exceeded 1.10 in each comparison. Keep the added memory in capacity estimates. These studies ran on separate hosts and cannot isolate the effect of context pooling.

The sustained comparisons used one Xeon 6975P-C and one EPYC 9V45. Here paired peaks ranged from 0.98657 to 0.98979 times the reference, with no individual exceedance. This covers the longer window after 320 warmups. It does not establish a bound on startup peaks or long-running memory use.

Each row compares the candidate with one reference on one host. The two peak columns report medians of the process peaks. Differences use paired values in MiB. Growth is peak minus the working set at the start of that measured window, after warmup. Medians of these differences need not add up. The [observer](../../scripts/qualification/ObserverV2/StartupHook.cs) takes the maximum across start, end and periodic samples at a requested 100 ms interval. It can miss shorter spikes. The index includes every peak and launch order. The short and sustained runs use separate processes. Their windows also differ in length.

| Job | Reference | Reference peak MiB | Candidate peak MiB | Start difference | Peak difference | Growth difference | Peak ratio | Rounds above 1.10 |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| burst10000 15962624726 | fixed | 314.6 | 338.5 | +21.2 | +24.4 | +4.6 | 1.07761 | 5/18 |
| burst10000 15962624726 | copy | 314.6 | 338.5 | +21.6 | +25.4 | +4.3 | 1.08025 | 5/18 |
| burst10000 15963241944 | fixed | 314.3 | 340.4 | +19.1 | +26.2 | +5.7 | 1.08345 | 4/18 |
| burst10000 15963241944 | copy | 314.5 | 340.4 | +20.0 | +26.1 | +5.7 | 1.08258 | 4/18 |
| burstWarm 15964126818 | fixed | 356.9 | 351.9 | +4.1 | -4.7 | -6.7 | 0.98687 | 0/18 |
| burstWarm 15964126818 | copy | 353.0 | 351.9 | +8.5 | -4.1 | -14.5 | 0.98831 | 0/18 |
| burstWarm 15964686339 | fixed | 367.0 | 369.9 | -0.2 | -3.7 | +1.7 | 0.98979 | 0/18 |
| burstWarm 15964686339 | copy | 372.5 | 369.9 | -1.1 | -5.0 | -1.3 | 0.98657 | 0/18 |

### Skipped comparisons

* [X64 paced1000 bytes](https://github.com/nickna/Conduit/actions/runs/47586232555/job/145891394626) had no comparison jobs after a control job failed. Only the available controls contribute observations. This set has no candidate result.
* [X64 paced1000 bytes repeat](https://github.com/nickna/Conduit/actions/runs/47587132775/job/145893721639) had no comparison jobs after a control job failed. Only the available controls contribute observations. This set has no candidate result.
* [X64 paced1000 bytes third](https://github.com/nickna/Conduit/actions/runs/47589552868/job/145899793239) had no comparison jobs after a control job failed. Only the available controls contribute observations. This set has no candidate result.

### Fourth x64 paced allocation set

Only comparison 1 ran again after its first calibration stopped before any workload. The other three jobs retained their original measurements. GitHub lists those jobs under new identifiers on the second attempt with identical runners, timestamps and steps. The index maps those listings to their original receipts. No measured result was replaced.

| Attempt | Job | Archive | Result |
| --- | --- | --- | --- |
| 1 | [control block 1](https://github.com/nickna/Conduit/actions/runs/47592356041/job/145901412478) | [15963968148](https://github.com/nickna/Conduit/actions/runs/47592356041/artifacts/15963968148) | success |
| 1 | [control block 2](https://github.com/nickna/Conduit/actions/runs/47592356041/job/145901412623) | [15964186499](https://github.com/nickna/Conduit/actions/runs/47592356041/artifacts/15964186499) | success |
| 1 | [comparison block 2](https://github.com/nickna/Conduit/actions/runs/47592356041/job/145908866980) | [15964682654](https://github.com/nickna/Conduit/actions/runs/47592356041/artifacts/15964682654) | success |
| 1 | [comparison block 1](https://github.com/nickna/Conduit/actions/runs/47592356041/job/145908867021) | [15964746011](https://github.com/nickna/Conduit/actions/runs/47592356041/artifacts/15964746011) | failure |
| 2 | [comparison block 1](https://github.com/nickna/Conduit/actions/runs/47592356041/job/145913491598) | [15965610734](https://github.com/nickna/Conduit/actions/runs/47592356041/artifacts/15965610734) | success |

### Incomplete collections

Each calibration runs before the workload in a separate process. It must show a real omission in the raw counter and agreement within 1% of independent thread totals on every corrected attempt. The index retains every failed calibration record, including the original job and archive identifiers and digests. A failed probe has no measured window to replay.

* [stream-X64-paced1000-precise-stream-control-2](https://github.com/nickna/Conduit/actions/runs/47586232555/job/145881800871) stopped before measurement. Its [archive](https://github.com/nickna/Conduit/actions/runs/47586232555/artifacts/15960237207) records 12 calibration attempts. All attempts agreed with independent thread counts but none exercised omitted bytes. No workload ran.
* [stream-X64-paced1000-precise-stream-control-2](https://github.com/nickna/Conduit/actions/runs/47587132775/job/145884701056) stopped before measurement. Its [archive](https://github.com/nickna/Conduit/actions/runs/47587132775/artifacts/15961683173) records 12 calibration attempts. All attempts agreed with independent thread counts but none exercised omitted bytes. No workload ran.
* [stream-X64-paced1000-precise-stream-control-1](https://github.com/nickna/Conduit/actions/runs/47589552868/job/145893722273) stopped before measurement. Its [archive](https://github.com/nickna/Conduit/actions/runs/47589552868/artifacts/15962442273) records 12 calibration attempts. All attempts agreed with independent thread counts but none exercised omitted bytes. No workload ran.
* [stream-X64-paced1000-precise-stream-comparison-1](https://github.com/nickna/Conduit/actions/runs/47592356041/job/145908867021) stopped before measurement. Its [archive](https://github.com/nickna/Conduit/actions/runs/47592356041/artifacts/15964746011) records 12 calibration attempts. All attempts agreed with independent thread counts but none exercised omitted bytes. No workload ran.

## Native hosts

Links open original job archives in block order. Each link identifies a separate job. These runs use the general x64 and Arm64 pools. Keep processor-specific follow-ups separate. The index retains the full processor descriptions and counts.

| Workload | Target | Control hosts | Comparison hosts |
| --- | --- | --- | --- |
| burst10000 | Arm64 | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586213953/artifacts/15960589712), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586213953/artifacts/15961207923) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586213953/artifacts/15963580810), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586213953/artifacts/15963032673) |
| burst10000 | X64 | [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47586213953/artifacts/15961237335), [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47586213953/artifacts/15962030374) | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47586213953/artifacts/15962624726), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47586213953/artifacts/15963241944) |
| burst10000 bytes | Arm64 | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586230285/artifacts/15961223214), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586230285/artifacts/15962245540) | [Neoverse-V3](https://github.com/nickna/Conduit/actions/runs/47586230285/artifacts/15962143565), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586230285/artifacts/15962671925) |
| burst10000 bytes | X64 | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47586230285/artifacts/15961064393), [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47586230285/artifacts/15961473524) | [EPYC 9V74](https://github.com/nickna/Conduit/actions/runs/47586230285/artifacts/15962823201), [EPYC 9V45](https://github.com/nickna/Conduit/actions/runs/47586230285/artifacts/15962508627) |
| burstWarm | Arm64 | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586216126/artifacts/15962496583), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586216126/artifacts/15962377787) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586216126/artifacts/15963724407), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586216126/artifacts/15964711961) |
| burstWarm | X64 | [EPYC 9V45](https://github.com/nickna/Conduit/actions/runs/47586216126/artifacts/15962140581), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47586216126/artifacts/15962560528) | [EPYC 9V45](https://github.com/nickna/Conduit/actions/runs/47586216126/artifacts/15964126818), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47586216126/artifacts/15964686339) |
| enhanced64 | Arm64 | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586222380/artifacts/15961527432), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586222380/artifacts/15962306179) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586222380/artifacts/15963922408), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586222380/artifacts/15963663408) |
| enhanced64 | X64 | [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47586222380/artifacts/15961617967), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47586222380/artifacts/15961382896) | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47586222380/artifacts/15963109711), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47586222380/artifacts/15963463536) |
| paced1000 | Arm64 | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586225804/artifacts/15961537531), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586225804/artifacts/15961861601) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586225804/artifacts/15962886168), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586225804/artifacts/15962379488) |
| paced1000 | X64 | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47586225804/artifacts/15962050315), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47586225804/artifacts/15962190164) | [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47586225804/artifacts/15962855398), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47586225804/artifacts/15962302278) |
| paced1000 bytes | Arm64 | [Neoverse-V3](https://github.com/nickna/Conduit/actions/runs/47586232555/artifacts/15962115913), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586232555/artifacts/15961344231) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586232555/artifacts/15963316083), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586232555/artifacts/15962927109) |
| paced1000 bytes | X64 | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47586232555/artifacts/15961437622) | — |
| paced1000 bytes repeat | X64 | [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47587132775/artifacts/15962222287) | — |
| paced1000 bytes third | X64 | [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47589552868/artifacts/15962539271) | — |
| paced1000 bytes fourth | X64 | [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47592356041/artifacts/15963968148), [EPYC 9V74](https://github.com/nickna/Conduit/actions/runs/47592356041/artifacts/15964186499) | [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47592356041/artifacts/15965610734), [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47592356041/artifacts/15964682654) |
| slowPair | Arm64 | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586141870/artifacts/15961681358), [Neoverse-V3](https://github.com/nickna/Conduit/actions/runs/47586141870/artifacts/15961123773) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586141870/artifacts/15963605546), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586141870/artifacts/15963301717) |
| slowPair | X64 | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47586141870/artifacts/15961596348), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47586141870/artifacts/15961092957) | [EPYC 9V45](https://github.com/nickna/Conduit/actions/runs/47586141870/artifacts/15962654276), [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47586141870/artifacts/15962578885) |
| slowReader | Arm64 | [Neoverse-V3](https://github.com/nickna/Conduit/actions/runs/47586228075/artifacts/15961842411), [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586228075/artifacts/15962171341) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586228075/artifacts/15963447197), [Neoverse-V3](https://github.com/nickna/Conduit/actions/runs/47586228075/artifacts/15963352133) |
| slowReader | X64 | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47586228075/artifacts/15961129756), [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47586228075/artifacts/15962146453) | [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47586228075/artifacts/15962579514), [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47586228075/artifacts/15963945426) |
| standard64 | Arm64 | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586218730/artifacts/15962305238), [Neoverse-V3](https://github.com/nickna/Conduit/actions/runs/47586218730/artifacts/15962160312) | [Neoverse-N2](https://github.com/nickna/Conduit/actions/runs/47586218730/artifacts/15963706605), [Neoverse-V3](https://github.com/nickna/Conduit/actions/runs/47586218730/artifacts/15963298523) |
| standard64 | X64 | [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47586218730/artifacts/15960994440), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47586218730/artifacts/15962075606) | [EPYC 7763](https://github.com/nickna/Conduit/actions/runs/47586218730/artifacts/15963891318), [Xeon 6975P-C](https://github.com/nickna/Conduit/actions/runs/47586218730/artifacts/15963676754) |

## Verification

Across 75 measured jobs, all 59,472 measured requests validated. Including 123,528 warmups across all arms, the drained ledger debit and logged cost each matched USD 13.72500000 at USD 0.000075 per request. No held balance, indeterminate cost or missing known provider charge remained. Allocation checks use the [pinned calibration and heap correction](../../scripts/qualification/Allocation/README.md), which depends on unsupported runtime internals.

The [replay index](dotnet11-pooled-streaming.json) links every original ZIP and binds its digest, source, harness, host, financials and per-metric result. Use LF catalogs and the [offline verifier](https://github.com/nickna/Conduit/blob/ba8640fa226633c96ec85fadac4de7d45111f520/scripts/qualification/replay_stream.py) with each completed archive. The command reproduces recorded decisions, including failures. Some downloads reused identical bytes from previous ZIPs. Every complete ZIP matched the original GitHub byte count and SHA-256 before replay.

```sh
python3 scripts/qualification/replay_stream.py --index evidence/dotnet11-qualification/dotnet11-pooled-streaming.json ORIGINAL.zip
```
