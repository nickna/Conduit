# Managed .NET 11 release decision

[PR #1806](https://github.com/nickna/Conduit/pull/1806) tracks managed
qualification for [#1763](https://github.com/nickna/Conduit/issues/1763).
This assessment covers the [pooled spend build](https://github.com/nickna/Conduit/commit/ba8640fa226633c96ec85fadac4de7d45111f520)
on native Linux x64 and ARM64. The [image receipts](dotnet11-pooled-images.json)
identify the exact binaries in each upgrade and rollback rehearsal.

## Hold pending native comparisons

Keep #1766 and the epic open. The previous build exceeded the mixed Responses
CPU limit on Neoverse-V3. The owner requires a verified fix. No exception
applies on either architecture. The database and packaged rehearsals below
passed. The performance decision for this build is pending on both targets.
No deployment, release tag, merge or Native AOT promotion is authorized.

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

The [V3 mixed comparison](https://github.com/nickna/Conduit/actions/runs/47585807803)
uses the spend change at `6b52e1446`. The packaged build combines that
identical application tree with the processor check in the harness.
The [V3 transfer comparison](https://github.com/nickna/Conduit/actions/runs/47586136249),
[ordinary mixed run](https://github.com/nickna/Conduit/actions/runs/47586133694)
and [broad matrix](https://github.com/nickna/Conduit/actions/runs/47586138786)
use the combined revision. Review the controls and each CPU model separately
before advancing. Keep every assignment and measured block.

## Application changes

The [previous assessment](managed-release-e6ea6b85f.md) records the V3
regression, the Admin tiering decision and the results before the Gateway
spend pool. Follow the [pre-batch history](managed-release-8bb7f0552.md)
for the original comparisons, rejected changes and failed trials.

* Lease contexts for detached Gateway spend reads. Each call still queries
  the database. The [four PostgreSQL runs](dotnet11-pooled-database.json)
  passed 701 tests apiece, plus ten separate metrics tests. Keep the
  [read isolation checks](../../docs/operations/dotnet11-database-compatibility.md#managed-gateway-spend-reads)
  when changing context state or service registration.
* Keep dynamic PGO off by default in managed Release Admin after the
  [memory comparison](dotnet11-admin-runtime.md).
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

All 21 [CI jobs](https://github.com/nickna/Conduit/actions/runs/47586194158) passed at `ba8640fa226633c96ec85fadac4de7d45111f520`.
We verified six ZIP digests, image layers, scan results and four swap rehearsals.
Preserve the archives and their receipts in durable storage before the first
expiry on **January 5, 2027 at 00:28 UTC**.
The runner registries are temporary. Use the full digests from the receipts.

| Image manifest prefix | Linux x64 | Linux ARM64 |
| --- | --- | --- |
| Admin | `c928595cc5611d0b` | `e23ea946473cad9d` |
| Gateway | `c8716e779176806d` | `9a113a40939209b5` |
| WebAdmin on every leg | `08b0d3b3e504c3b7` | `e1063b38814bcecd` |
| Fallback Admin | `747560743df28d07` | `7a14f03f3967513c` |
| Fallback Gateway | `ef4dd11d8f8c9916` | `c2ae93c1e85eb3bd` |

The native runners used Linux 7.0.0-1020-azure with PostgreSQL 16.16 and
17.12. The receipts identify the service, database, Redis and browser
versions. No scan reported a high or critical finding. Each API image had
128 medium and five low findings. WebAdmin had none. Rescan before promotion.
The injected worker faults exited 139 on x64 and 133 on ARM64. Investigate
any such exit outside this deliberate failure test.

To reproduce the receipts, follow the [archive instructions](../../scripts/ci/managed-qualification/README.md#reproduce-the-image-receipts)
with run ID `47586194158`, both tiering checks set to `disabled`,
`--require-scrape` and `--batch-schema`.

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
