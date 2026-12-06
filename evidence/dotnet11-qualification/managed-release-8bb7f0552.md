# Earlier managed assessment for 8bb7f0552

**Historical schema only.** See the [current decision](managed-release.md)
after batch inference merged. The .NET 10 fallback below cannot start
against the later 58-migration schema. Keep these results separate.

The packaged candidate is [8bb7f0552](https://github.com/nickna/Conduit/commit/8bb7f055257d940a31f9cc6930446a97909e3b7e).
[PR #1806](https://github.com/nickna/Conduit/pull/1806) carries the changes and
evidence for [#1766](https://github.com/nickna/Conduit/issues/1766) and
[#1763](https://github.com/nickna/Conduit/issues/1763).
Use the [full candidate and fallback identities](dotnet11-filtered-images.json).

## Decision by target

Keep both targets as evidence for the migration on the earlier schema.
The measured fixes resolved the two-reader CPU issue on both platforms.
No one waived a limit. Neither image set is a fallback for a deployment
that has applied the inference batch migrations.

| Target | Evidence relative to corrected .NET 10 |
| --- | --- |
| Linux x64 | Two slow readers used 44–45% less CPU per stream. In the broad matrix the 10,000-chunk rate rose 88% and CPU fell 58%. |
| Linux ARM64 | Two slow readers used 38–39% less CPU per stream. In the broad matrix the 10,000-chunk rate rose 133% and CPU fell 67%. |

Both platforms used about 24–25% fewer allocated bytes per paced stream
and 29% fewer per burst in the calibrated tests. All 28 isolated Responses
and tools decisions and all 16 Admin decisions passed. Admin allocated
about 62% fewer bytes per read. All seven mixed request rates met their
limits on both platforms in the first collection.

These decisions cover managed lab builds. Production rollout, merging,
release tags and Native AOT promotion require separate authorization.

### How we applied the limits

The owner [agreed the limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929)
before comparison. Use corrected .NET 10 on the same host as the reference.
Require at least 95% throughput, at most 105% CPU and allocated bytes per
validated request and at most 110% sampled peak working set. For completion
p50, p95 and p99, allow the larger of 5% or 2 ms. For readiness allow the
larger of 10% or 50 ms. Apply latency allowances within each pair. Require
100 samples per process for p95 and 1,000 for p99. Report first content
separately. These lab runs cannot establish production tails.

For each focused metric, require both directions between identical copies
to stay within 1.05 on two control hosts and two comparison hosts. Compare
each candidate with both copies on its host. With valid controls, four
passes support that case and four misses establish a repeatable regression.
Mixed results, insufficient samples and failed controls remain undecided.
Keep these as explicit staging checks. No automatic waivers apply.

## What changed

* The [initial work](managed-release-e430f455b.md) preserved PostgreSQL
  transaction failures for the retry boundary, reduced streaming frame
  decoding work, reused contexts for detached Admin settings reads and
  updated the pinned WebAdmin base.
* [Narrower spend reads](managed-release-bd5ae502a.md) improved Responses.
  Two slow readers still cost up to 17.12% more CPU on x64 and 14.94% on
  ARM64. No one accepted those increases. [Disabling dynamic PGO](managed-release-a846e7697.md)
  helped early CPU but exposed repeatable throughput losses in mixed traffic.
* [One fresh provider snapshot](provider-selection.md) replaced redundant
  credential queries when the built-in repositories share a store. Rotation
  takes effect at the next selection. Custom policies and explicit readers
  keep their existing paths. The [database review](../../docs/operations/dotnet11-database-compatibility.md)
  covers rotation, ordering, transaction visibility, retries and host overrides.
* [That build](managed-release-3db56e803.md) recovered mixed throughput.
  Short Chat p95 prompted a closer look at the first requests after a metrics
  scrape. The [local trace](dotnet11-scrape-local.md) showed that the
  Prometheus counter adapter was enabling .NET 11 async profiling. Delaying
  tier promotion leaves this subscription in place.
* Both APIs now [exclude just the trace provider](../../Shared/ConduitLLM.Core/Extensions/PrometheusMetricsEndpointExtensions.cs)
  from counter collection. Explicit tracing remains available. The packaged
  probe observes the enabled runtime source and checks that async profiling
  stays off after a scrape.
* With [normal .NET 11 tiering](managed-release-5bb966c66.md), the broad
  workload still showed higher long-stream CPU on both targets. The managed
  Release Gateway keeps tiered compilation on and defaults dynamic PGO off.
  This setting controls how the JIT optimizes hot methods. It is independent
  of async tracing. Check sustained throughput before deployment.
* Retain caller-owned pricing graphs under [ADR 0010](../../docs/decisions/0010-gateway-pricing-ownership.md).
  Keep the worker count and receive batch unchanged. [#1784](https://github.com/nickna/Conduit/issues/1784)
  tracks queue capacity.

## Performance evidence

| Study | Scope |
| --- | --- |
| [Mixed traffic](dotnet11-filtered-mixed.md) | Seven expanded workloads with rotating histories in each process |
| [Longer mixed tests](dotnet11-filtered-mixed-extended.md) | Two cycles with reversed launch order to investigate variable CPU and p99 controls |
| [Responses and tools](dotnet11-filtered-core.md) | Longer isolated comparisons with independent controls |
| [Streaming and allocations](dotnet11-filtered-streaming.md) | Length, pacing, slow clients, constrained transfers and calibrated bytes |
| [Longer stream tests](dotnet11-filtered-extended.md) | Additional balanced comparisons where the initial controls disagreed |
| [Short workloads](dotnet11-filtered-short.md) | Short Chat, audio and fast transfer with the original request counts |
| [Additional audio tests](dotnet11-filtered-audio.md) | Four concurrent clients with the two payload sizes flagged by the broad matrix |
| [Repeated short cases](dotnet11-filtered-repeat.md) | Short Chat and the fast ARM64 transfer on the packaged revision |
| [Admin](dotnet11-scrape-admin.md) | Authenticated settings reads, including calibrated allocations |
| [Broad matrix](dotnet11-filtered-matrix.md) | Protocol, billing, pricing, audio, pressure and other timing signals without independent identical copies |

### Interpreting the remaining comparisons

* All 20 decisions in the four complete longer stream studies met their
  limits. Retain the failed copy checks, including the earlier x64 standard
  transfer that stopped before comparison. First content varied even when
  completion improved. The separate six 8 KiB diagnostic transfers finished.
  Earlier deadlines on that transport remain part of the record.
* In the first mixed collection 80 of 86 decisions passed. The x64 Responses
  stream p99 split and five controls failed. In the longer collection 82
  passed and four latency controls failed. No ARM64 comparison in either
  collection retested the earlier mixed CPU concern on Neoverse-V3.
* The x64 short Chat repeat cleared p95. Both repeat ARM64 fast transfers
  used Neoverse-N2 and passed. On the original V3 host, rate and completion
  p50 missed against both copies. Check V3 separately. Keep the invalid
  x64 audio p50 control visible.
* The broad matrix flagged four-client x64 1 MiB audio rate and ARM64
  8 MiB audio rate and p50. In the independent audio tests all observations
  met the numerical limits. Only ARM64 rate among those three had valid
  controls. Recheck rate, CPU and p50 on x64 and p50 on ARM64.
* All six pricing p50 medians rose. The largest changes were 276 µs for
  an x64 Redis hit and 192 µs for an ARM64 cold fill. Each was below the
  2 ms allowance. These probes lack independent controls. Measure cache
  hit mix, tail latency and absolute cost at the intended load.

Only the calibrated workloads establish allocation comparisons. The
ordinary .NET 10 Server GC counter can omit retired heaps. Retain the raw
readings and unavailable flags. The separate calibrated tests demonstrate
an omission and the corrected count. See the [measurement procedure](../../docs/operations/dotnet11-streaming-qualification.md).

## Build boundaries

Most focused studies and the broad matrix measured
[a56a48b47](https://github.com/nickna/Conduit/commit/a56a48b4791345b059dd6b633bcd3e1fdd3738c0).
The packaged candidate adds the post-scrape probe and receipt checks.
Both revisions have the same service code, dependencies and runtime settings.
Keep their builds and image identities separate. Rebuilds require fresh checks.

The additional audio and repeated short tests use host publications
from the exact packaged revision. The [audio harness](https://github.com/nickna/Conduit/commit/e4de2cdfb8252bc89d90410aa44f25088d0a4c95)
adds a four-client selector. Earlier comparisons use the harness at
[e6f0ba205](https://github.com/nickna/Conduit/commit/e6f0ba205750b620195840225b13a104eae9316a).
It checks out the requested product revision for each arm. That harness
revision also served as a separate default-tiering experiment. Check
the recorded candidate SHA in each archive. Only the Gateway project
setting differs between the two product revisions. The controlled Admin
study measured that identical Admin source with the same scrape fix.
Its 16 decisions apply to the unchanged settings path. The packaged
rehearsals exercise both APIs again on the exact candidate.

Retain the [earlier failures](managed-release-3db56e803.md#earlier-provider-ci-failures),
including a Chromium network change on ARM64. Creating the WebAdmin network
interface before API exercises gives it time to settle. No host network trace
established the cause. Browser assertions and deadlines remain mandatory.

## Supported lab environment and immutable images

Both reference targets are native Ubuntu 24.04 Linux with managed Resolute
API containers, SDK 11.0.100, runtime 11.0.0, EF Core 11.0.0 and Npgsql
provider and driver 11.0.0. See the [host feature requirements](../../docs/operations/dotnet11-managed-qualification.md#recommended-reference-deployment).
The tested kernels were `7.0.0-1018-aws` on x64 and `7.0.0-1020-azure` on ARM64.
Keep PostgreSQL on its exercised major during the swap. The fallback uses
the Responses-corrected [911d7b6b](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097)
APIs on SDK 10.0.404 and runtime 10.0.15. Restart the same pinned WebAdmin
on every leg. Exclude the historical control with the missing Responses charge.

All 21 [exact candidate CI jobs](https://github.com/nickna/Conduit/actions/runs/47559618923)
passed. The [receipts](dotnet11-filtered-images.json) contain full SHA-256
values. The table gives registry manifest prefixes for identification only.

| Image | x64 | ARM64 |
| --- | --- | --- |
| Gateway 11 | `f96ed72fe07e244f` | `2294f072e9a7c631` |
| Admin 11 | `4fcd67cb56b77cb7` | `8d9db74df5abefb0` |
| WebAdmin on all legs | `0a5324319b828c87` | `df9b876b884aeb1c` |
| Gateway 10 fallback | `ef3fd4caad635583` | `cdaaa5a0782712b4` |
| Admin 10 fallback | `f788ff078058c94b` | `20b71bf1e2a7f4db` |

Run the [archive verifier](../../scripts/ci/managed-qualification/README.md)
with run ID `47559618923` and `--check-tiering disabled --require-scrape`. It independently checked the six GitHub ZIPs,
Docker archives, manifests, configs, layers, scan identities, Alpine packages,
boot records and four rehearsal reports. Save the archives and metadata
before expiry begins **January 4, 2027 at 19:59 UTC**. The runner registries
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
