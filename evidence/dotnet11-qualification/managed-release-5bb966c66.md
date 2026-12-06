# Earlier managed assessment for 5bb966c66

The packaged candidate is [5bb966c66](https://github.com/nickna/Conduit/commit/5bb966c663541fd7411cbf9602cd6516e825dc9d).
[PR #1806](https://github.com/nickna/Conduit/pull/1806) carries the changes and
evidence for [#1766](https://github.com/nickna/Conduit/issues/1766) and
[#1763](https://github.com/nickna/Conduit/issues/1763).
Use the [full candidate and fallback identities](dotnet11-scrape-images.json).

## Decision by target

Keep this default-tiering build as a comparison on both targets. The
[combined candidate](managed-release-8bb7f0552.md) retains the same counter filter
and changes the Gateway Release default for dynamic PGO. Do not promote
this intermediate build. No performance exception was granted.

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
  from counter collection. Explicit profiling remains available. The Gateway
  uses normal .NET 11 tiering. The packaged probe observes the enabled runtime
  source and checks that the async profiler stays off after a scrape.
* Retain caller-owned pricing graphs under [ADR 0010](../../docs/decisions/0010-gateway-pricing-ownership.md).
  Keep the worker count and receive batch unchanged. [#1784](https://github.com/nickna/Conduit/issues/1784)
  tracks queue capacity.

## Performance evidence

| Study | Scope |
| --- | --- |
| [Mixed traffic](dotnet11-scrape-mixed.md) | Seven expanded workloads with rotating histories in each process |
| [Responses and tools](dotnet11-scrape-core.md) | Longer isolated comparisons with independent controls |
| [Streaming and allocations](dotnet11-scrape-streaming.md) | Length, pacing, slow clients, constrained transfers and calibrated bytes |
| [Short workloads](dotnet11-scrape-short.md) | Short Chat, audio and fast transfer with the original request counts |
| [Admin](dotnet11-scrape-admin.md) | Authenticated settings reads, including calibrated allocations |
| [Broad matrix](dotnet11-scrape-matrix.md) | Protocol, billing, pricing, audio, pressure and other timing signals without independent identical copies |

All 16 focused Admin decisions met their limits. Its code and settings
carry forward unchanged. On Gateway, the broad study still found higher CPU
for long streams on both targets. On ARM64 the 10,000-chunk case took about
32% more CPU per request and delivered about 27% fewer requests per second.
Two slow readers took about 33% more CPU on x64 and 18% more on ARM64 after
other traffic. These observations lack independent identical-copy controls.
They motivated a direct check of the Gateway tiering choice.

The [longer streaming runs](dotnet11-scrape-extended.md) met all ten
limits for the sustained ARM64 burst and the isolated x64 slow pair.
Those results do not resolve the mixed traffic cost above. CPU for the
x64 standard 64 KiB transfer remained undecided after the copies differed
by 9.31%. In the [longer mixed study](dotnet11-scrape-mixed-extended.md)
84 of 86 decisions passed. Two x64 p99 controls failed. Both ARM64
comparisons used Neoverse-N2. The historical and corrected builds also had
intermittent deadlines in separate small-buffer diagnostics. These are
outside the controlled 64 KiB transfers.

Only the calibrated workloads establish allocation comparisons. The
ordinary .NET 10 Server GC counter can omit retired heaps. Retain the raw
readings and unavailable flags. The separate calibrated tests demonstrate
an omission and the corrected count. See the [measurement procedure](../../docs/operations/dotnet11-streaming-qualification.md).

## Build boundaries

We measured [e6f0ba205](https://github.com/nickna/Conduit/commit/e6f0ba205750b620195840225b13a104eae9316a).
The packaged candidate adds the post-scrape probe and receipt checks.
Both revisions have the same service code, dependencies and runtime settings.
Keep their builds and image identities separate. Rebuilds require fresh checks.

The [first packaged run](https://github.com/nickna/Conduit/actions/runs/47553922433)
on the measured revision also passed all 21 jobs and four rehearsals.
We independently verified its [separate receipts](dotnet11-scrape-first-images.json)
with `--check-tiering default`. That run predates the subscription probe.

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

All 21 [exact candidate CI jobs](https://github.com/nickna/Conduit/actions/runs/47554278193)
passed. The [receipts](dotnet11-scrape-images.json) contain full SHA-256
values. The table gives registry manifest prefixes for identification only.

| Image | x64 | ARM64 |
| --- | --- | --- |
| Gateway 11 | `901d51f1f4d44b47` | `05afe7faa07d1136` |
| Admin 11 | `8d8482369430b7aa` | `616fc7b5821cee86` |
| WebAdmin on all legs | `798dd3393a7104f7` | `74824c9c7328393b` |
| Gateway 10 fallback | `d2f0e91530ebd9b4` | `7e0e72a469131b81` |
| Admin 10 fallback | `c15fa857e6462290` | `430cdea90c6e9a4f` |

Run the [archive verifier](../../scripts/ci/managed-qualification/README.md)
with run ID `47554278193` and `--check-tiering default --require-scrape`. It independently checked the six GitHub ZIPs,
Docker archives, manifests, configs, layers, scan identities, Alpine packages,
boot records and four rehearsal reports. Save the archives and metadata
before expiry begins **January 4, 2027 at 18:56 UTC**. The runner registries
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
