# Earlier managed assessment for e430f455b

This assessment records the hold before narrowing Gateway spend reads. See
the [current decision](managed-release.md) for the subsequent candidate.

[Issue #1766](https://github.com/nickna/Conduit/issues/1766) covers release readiness.
[PR #1806](https://github.com/nickna/Conduit/pull/1806) contains the database correction
and qualification tooling. Use the [runbook](../../docs/operations/dotnet11-managed-qualification.md)
for the agreed limits, rollback triggers and separately authorized rollout.

## Decision by target

Both targets are on hold pending explicit decisions. Correctness, rollback,
host checks and the scoped allocation comparisons passed. The following
repeatable costs exceeded the [agreed limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929).
The rounded figures describe the largest paired median changes in the
controlled comparisons. See the linked results for the individual bounds.

| Target | Workload | Repeatable cost requiring a decision |
| --- | --- | --- |
| x64 | Paced streams | Up to 15.0% more CPU early and 7.0% more after 32 warmups |
| x64 | Responses JSON | Up to 6.9% fewer validated requests/s |
| ARM64 | Slow readers | Up to 13.8% more CPU in the parser comparison, mixed on the final follow-up |
| ARM64 | Large paced standard streams | Up to 12.0% more CPU |
| ARM64 | Responses JSON | Up to 8.6% fewer requests/s and 2.62 ms higher completion p50 |
| ARM64 | Standard tool streams | Up to 7.7% fewer requests/s, 3.94 ms higher p50 and 4.54 ms higher p95 |

An exception would apply only to the named target, candidate, workload and
metric through the worst observed paired median. Keep all other limits and
correctness requirements. The [wider results](dotnet11-runtime-matrix.md#broad-results-outside-limits)
include additional misses without independent controls. Audio, mixed request
traffic, startup, memory under pressure, short bursts, some latency tails
and allocations outside the calibrated cases remain uncertain. The isolated
pricing cache also got slower. Median paired Redis-hit increases were 236 µs
on x64 and 320 µs on ARM64. Retain private pricing graphs under
[ADR 0010](../../docs/decisions/0010-gateway-pricing-ownership.md).

In particular, the final broad run's smaller slow-reader case used **71%
more CPU on x64 and 33% more on ARM64**. It differs from the controlled
eight-client case. X64 chat p95 rose 10.8 ms. ARM64 standard 10,000-chunk
throughput fell 12% in the broad case. Four-client 8 MiB audio throughput
fell about 8–9% on both targets. These observations warrant staging checks.
They have no identical-copy control at those exact shapes. A decision to
carry the uncertainty into staging leaves these findings unqualified.

Before any production rollout, repeat the relevant comparisons on staging
with the intended CPU, concurrency, network, traffic mix and restart pattern.
Include audio and pricing-heavy traffic where used. Compare identical copies
first. Check per-route headroom, first content, completion tails, process
memory, CPU, allocations and billing. An inconclusive result stays open.
Stop if evidence is insufficient, an unapproved cost recurs or an approved
bound is exceeded. Preserve the verified fallback set and follow the
[stop and rollback rules](../../docs/operations/dotnet11-managed-qualification.md#when-to-stop-or-roll-back).
No exception covers a billing, authorization, durability or data failure.

## Performance decision inputs

Read a ratio of 1.05 as 5% above the Responses-corrected .NET 10 control.
Ranges below cover the comparisons against both identical copies in both
independent blocks. Results depend on the traffic mix. Use the
[stream results](dotnet11-streaming-results.md) and
[full matrix](dotnet11-runtime-matrix.md) for control failures, sample counts,
latency distributions and financial reconciliation.

| Measurement | Native Linux x64 | Native Linux ARM64 |
| --- | --- | --- |
| Final Admin settings throughput | 1.041–1.077 | 0.965–0.992 |
| Final Admin CPU per read | 0.819–0.838 | 0.877–0.892 |
| Final Admin managed bytes per read | 0.3810–0.3817 | 0.3820–0.3823 |
| Gateway managed bytes, 1,000 paced chunks | 0.876–0.880 | 0.870–0.879 |
| Gateway managed bytes, 10,000 unpaced chunks | Below 0.718 | Below 0.718 |
| Gateway CPU, 1,000 paced chunks | Repeated excess after both 8 and 32 warmups | Extended window mixed across host models |
| Gateway CPU, slow reader at concurrency eight, parser revision | 0.996–1.030 | 1.056–1.138 |
| Final Responses JSON throughput | 0.9315–0.9417 | 0.9144–0.9389 |
| Final standard tool throughput | 0.9440–0.9623, mixed | 0.9231–0.9383 |

The [ordinary Admin run](https://github.com/nickna/Conduit/actions/runs/47499308378)
and [separate allocation run](https://github.com/nickna/Conduit/actions/runs/47499313050)
meet the agreed limits on both targets. For Gateway and Admin, the calibrated
allocation comparisons cover the named workloads only. They leave the original
uncorrected Server GC windows unavailable. Never substitute a negative,
clamped or sampled value for a missing precise total.

On x64 the short paced cost rose by 28–58 CPU ms per stream. After 32 warmups
the increase narrowed to 12–15 ms and still exceeded the 5% limit. The
dedicated compiler thread accounted for only part of the short difference.
On ARM64 the slow reader added 8–13 CPU ms per stream. The separate 64 KiB
receive-buffer test added 349–895 CPU ms per large paced transfer. A slow
client can mask this cost in elapsed time. Watch CPU per completed stream and
available headroom at the actual concurrency. Keep early and sustained
windows separate, especially during restarts and scale-out.

The [final ARM64 slow-reader diagnostic](https://github.com/nickna/Conduit/actions/runs/47500012601)
added 6–9 CPU ms per stream, with three of four comparisons outside the
limit. Both hosts were Neoverse-N2. Keep the earlier four misses across N2
and V3 in the decision. The dedicated compiler thread added more time than
the net increase on N2. Other system time fell. On x64 most additional
time was outside that compiler thread. Both runners denied the separate
[native sampling attempt](https://github.com/nickna/Conduit/actions/runs/47500823043).
The counters cannot identify a specific method to change. There is no basis
here for disabling tiering across the service or changing flush timing.

The [Responses JSON comparison](https://github.com/nickna/Conduit/actions/runs/47501517590)
lost 7–12 validated requests/s on x64 and 8–12/s on ARM64. ARM64 median
completion rose by 2.02–2.62 ms. In the [standard tool comparison](https://github.com/nickna/Conduit/actions/runs/47501521084)
ARM64 lost 4–6 requests/s. Median completion rose by 3.20–3.94 ms and p95
by 3.97–4.54 ms. These misses repeated with valid controls. The x64 tool
throughput result was mixed. Several tail controls failed even at 1,000
measured requests per process. Do not claim tail parity from those results.

The sustained 10,000-chunk comparison improved CPU on both architectures.
The shorter ARM64 results remain mixed. One identical-copy control failed at
1.050088511. In the longer 48-request follow-up one host saw median completion
increase by 68–90 ms. The other improved. The extended paced ARM64 result also
varied by host. Recheck on the deployment CPU model. Small stream samples
cannot establish tail latency or saturation capacity.

## Scope

The packaged candidate is [e430f455b](https://github.com/nickna/Conduit/commit/e430f455b291a7dba9f8f66114557f95e308b673).
It uses SDK 11.0.100, runtime 11.0.0 and EF Core, Npgsql provider and driver
11.0.0. The rollback APIs are the Responses-corrected [911d7b6b](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097)
on SDK 10.0.404 and runtime 10.0.15. Restart the same patched WebAdmin on
each leg. Keeping its digest fixed isolates the API swap and avoids an unrelated
frontend dependency downgrade. Do not use the older control with missing
Responses charges.

Both targets are native Linux on Ubuntu 24.04 hosted runners with Resolute
managed containers. Require the [documented CPU features](../../docs/operations/dotnet11-managed-qualification.md#recommended-reference-deployment).
The supported database majors are PostgreSQL 16 and 17. The
[database review](../../docs/operations/dotnet11-database-compatibility.md)
covers migrations, query behavior and error recovery. The additional hosted
transaction tests passed 11/11 without skips on both
[16](https://github.com/nickna/Conduit/actions/runs/47492178442/job/145587249449)
and [17](https://github.com/nickna/Conduit/actions/runs/47492178442/job/145587249396).

## Exact images and rollback

All 21 jobs in [candidate CI](https://github.com/nickna/Conduit/actions/runs/47499305469)
passed. The [verified receipts](dotnet11-managed-images.json) bind six GitHub
archives to the source, native boot, scans, manifests, image configs, Docker
archives and four rehearsal reports. Use the **full** SHA-256 values in that
file. The table shows registry manifest prefixes for identification only.

| Service | x64 | ARM64 |
| --- | --- | --- |
| Gateway 11 | `75e3e0ce38ae6b04` | `1e307ec895e1e0d9` |
| Admin 11 | `ecd4b9652f6db6fa` | `7c0b9113b8c52f0e` |
| WebAdmin on all legs | `2056c1f205e210e9` | `667f3213bcf2da4d` |
| Gateway 10 fallback | `8cebcf09f289b94b` | `e6afbf4cf8ef7d91` |
| Admin 10 fallback | `68f1bacebb36efd2` | `6bd73d59b948f71f` |

CI reports archive expiry on **January 4, 2027 UTC**, beginning at 08:52 UTC.
Retain the archives and metadata before then if needed. A rebuild requires
fresh identity and policy checks. Across all ten images, scans reported zero
CRITICAL or HIGH findings. Each API image had 128 MEDIUM and five LOW findings.
WebAdmin had none. See the Alpine database caveat below.

Both native runners used kernel `7.0.0-1020-azure`. Each ran the corrected
.NET 10 services, switched to .NET 11 and restored .NET 10 against each of
PostgreSQL 16.16 and 17.12. Each isolated rehearsal verified the following.

* All 54 migrations stayed in place. Protected credentials could be read
  across the swap and after rotation. Cache invalidation, queued work and
  the persisted key ring survived. The same signed browser session loaded
  both Admin lists three times per leg with a real preflight. All 36 page
  loads across the four rehearsals passed. Single-use credential replay
  returned HTTP 401 on each leg.
* Twelve successful requests debited exactly 0.00480000 USD, leaving
  99.99520000. A separate cancelled request settled its known 0.00040000
  once. Its unresolved 0.01601 hold retained the same bytes and owner.
  Another group settled the replayed 0.00000100 once in its original billing
  hour. Known pending amounts drained. The unresolved hold must stay open.
* Both managed services rejected invalid environment values before startup.
  Valid environment values prevailed over conflicting JSON and CLI inputs.
  A mounted test worker threw deliberately. Logs showed the exception and
  shutdown, the supervisor restarted once, readiness returned and the
  Prometheus process start time advanced. The observed fault exits were 139
  on x64 and 133 on ARM64. Only the injected failure is expected. Investigate
  any such production exit. Explicit SIGTERM returned zero for the APIs and
  143 for WebAdmin. All rehearsals cleaned up their fixtures.

## Why the first API builds needed more work

The [agreed limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929)
apply separately to each architecture. The original mixed matrix lacks an
identical-copy control. Use it for coverage and to identify cases to repeat.
For a performance finding, require the same metric to miss against both
copies in both independent blocks with valid controls. Keep failed controls,
insufficient samples and isolated misses visible. They cannot establish a pass.

* In the [10,000-chunk comparison](https://github.com/nickna/Conduit/actions/runs/47491436263)
  ARM64 used 6.6% to 8.1% more Gateway CPU per stream across the four
  comparisons. The x64 ratios were 0.570 to 0.601. Each process handled
  eight warmups and 16 measured requests at concurrency four. The
  [parser change](https://github.com/nickna/Conduit/commit/6ac75088ec5503c65c75b4730a6c58c6ae2bf622)
  decodes ordinary frames once for the two exact built-in OpenAI clients.
  Subclasses retain their mapping hooks. Malformed frames follow the original
  error path. No flushing, buffering or cancellation policy changed.
* In the [authenticated Admin comparison](https://github.com/nickna/Conduit/actions/runs/47493526671)
  x64 completed only 84.1% to 87.6% as many validated settings reads per
  second, even after 5,000 warmups. ARM64 completed 86.8% to 88.9%.
  CPU per validated request rose 8.9–11.2% on x64 and 7.7–9.7% on ARM64.
  The server window includes warmups. The throughput window covers the
  following 20,000 validated reads. Managed Admin now retains up to eight
  EF contexts for detached settings reads with its original factory. Each
  request still queries the database. Writes, replacement factories and
  Native AOT keep their existing paths. Check factory identity even if an
  override uses the same EF implementation type. A different instance can
  point at another database. The queued checks for the earlier type-only
  version were superseded before measurement.
  Two further regression tests failed on the keyed registration. Removing
  the original options broke container validation. A transient override
  created a second factory for reads. The final registration remembers the
  original instance only when activated. It selects the pool using the
  repository's actual factory. Both regression tests now pass.
* In the [paced allocation experiment](https://github.com/nickna/Conduit/actions/runs/47491949972)
  managed object callbacks disagreed with the .NET 11 precise counter.
  Keep those blocks as failed method checks. The [separate allocation
  procedure](../../scripts/qualification/Allocation/README.md) validates
  retirement of .NET 10 Server GC heaps on the exact lab binaries. It cannot
  correct historical runs without the original heap inventory.

See the [stream results](dotnet11-streaming-results.md) and the
[wider matrix](dotnet11-runtime-matrix.md) for per-block results, failed
attempts, sample sizes and financial checks. None of these lab runs
establishes production capacity or a production p99.

## Earlier packaged attempts

[34bbc520b](https://github.com/nickna/Conduit/actions/runs/47492178442) failed.
The [first receipts](dotnet11-initial-rehearsal.json) preserve both archive
digests, the four outcomes and the original HIGH findings.
Both ARM64 rehearsals and the x64 PostgreSQL 17 rehearsal passed. In the
[x64 PostgreSQL 16 run](https://github.com/nickna/Conduit/actions/runs/47492178442/job/145587249105),
the fallback had read the rotated credential, served streams and reconciled the
ledger. Chromium then timed out waiting for the restored key in the UI. The
original report lacks the request statuses needed to determine why. Keep this
failure even if a later run succeeds.

The revised browser fixture sends the offline session to WebAdmin only. The
page must fetch the real list from Admin and render the key before a separate
one-use credential probe. The rehearsal now records selected paths and
response codes. It also checks the exact cancellation debit, its owner,
successful batch flush and outstanding Redis spend in all three groups after
shutdown.

The earlier WebAdmin scan had seven HIGH findings per architecture across
BusyBox and OpenSSL packages, covering CVE-2026-140044, CVE-2026-107494 and
CVE-2026-124709. The refreshed [official Node image](https://hub.docker.com/_/node)
keeps Node 22.23.5 and moves both build and runtime stages from Alpine 3.24
to 3.25. The [Dockerfile](../../WebAdmin/Dockerfile) pins the multi-platform
index. Retain the same WebAdmin manifest through both API swaps on each target.

The scanner recognized Alpine 3.25 and examined 19 installed packages on
x64. It warned that its end-of-life table lacked this new release. Independently
check the package database inside each WebAdmin archive against the
[Alpine 3.25 security feed](https://secdb.alpinelinux.org/v3.25/main.json).
For the three earlier advisories the fixed versions are BusyBox 1.38.0-r9
and OpenSSL 3.5.9-r2 or 3.5.10-r0, depending on the advisory. The image
receipts record the installed packages. Repeat the scan before promotion.

The [intermediate build](https://github.com/nickna/Conduit/actions/runs/47494048480)
at `cf34a1824` passed all four packaged swaps with these changes. It predates
the parser and settings fixes. Its [verified archives](dotnet11-intermediate-images.json)
have their own identities. Both targets had the fixed BusyBox and OpenSSL
packages. No HIGH or CRITICAL findings remained. Trivy reported 128 MEDIUM
and five LOW findings per API image on both runtimes. Each rehearsal kept
54 migrations unchanged and preserved the 0.01601 unresolved hold.

The [combined build](https://github.com/nickna/Conduit/actions/runs/47496079271)
at `28d4b2e76` included the parser and settings fixes. On x64 with PostgreSQL
17 the browser timed out on the initial .NET 10 leg. It received two HTTP 200
responses for credential requests. Chromium reported a failed Admin list
request without an HTTP status. This occurred before switching to .NET 11.
The [combined receipts](dotnet11-combined-rehearsal.json) retain this failure.
Neither timeout has a confirmed cause.

The final fixture limits session injection to the WebAdmin origin through
Chromium's debugging protocol. Playwright routing could previously answer
preflights itself. Require an actual successful Admin preflight and three
successive page loads per leg. Each load must render the restored key and
complete both list requests. A later success cannot erase an earlier failure.
Record selected browser network status and error fields, excluding tokens,
request bodies and query strings. The signed test session exercises the
packaged verifier offline. Live identity-provider login remains outside this lab.

The [first dispatch with the stronger browser checks](https://github.com/nickna/Conduit/actions/runs/47498331812)
was superseded on the same branch when the Admin override correction required
new images. Exclude that dispatch from the release decision.

## Checking the retained images

Run the [receipt verifier](../../scripts/ci/managed-qualification/README.md)
against run `47499305469`. It downloads missing archives and fails if any
required job, artifact identity or rehearsal check fails. To inspect manually,
use the following checks.

1. Check the run and source SHA, job outcomes and artifact expiration. Download
   the three ZIPs for one architecture using the artifact IDs in the image
   receipts. For example, use `gh api repos/nickna/Conduit/actions/artifacts/ID/zip`
   with binary output redirected to a file. Compare SHA-256 on the ZIP before
   extracting it. A newly zipped directory has a different digest.
2. For each service compare the SHA-256 of the Docker tar, the registry
   manifest bytes and the config referenced by that manifest with the
   corresponding receipt fields. Verify the config inside the tar and its
   architecture. The manifest, config and tar identify different objects.
   The runner's loopback registry is temporary.
3. Check the scan report hash, its manifest reference and its metadata image
   ID against the same config. Review outstanding findings and rerun policy
   on any deployment images. The security database changes over time.
4. In the rehearsal ZIP verify the two database report hashes. Match the
   before, candidate and rollback image IDs, browser origin, publisher
   identities, ledger checkpoints, unresolved hold hash and worker restart
   observations. Check cleanup and the enclosing CI result. Keep all
   artifacts together if a longer retention window is needed.

## Evidence boundaries

- [Exact candidate CI](https://github.com/nickna/Conduit/actions/runs/47499305469)
  builds all three images per architecture. The [rehearsal](../../scripts/ci/managed-qualification/README.md)
  uses those same images and standalone migrators. Distinguish registry manifest,
  config, archive and GitHub artifact digests when restoring.
- [PR CI](https://github.com/nickna/Conduit/actions/runs/47499348604) and
  [Native AOT](https://github.com/nickna/Conduit/actions/runs/47499348527)
  exercise the PR merge checkout. Native AOT promotion has its own gates.
- [Focused streaming](dotnet11-streaming-results.md) records the application
  and harness revisions separately. Gateway, Admin, shared code, migrator,
  SDK and package inputs match across `726435fe0`, `34bbc520b` and
  `cf34a1824`. Compare the trees with
  `git diff 726435fe0 cf34a1824 -- Services Shared tools/ConduitLLM.Migrator global.json Directory.Build.props Directory.Build.targets Directory.Packages.props`.
  The changed smoke publisher is test tooling. Published host binaries and
  packaged containers have distinct identities.
  The focused parser runs use `6ac75088e`. The later settings read pool
  requires explicit registration in managed Admin. Gateway still uses its
  ordinary EF factory. Review the intervening product changes with
  `git diff 6ac75088e 28d4b2e76 -- Services Shared`. Use the
  [combined matrix](https://github.com/nickna/Conduit/actions/runs/47496085807)
  and the exact image tests for the integrated build. Between `28d4b2e76`
  and `e0b62d2b7` only the qualification workflow, scripts and documentation
  changed. Verify with `git diff --name-only 28d4b2e76 e0b62d2b7`.
  The remaining service changes through `e430f455b` affect only Admin factory
  selection and its optional repository argument. Gateway does not register
  that selector. The [final matrix](https://github.com/nickna/Conduit/actions/runs/47499348538)
  exercises the full candidate alongside the focused Admin reruns.
  [Local CPU profiles](dotnet11-jit-diagnostics.md) show how strongly the
  measurement window can affect results. A warm process cannot stand in
  for a newly restarted one.
- [Full workload results](dotnet11-runtime-matrix.md) cover the broader
  application behavior. [Pricing ADR](../../docs/decisions/0010-gateway-pricing-ownership.md)
  explains why rebuilding caller graphs does not warrant a redesign on the
  measured request mix.
- Keep the broad cancellation stores separate from the four packaged swaps.
  On each target both the corrected control and candidate drained known spend.
  Recorded costs and ledger debits agreed at 3.76443750 per build. Each retained
  2.2768000 in holds. **Full reconciliation remains false** because some usage
  is indeterminate. Preserve these records and all earlier unresolved holds.
  The legacy control reproduced its missing Responses charge and is ineligible
  for fallback.
- An earlier local rehearsal used the x64 archives from
  [624c18312](https://github.com/nickna/Conduit/actions/runs/47488158375)
  on Docker Desktop with PostgreSQL 16 and 17.11. It passed the three-stage browser,
  ledger, queue, hold and host checks. This validated the fixture before the
  repository transaction correction was included in the hosted images. The
  stronger browser fixture also passed locally against those earlier images
  on both majors.

All observations here are lab results. There are no staging or production
observations, verified live inventory, release tags or deployed digests.
The retained .NET 10 images are rehearsal controls. At deployment verify the
actual fallback set, security receipts, backups, key material, traffic mix
and platform against the qualified scope. Preserve every unresolved hold.
Production rollout requires separate authorization.
