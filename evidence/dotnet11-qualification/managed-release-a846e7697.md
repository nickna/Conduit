# Managed Gateway trial with dynamic profiling disabled

Keep [a846e7697](https://github.com/nickna/Conduit/commit/a846e7697daf7ccc55ee5fc5ddd8b283de279fbc)
as an intermediate build. It addresses the early CPU findings in the
[preceding assessment](managed-release-bd5ae502a.md). Its mixed traffic
results prompted a [provider lookup change](provider-selection.md).
Use the [current decision](managed-release.md) for release scope.

## Performance

* [JIT counters and local tests](dotnet11-tiered-pgo-local.md) motivated
  changing the managed Gateway Release default. Tiered compilation remains
  enabled. Longer runs can lose speed when the JIT lacks dynamic profiles.
* [Isolated streams and allocations](dotnet11-tiered-pgo-streaming.md)
  met all 18 complete primary limits. For example, the original two-reader
  sets used 54–56% of corrected .NET 10 CPU on x64 and 58–67% on ARM64.
  One x64 allocation calibration failed before timing. The independent
  replacement set passed. Keep the five noisy secondary comparisons and
  the [longer x64 measurements](dotnet11-tiered-pgo-extended.md) separate.
* [Isolated Responses and tools](dotnet11-tiered-pgo-core.md) improved
  throughput on both targets. Responses p95 failed identical-copy controls
  on both. See the [longer comparisons](dotnet11-tiered-pgo-core-extended.md).
* The [broad matrix](dotnet11-tiered-pgo-matrix.md) showed why process
  history matters. Chat JSON throughput fell by 7.1% on x64 and 11.0%
  on ARM64. The first position was faster on both. The
  [controlled mixed study](dotnet11-tiered-pgo-mixed.md) repeats that
  sequence against two identical references. Chat throughput missed on
  both targets. ARM64 also missed Chat CPU and short standard p99. Reject
  this build under the agreed limits. Never pool results across these
  protocols or transfer them to a different build.

## Verified images and rollback

All 21 jobs in the [second complete CI run](https://github.com/nickna/Conduit/actions/runs/47537017746)
passed. The [image receipts](dotnet11-tiered-pgo-images.json) identify
these archives only. Run the [verifier](../../scripts/ci/managed-qualification/README.md)
with `47537017746` and `--check-tiering`. It checked the six ZIPs, image
identities and layers, both managed Gateway runtime configurations,
scans, boot records and all four database rehearsals. Archive expiration
begins January 4, 2027 at 15:52 UTC.

Each API image retained 128 MEDIUM and five LOW findings. WebAdmin had
none. No HIGH or CRITICAL finding remained. On native x64 and ARM64,
PostgreSQL 16 and 17 each passed upgrade, rollback, exact known charges,
credential rotation, queue replay, host failure and recovery. The four
deliberate cancellation holds remained unresolved. All 36 browser visits
passed in this run. The separate failure below remains unexplained.
## Failed ARM64 browser rehearsal

Exclude [the first CI run](https://github.com/nickna/Conduit/actions/runs/47534127862)
for this build. The [x64 job](https://github.com/nickna/Conduit/actions/runs/47534127862/job/145717894618)
passed. On ARM64 the PostgreSQL 17 rehearsal passed, but the
[PostgreSQL 16 rehearsal](https://github.com/nickna/Conduit/actions/runs/47534127862/job/145717894718)
failed on the return to .NET 10. The original and upgraded stages each
passed three browser visits. After rollback the database, spend and
migration checkpoint passed. So did the direct session and credential
checks. Chromium received HTTP 200 for the first page, then timed out
after 30 seconds waiting for the group read. Both fixtures cleaned up.

The [ARM64 ZIP](https://github.com/nickna/Conduit/actions/runs/47534127862/artifacts/15939462794)
has SHA-256 `caf9eab24a82fd47dccea09a5f52e6100d3f8cc5ec0a7f3d835f4215c094694a`.
In the PostgreSQL 16 WebAdmin progress record there is no completed
browser credential response and no recorded Admin request start on
rollback. An outstanding credential request and a page that never
initiated it look alike in this record. No root cause is established.
Keep this failure alongside the [earlier browser failures](managed-release-e430f455b.md#earlier-packaged-attempts).

The [updated fixture](../../scripts/ci/managed-qualification/browser-progress.mjs)
records page milestones, script outcomes, credential requests and
interception progress for incomplete navigations. It retains the original
deadlines and assertions. Treat any failure on the actual deployment path
as a stop condition. Exercise the real identity provider in staging.
