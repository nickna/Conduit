# Earlier managed assessment for 3db56e803

The managed candidate is [3db56e803](https://github.com/nickna/Conduit/commit/3db56e803c7b3d2898f32ee41c520f4c28a63cba).
Use the [full candidate and fallback identities](dotnet11-provider-images.json).
[PR #1806](https://github.com/nickna/Conduit/pull/1806) carries the changes
and evidence. [#1766](https://github.com/nickna/Conduit/issues/1766) tracks
qualification. Production rollout, merging and Native AOT promotion require
separate decisions.

## Decision by target

Retire this candidate on both x64 and ARM64. It passed packaged correctness
and rollback checks and recovered mixed throughput. The short x64 Chat
test still showed higher p95 against all four references, though a control
ratio of 1.050516 invalidates that comparison. Some ARM64 CPU measurements
also varied by host. No one granted an exception.

Investigating the timing revealed a separate .NET 11 compatibility issue.
The first scrape enabled async tracing in the metrics adapter on both
platforms. See the [local diagnosis](dotnet11-scrape-local.md), the
[additional short Chat comparisons](dotnet11-provider-chat-threshold.md)
and the [current decision](managed-release.md). Keep these results for
the earlier build with dynamic PGO off.

The owner [agreed the limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929)
before comparison. Apply them per workload and architecture. Require at
least 95% of corrected .NET 10 throughput, at most 105% CPU and allocated
bytes per validated call and at most 110% sampled peak working set. Allow
the larger of 5% or 2 ms for completion p50, p95 and p99 and the larger of
10% or 50 ms for readiness. Report first content separately. Never infer a
production p99 from these runs.

For each focused metric, both identical-copy directions must be within
1.05 on both control hosts and both comparison hosts. Four candidate
comparisons within the limit support that case. Four misses establish a
repeatable regression. Mixed results, inadequate samples and invalid
controls remain undecided. Keep failed attempts, even when a later test
resolves the question. No workflow grants an exception.

## What changed and what was measured

* The [initial assessment](managed-release-e430f455b.md) covers streaming
  frame decoding, managed Admin context reuse, factory overrides and the
  original allocation investigation. The controlled Admin settings read
  met its throughput, CPU and calibrated allocation limits on both targets.
  Its read path is unchanged. Also check Admin on each actual deployment.
* The [next build](managed-release-bd5ae502a.md) projected only membership
  and balance on the EF spend read. It improved Responses but used more CPU
  with slow readers. The controlled increases reached 17.12% on x64 and
  14.94% on ARM64. No one accepted those increases.
* [Disabling dynamic profiling](managed-release-a846e7697.md) in the managed
  Gateway Release build reduced early compilation work. Tiered compilation
  stays enabled. The [mixed study](dotnet11-tiered-pgo-mixed.md) found
  repeatable Chat throughput losses on both targets, plus Chat CPU and short
  standard p99 increases on ARM64. The isolated results did not predict
  these costs. Check sustained traffic as well as fresh processes.
* [One provider read](provider-selection.md) removes a second credential
  lookup in the built-in managed chat path. Each route sees one fresh
  provider and key snapshot. Custom credential policies retain their
  existing path. See the [database comparison](../../docs/operations/dotnet11-database-compatibility.md)
  for rotation, transactions, ordering and recovery tests.
* Keep caller-owned pricing graphs under [ADR 0010](../../docs/decisions/0010-gateway-pricing-ownership.md).
  Copying represented less than 0.86% of measured local request allocations.
  The isolated pricing probe is sensitive to sub-millisecond changes. Include
  the expected pricing mix in staging. Keep the worker count and receive
  batch unchanged. [#1784](https://github.com/nickna/Conduit/issues/1784)
  tracks queue capacity.

We also tested delaying promotion to optimized code by setting the
call threshold to 300. An [earlier version](dotnet11-tier-count.md)
met the two early streaming limits with that setting. With the combined
provider read, the [alternative build](dotnet11-mixed-tiering.md) met
all mixed CPU and rate limits. Five x64 controls were unreliable.
We did not adopt the threshold. It depends on runtime implementation
details, and the combined alternative lacks the packaged rollback,
long-stream and allocation coverage of this build.

## Performance evidence

| Study | Scope |
| --- | --- |
| [Mixed traffic](dotnet11-provider-mixed.md) and [longer comparisons](dotnet11-provider-mixed-extended.md) | Seven expanded requests in rotating order per process, including Chat JSON first and after thousands of calls |
| [Isolated Responses and tools](dotnet11-provider-core.md) | Expanded samples without the preceding mixed workloads |
| [Streaming and calibrated allocations](dotnet11-provider-streaming.md) and [additional controls](dotnet11-provider-extended.md) | Reader pacing, concurrency, pressure, long streams and separate instrumented runs |
| [Broad matrix](dotnet11-provider-matrix.md) | Protocol, billing, Admin, pricing, audio, pressure and additional timing signals without independent identical copies |
| [Short workload checks](dotnet11-provider-short.md) | Independent controls for short Chat, audio and fast delivery using the original request counts |

All 28 isolated Responses and tool decisions met the limits. All observed
streaming comparisons met their numerical limits in the six-pair study.
Four controls were unreliable. The longer x64 standard transfer resolved
the CPU and peak questions. ARM64 eight-reader readiness met its limit in
the longer test. Sustained burst p50 on ARM64 still had a failed control.
The longer mixed study had 81 of 86 results within limits. Three controls
failed and two ARM64 CPU results split. Keep the V3 and N2 observations
separate. The short audio CPU result on ARM64 was within limits under
independent controls. Short x64 audio and ARM64 fast transfer comparisons
split. Keep the earlier findings and each study's unresolved results.

Only the calibrated workloads establish allocation comparisons. The
ordinary .NET 10 Server GC counter can omit retired heaps. Retain the raw
readings and the unavailable flags. The separate calibrated tests verify
an actual omission and the restored count before timing. See the
[measurement procedure](../../docs/operations/dotnet11-streaming-qualification.md).

### Revision boundaries

The first provider measurements used
[aa77c9b3d](https://github.com/nickna/Conduit/commit/aa77c9b3d0bf3834a0657e046908819582873b91).
[923e387f1](https://github.com/nickna/Conduit/commit/923e387f14f61927b8432c0ab68936db013e2943)
adds regression tests and forwards the new interface through Configuration.
The forwarder changes exported metadata. It changes no request method,
runtime option or dependency. The packaged candidate adds receipt checks
and changes the order in which the rehearsal starts WebAdmin. The extended
mixed test uses that exact candidate. Keep the individual build identities
and image hashes separate. Later builds also change metrics collection
and restore normal .NET 11 tiering.

## Earlier provider CI failures

Exclude both of the following attempts.

* [The first run](https://github.com/nickna/Conduit/actions/runs/47539218498/job/145733553642)
  failed the configuration contract boundary and six host composition
  assertions. We added the type forwarder and tested the effective selection
  reader for each host, including fallback and overrides.
* [The next run](https://github.com/nickna/Conduit/actions/runs/47541166164/job/145740490615)
  passed those checks. On ARM64 and PostgreSQL 16, Chromium reported
  `ERR_NETWORK_CHANGED` on the candidate's virtual-key list GET and its
  preflight. The page could not render the expected row. Both browser
  credential requests returned 200. The [failure archive](https://github.com/nickna/Conduit/actions/runs/47541166164/artifacts/15942686619)
  has SHA-256 `c88960bca907aebdc73432aaae6863b32fb9ecdfcfd84321a1977216f9727a0e`.

The rehearsal now creates the WebAdmin network interface alongside Gateway,
before exercising the APIs. Previously it started the container just before
the browser checks. Host interface changes are a plausible trigger. There
was no host network trace to establish the cause. Every original navigation,
preflight, UI, credential and timeout assertion remains mandatory. Keep the
[prior browser failures](managed-release-a846e7697.md#failed-arm64-browser-rehearsal)
separate. Investigate any recurrence on the deployment path.

## Supported lab environment and immutable images

Both reference targets are native Ubuntu 24.04 Linux with managed Resolute
API containers, SDK 11.0.100, runtime 11.0.0, EF Core 11.0.0 and Npgsql
provider and driver 11.0.0. See the [host feature requirements](../../docs/operations/dotnet11-managed-qualification.md#recommended-reference-deployment).
The tested kernels were `7.0.0-1018-aws` on x64 and `7.0.0-1020-azure` on ARM64.
Keep PostgreSQL on its exercised major during the swap. The fallback uses
the Responses-corrected [911d7b6b](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097)
APIs on SDK 10.0.404 and runtime 10.0.15. Restart the same pinned WebAdmin
on every leg. Exclude the historical control with the missing Responses charge.

All 21 [exact candidate CI jobs](https://github.com/nickna/Conduit/actions/runs/47544207548)
passed. The [receipts](dotnet11-provider-images.json) contain full SHA-256
values. The table gives registry manifest prefixes for identification only.

| Image | x64 | ARM64 |
| --- | --- | --- |
| Gateway 11 | `0169fab215be44a7` | `3c417f665e753262` |
| Admin 11 | `8c242d6644b468b2` | `e1c975024a2553ed` |
| WebAdmin on all legs | `f7caf8ada303ffea` | `f3aa732540159986` |
| Gateway 10 fallback | `d6d840bedca20554` | `713a98613bf17b45` |
| Admin 10 fallback | `7e1644947c65a60b` | `e7928edb1a3b0388` |

Run the [archive verifier](../../scripts/ci/managed-qualification/README.md)
with run ID `47544207548` and `--check-tiering`. It independently checked the six GitHub ZIPs,
Docker archives, manifests, configs, layers, scan identities, Alpine packages,
boot records and four rehearsal reports. Save the archives and metadata
before expiry begins **January 4, 2027 at 17:11 UTC**. The runner registries
were temporary. A later rebuild needs its own identities and validation.

Each swap used the original provider credential eight times and the
rotated credential five times. Neither credential failed during its
expected window. Keep later review and release image identities separate.

No image had HIGH or CRITICAL findings. Each API image retained 128 MEDIUM
and five LOW findings. WebAdmin had none. The [earlier report](managed-release-e430f455b.md#earlier-packaged-attempts)
covers the original seven HIGH findings, Alpine end-of-life metadata warning,
package checks and two unexplained browser failures. Rescan before promotion.

## Rollback and host evidence

Each target passed a .NET 10 → 11 → 10 rehearsal on both PostgreSQL 16.16
and 17.12. The standalone migrator preserved all 54 migrations. Each swap
kept the key ring, protected provider credentials, cache invalidation and
durable delivery working. A signed offline session exercised the packaged
verifier. Across the four rehearsals, all 36 browser navigations rendered
the key and completed both Admin reads. Chromium completed real preflights
and one-use credential replay returned 401. Test live identity-provider
login, expiry and revocation separately.

In each isolated store, twelve normal calls debited 0.00480000 USD exactly,
leaving 99.99520000. A separate cancelled stream settled its known 0.00040000
once and preserved its unresolved 0.01601 hold byte-for-byte with its owner.
Another group settled a replayed 0.00000100 once in the original billing hour.
Known pending amounts drained. Separately, in each broad matrix database the
corrected reference and candidate each recorded 3.76443750 in matching cost
and ledger debit and retained 2.2768000 in holds. **Full reconciliation remains
false** for indeterminate usage. Keep these records and earlier holds intact.
Never force a balance or hold adjustment to make reconciliation appear complete.

Both services rejected invalid environment settings and honored valid ones
over conflicting JSON and CLI values. A mounted test worker threw deliberately.
Logs showed failure and shutdown. The supervisor observed a nonzero exit,
restarted once and restored readiness. Prometheus process start time advanced.
The observed injected fault exits were 139 on x64 and 133 on ARM64. Investigate
any such production exit. Explicit SIGTERM exited zero for the APIs and 143
for WebAdmin. Every rehearsal cleaned up its fixtures.

## Before deployment

These are lab results. There are no staging or production observations, live
inventory checks, deployed digests or release tags from this qualification.
Follow the [staging checks](../../docs/operations/dotnet11-managed-qualification.md#staging-checks-for-the-managed-candidate)
and [rollback procedure](../../docs/operations/dotnet11-managed-qualification.md#managed-rollout-and-rollback-procedure).
Verify the actual protected master revision, release policy, immutable fallback,
backups, credentials, queue state and CPU features. Recheck material differences.
Stop admission on correctness failures. Stop promotion for insufficient evidence
or costs beyond approved limits. Preserve the ledger, queue and unresolved holds
through recovery. The lab decision cannot authorize a production rollout.
