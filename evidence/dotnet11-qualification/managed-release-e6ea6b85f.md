# Earlier integrated build with managed Admin dynamic PGO disabled

**Historical assessment.** See the [current decision](managed-release.md).
This build predates the Gateway spend context pool. V3 remained on hold.

[PR #1806](https://github.com/nickna/Conduit/pull/1806) tracks the managed
migration work for [#1763](https://github.com/nickna/Conduit/issues/1763).
This assessment covers native Linux x64 and ARM64. It uses the
[packaged candidate](https://github.com/nickna/Conduit/commit/e6ea6b85f91e3014be5531b93d0f01e8b544fdab)
after [batch inference](https://github.com/nickna/Conduit/pull/1805) merged.
Use the [image receipts](dotnet11-release-images.json) to identify the
exact binaries in each rehearsal.

## Decision by target

| Managed target | Lab decision | Release condition |
| --- | --- | --- |
| Linux x64 | Advance to staging | Check short burst memory, first launch and the timing controls below on the intended processors. |
| Linux ARM64, Neoverse-N2 | Advance to staging | Recheck Admin memory headroom, audio latency and mixed tails on the intended processors. |
| Linux ARM64, Neoverse-V3 | Hold | The higher CPU cost for mixed Responses streaming recurred across builds. Also recheck tools and the earlier fast transfer slowdown. Require a fix with passing native controls before promotion. |

These decisions apply to the tested workloads. **Production promotion remains
on hold for every target.** Do not infer coverage of a different CPU model,
deployment configuration or workload from the architecture name alone.

No limit was waived. These are controlled lab results. There are no staging
or production observations, live inventory checks or deployed digests.
Merging, tagging, deploying and promoting Native AOT require separate decisions.

## Performance

The owner [agreed the limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929)
before comparison. Each native host uses [corrected .NET 10](https://github.com/nickna/Conduit/commit/911d7b6bbe54b4a6b77058b75ee2a86bc2d59097)
as its performance reference. SDK/runtime versions are 10.0.404/10.0.15
and 11.0.100/11.0.0. The differences include application and dependency
changes. These loopback workloads measure host publications. The separate
image rehearsals below exercise the packaged services.

* Require at least 95% of validated throughput. Allow 5% more process CPU
  and allocated bytes per validated request and 10% more sampled peak
  working set. Only calibrated allocation comparisons count. The ordinary
  .NET 10 Server GC counter can omit retired heaps.
* For completion p50, p95 and p99 allow the larger of 5% or 2 ms. For
  readiness allow the larger of 10% or 50 ms. Apply time allowances per
  pair. Require 100 observations per process for p95 and 1,000 for p99.
  Report first content separately.
* Apply each metric independently. In two control blocks and two comparison
  blocks, both directions between identical copies must be at most 1.05.
  Compare the candidate with both copies in each comparison block. Four
  passes with valid controls support the workload. Four misses with valid
  controls establish a repeatable regression. Mixed findings, failed
  controls and insufficient samples remain undecided. Keep host models
  separate and check adverse signals on the actual hardware.
* A green workflow alone cannot establish performance. The broad matrix
  lacks independent copies. Use its signals to select focused checks.
  See the [measurement procedure](../../docs/operations/dotnet11-streaming-qualification.md)
  for paired medians, replay and accounting.

### Which build each result covers

The [integrated Gateway](https://github.com/nickna/Conduit/commit/d5a5852bea5ca3b6428d71ad0c912c580ca655f1)
includes the batch changes and uses the revised rollback procedure. The
[packaged candidate](https://github.com/nickna/Conduit/commit/e6ea6b85f91e3014be5531b93d0f01e8b544fdab)
changes only the Admin project. Gateway sources, settings and dependencies
are identical. Keep each run's binaries and receipts separate. The broad
matrix includes the earlier Admin build. Use the focused repeat for the
selected Admin settings.

| Study | What it established |
| --- | --- |
| [Broad matrix](dotnet11-integrated-matrix.md) | All eight archives replayed. The 10,000-chunk case used about 60% less CPU on x64 and 58% less on ARM64. Rates rose 86% and 101%. |
| [Controlled streams](dotnet11-integrated-streaming.md) | All 18 primary decisions passed. Two slow readers used 43–49% less CPU on x64 and about 47% less on ARM64. Calibrated allocations fell about 24% on paced streams and 29% on bursts. |
| [Repeated short x64 burst](dotnet11-integrated-burst.md) | Both Xeon hosts met the limit. Peak rose 8.16–9.52% across four comparisons. Some individual rounds exceeded 10%. Keep the earlier mixed result. |
| [Responses and tools](dotnet11-integrated-core.md) | All 28 isolated decisions passed. Responses rate rose 27–36% and tools rate rose 19–20%. |
| [Mixed traffic](dotnet11-integrated-mixed.md) | All seven rates passed on both targets. Of 86 decisions, 79 passed, four split and three lacked stable controls. |
| [Further ARM64 mixed traffic](dotnet11-integrated-mixed-arm64.md) | The N2 Chat rate copy ratio reached 1.05137. Both controls reconciled all calls. Comparison jobs stayed gated and this run supplied no V3 evidence. |
| [Chat, audio and fast transfer](dotnet11-integrated-short.md) | All observations met their numerical limits. Three latency controls failed. The two ARM64 fast comparisons used N2. |
| [ARM64 1 MiB audio](dotnet11-integrated-audio.md) | Rate rose on both N2 and V3. The V3 p50 copy check failed. |
| [Admin trials](dotnet11-admin-runtime.md) | All 16 decisions passed in the complete collections with dynamic PGO off. Peak working set rose 3.01–6.88% on x64 and 9.18–9.48% on ARM64. Allocated bytes per read fell about 62%. |

### What to check in staging

* **Processor model matters.** In mixed traffic, ARM64 Responses streaming
  used 10–11% less CPU per request on Neoverse-N2. On V3 it used 6.6–7.4%
  more, adding 0.449–0.504 CPU ms per request. Earlier V3 builds with
  dynamic PGO disabled showed the same direction. Standard tools also
  split. Do not average the models together. Check sustained CPU after
  other traffic and the earlier V3 fast transfer slowdown.
* **Measure tail latency and first content separately.** The mixed x64
  Chat p99 control failed. On ARM64 the Responses JSON p95 and standard
  tools p99 controls failed. Chat and enhanced short p99 split on N2.
  Short x64 Chat p95 and four-client audio p50 (1 MiB x64 and ARM64,
  8 MiB ARM64) also lack stable controls. The broad audio rate signals
  did not repeat in the focused comparisons. Verify backpressure, small
  buffers, cancellations, deadlines and actual network conditions.
* **Allow for startup and peak memory.** The first integrated Admin build
  [exceeded the ARM64 memory limit](dotnet11-integrated-admin.md). Changing
  Admin tiering resolved that repeatable miss with little margin. Check
  simultaneous cold starts, replica memory limits and long-lived workers.
  The same setting can change throughput as processes warm up. In a short
  x64 Gateway burst one Xeon peak ratio reached 1.1155. Most of the
  difference was present after eight warmups. Sustained peaks met the
  limit on both sampled processor models.
* **Price lookups cost more in the broad probe.** All six medians rose.
  The largest increases were 146 µs for an x64 Redis hit and 213 µs for
  an ARM64 cold fill. Both were under the 2 ms allowance. There were no
  independent timing controls. Recheck the site's hit mix and tail costs.
  Keep graph isolation and ownership guarantees.
* **Separate known spend from unresolved usage.** In each main matrix
  database, the corrected reference and candidate each recorded 3.76443750
  USD in matching cost and ledger debit and retained 2.2768000 in holds.
  The six small-buffer diagnostic transfers completed. Retain earlier
  deadline failures and indeterminate usage. The online request catalog
  does not establish inference batch capacity.

## What resolved the earlier holds

The [earlier assessment](managed-release-8bb7f0552.md) links each experiment,
including rejected builds, calibration failures, invalid controls and browser
failures. Keep the historical and integrated measurements separate.

* Preserve PostgreSQL transaction aborts for retry. Reuse contexts for
  detached managed Admin settings reads. The [database review](../../docs/operations/dotnet11-database-compatibility.md)
  covers transactions, service overrides and four server versions.
* Decode ordinary OpenAI frames once and preserve custom hooks. Read only
  [membership and balance](spend-projection.md) for spend checks. Use one
  [fresh provider snapshot](provider-selection.md) when the built-in managed
  repositories share a store. The integrated factory also uses the shared
  Chat route selector from the batch change.
* Exclude the [async trace provider](dotnet11-scrape-local.md) from the
  Prometheus counter adapter in both APIs. A scrape previously activated
  async profiling. Explicit tracing remains available. Keep tiered compilation
  on and default dynamic PGO off for the managed Release Gateway. The
  [default-tiering trial](managed-release-5bb966c66.md) still used more CPU
  on long streams after mixed traffic.
* Keep caller-owned pricing graphs under [ADR 0010](../../docs/decisions/0010-gateway-pricing-ownership.md).
  Keep the spend receive batch at ten and one ordered worker polling every
  250 ms. [#1784](https://github.com/nickna/Conduit/issues/1784) tracks capacity.

## Images and rollback

**After the batch migrations, use a fallback that recognizes the new schema.**
The corrected .NET 10 APIs remain useful for timing. Their readiness probe
expects the old last migration. The [historical 10 → 11 → 10 swaps](managed-release-8bb7f0552.md)
apply only to databases with that earlier schema.

The [new rehearsal](../../scripts/ci/managed-qualification/README.md) initialized
54 migrations from [the earlier master](https://github.com/nickna/Conduit/commit/624c18312786c65bac58a774a1b2279588daed0b).
The candidate's standalone migrator added exactly the four batch migrations.
Each leg then ran its own migrator and started in Wait mode. Both the
[.NET 11 fallback](https://github.com/nickna/Conduit/commit/14fae0cb6180470724494362fd3ea8570dde5cc0)
and the candidate preserved all 58 entries through fallback → candidate →
fallback. WebAdmin kept its patched image and public origin across both swaps.
The five batch tables stayed empty. Verify existing inference jobs and
storage separately. The queued spend flush exercises a different contract.

All 21 [CI jobs](https://github.com/nickna/Conduit/actions/runs/47581331365) passed at `e6ea6b85f91e3014be5531b93d0f01e8b544fdab`.
We verified six ZIP digests, image layers, scan results and four swap rehearsals.
Preserve the archives and their receipts in durable storage before the first
expiry on **January 4, 2027 at 23:35 UTC**.
The runner registries are temporary. Use the full digests from the receipts.

| Image manifest prefix | Linux x64 | Linux ARM64 |
| --- | --- | --- |
| Admin | `74097a05910f4019` | `4f4afc844cb91629` |
| Gateway | `696b56d8b85e7966` | `83fe451bc1b9006a` |
| WebAdmin on every leg | `a60f3f39f165d0c2` | `1fba5c95b84a7fb0` |
| Fallback Admin | `0abb8a4ba9328872` | `dcc01c14976c6f90` |
| Fallback Gateway | `583f8af37624332e` | `7df33d4d5bb64323` |

The native runners used Linux 7.0.0-1020-azure with PostgreSQL 16.16 and
17.12. The receipts identify the service, database, Redis and browser
versions. No scan reported a high or critical finding. Each API image had
128 medium and five low findings. WebAdmin had none. Rescan before promotion.
The injected worker faults exited 139 on x64 and 133 on ARM64. Investigate
any such exit outside this deliberate failure test.

To reproduce the receipts, follow the [archive instructions](../../scripts/ci/managed-qualification/README.md#reproduce-the-image-receipts)
with run ID `47581331365`, both tiering checks set to `disabled`,
`--require-scrape` and `--batch-schema`. The earlier integrated build
also passed [all 21 jobs](https://github.com/nickna/Conduit/actions/runs/47572101070).
Its [separate receipts](dotnet11-integrated-images.json) require
`--check-admin-tiering default`. Its Admin memory result ruled it out.

The rehearsals retained protected credentials, the key ring, durable message
delivery and cache invalidation. All 36 Chromium visits rendered the key and
completed both Admin reads. The browser exercised real preflights and one-use
credential replay failed as required. The signed session was offline.
Verify live login, expiry and revocation separately.

Each isolated store settled twelve requests for exactly 0.00480000 USD,
leaving 99.99520000. A cancelled stream settled its known 0.00040000 once
and retained the original unresolved 0.01601 hold and owner. A separate
replayed debit settled 0.00000100 once in the original billing hour. Known
pending spend drained. **Full reconciliation remains false for indeterminate
usage.** Preserve each hold, its evidence and all historical failures.

Both APIs rejected invalid settings and honored environment overrides.
After a scrape, runtime counters remained enabled and async profiling stayed
off. A deliberate worker failure produced logs, shutdown, a nonzero exit,
one supervised restart and restored readiness. The process start metric
advanced. Explicit SIGTERM exited zero for the APIs and 143 for WebAdmin.
Every rehearsal cleaned up its fixtures.

## Before promotion

Follow the [staging gates](../../docs/operations/dotnet11-managed-qualification.md#staging-checks-for-the-managed-candidate)
and [rollback procedure](../../docs/operations/dotnet11-managed-qualification.md#managed-rollout-and-rollback-procedure).
Verify the exact protected master revision, deployment and fallback digests,
image policy, backups, keys, CPU models, runtime overrides, network, live
identity flow, queues and sustained traffic. Exercise the [batch drain and
recovery procedure](../../docs/operations/batch-rollout.md#drain-and-recover)
where applicable. Recheck every undecided or adverse comparison relevant
to the deployment. Stop for inadequate evidence or a missed limit. A
repeatable miss requires a fix and retest or explicit acceptance by a named
owner for that build, workload, target and cost. On correctness failure stop
admission and preserve the ledger, unresolved holds and durable queue state
through recovery. Never downgrade the schema to force readiness.
