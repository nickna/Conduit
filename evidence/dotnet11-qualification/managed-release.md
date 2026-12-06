# Managed .NET 11 release decision

[PR #1806](https://github.com/nickna/Conduit/pull/1806) carries the managed
migration follow-up for [#1763](https://github.com/nickna/Conduit/issues/1763).
This assessment covers the [application with a private read pool](https://github.com/nickna/Conduit/commit/4f333a6d6886411af1243c46863d04d9b4b26c32) on native Linux x64 and ARM64.
The [image receipts](dotnet11-isolated-images.json) identify the exact
binaries in each upgrade and rollback rehearsal.

## Decision by target

**Advance the managed builds to controlled staging. Hold production on all
targets.** The comparisons below qualify the measured paths. No waiver
applies. A split result, a failed control or too few observations leaves
that metric undecided. Before serving production traffic, resolve every
such result that applies to the intended deployment.

| Native Linux target | Evidence supporting staging | What can still stop release |
| --- | --- | --- |
| x64 | Mixed CPU and throughput, calibrated allocations, database and rollback checks | Recheck short Chat and audio timings, cold starts, slow-reader memory and burst headroom. |
| ARM64 Neoverse-N2 | Mixed CPU and throughput, Admin memory, database and rollback checks on ARM64 | Recheck mixed tails, audio completion, replica headroom and constrained readers. |
| ARM64 Neoverse-V3 | Both independent V3 mixed hosts passed all controls. Responses streaming CPU stayed within 1.89% above baseline in the worst paired median. | Keep fast first-transfer capacity and completion open. Check mixed tails, memory and cold starts on the intended processors. |

The processor names identify performance hosts. The packaged rehearsals
cover both architectures on their recorded runners. A different processor,
image, runtime override or traffic mix needs its own checks. No staging or
production traffic was observed. The decision does not promote Native AOT.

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

## Measurements

**V3 Responses CPU.** The [earlier integrated build](dotnet11-integrated-mixed.md)
used 6.6–7.4% more CPU per validated mixed Responses stream on Neoverse-V3.
The [first pooled comparison](dotnet11-pooled-mixed-v3.md) brought that to
1.9–7.1% below the reference, including all 12 rotations on each of two
native V3 comparison hosts. The [private pool comparison](dotnet11-isolated-mixed-v3.md) put Responses SSE CPU at 0.9814–1.0189 times the two references (−0.128 to +0.129 CPU ms per validated request). Both hosts met the 5% limit against both copies. All 43 decisions passed, including p99. Standard and enhanced tools CPU ranged from 0.9778 to 1.0160. Chat JSON throughput rose 10.67–12.53%. Four V3 assignments supplied measurements across seven attempts. Seven N2 assignments stopped before measurement. Independent replay covered 840 windows and 924,000 calls. Log cost and ledger debit matched 69.30000000 USD. Late-position Responses SSE CPU ratios were 1.0248–1.0454. Recheck sustained mixed traffic on real V3 hosts.

The [processor check](../../scripts/qualification/README.md#reproducing-a-processor-specific-result)
ran before measurement. The targeted report records every assignment.
One [earlier run](https://github.com/nickna/Conduit/actions/runs/47598501249)
lost its runner during a control block. Only processor receipts survived.
It supplies no performance evidence. The new study starts with two fresh
controls. Keep the time spent waiting for matching runners outside the
application measurements.

| Study on the private pool build | Decision and limits of the evidence |
| --- | --- |
| [Ordinary mixed traffic](dotnet11-isolated-mixed.md) | All CPU and rate checks passed on x64 and N2. N2 Chat and Responses JSON p99 split. The x64 Responses JSON p99 control failed. |
| [Slow readers and long streams](dotnet11-isolated-streaming.md) | Controlled CPU ratios were 0.355–0.726. Calibrated allocation ratios were 0.704–0.743. Two ARM64 CPU controls failed and independent repeats passed. The x64 two-reader peak control failed, so that metric remains undecided. |
| [Fast V3 transfer](dotnet11-isolated-v3.md) | CPU, peak and readiness met the limits. Rate and p50 split. Reserve capacity and repeat before relying on these transfers. |
| [Chat and audio](dotnet11-isolated-audio.md) | 17 of 21 decisions met the limits. Four lacked stable controls, including x64 Chat p95, x64 single-client audio rate and both four-client audio p50 checks. |
| [Admin](dotnet11-isolated-admin.md) | All 16 decisions met the limits. Throughput rose 32–47% on x64 and 19–22% on N2. Allocations fell about 62%. Sampled peak rose up to 9.16% on x64 and 9.36% on N2. |
| [Broad matrix](dotnet11-isolated-matrix.md) | Use this to identify risks for controlled checks. It also covers pricing cache timings, cancellation accounting and small receive buffers. |

### Checks to repeat in staging

* **Budget for first requests.** In the cold V3 fast transfer study, one of
  four paired medians lost 6.83% of throughput and took 7.44% longer to
  complete. First content arrived 26–38 ms earlier and CPU fell in every
  pair, but reading the remaining body took longer. The other three medians
  met the limits. Keep the earlier [passing V3 study](dotnet11-pooled-v3.md)
  separate. Check real socket buffers, deadlines and sustained transfers.
* **Measure fresh starts and replica peaks.** The first broad Admin launch
  took 5.00 versus 2.76 seconds on x64 and 3.25 versus 1.43 seconds on V3.
  Subsequent launches changed much less. The [earlier short Admin studies](dotnet11-pooled-admin.md)
  straddled the ARM64 peak limit. Longer studies met it. Check simultaneous
  starts and do not size a replica from the median alone.
* **Measure tails with the site's traffic.** Keep the broad Chat p95, mixed
  p99 and audio results visible even when isolated checks improve. Recheck
  both single-client and concurrent uploads. Test slow clients after other
  traffic. The legacy ARM64 8 KiB diagnostic again timed out. The corrected
  and candidate transfers completed on both targets. One observation per
  build cannot establish the risk of stalling.
* **Preserve pricing isolation.** All six broad pricing p50 medians rose.
  The largest increases were 337 µs for an x64 Redis hit and 196 µs for an
  ARM64 cold fill. These stay below the 2 ms allowance. The probe lacks
  independent timing controls. Recheck the actual cache hit mix and tails.
* **Reconcile known usage.** In each main matrix store the corrected and
  candidate builds each recorded 3.76443750 USD in matching cost and ledger
  debit and retained 2.2768000 in holds. Preserve the separate legacy failures.
  Do not clear a hold to make reconciliation appear complete.

## Application changes

The [previous pooled build](managed-release-ba8640fa2.md) records the first
controlled V3 results after changing spend reads. We then isolated the pool
registration to protect embedded hosts. A separate concrete pool registered
by a host could otherwise redirect a read to another database while writes
continued against the original store. The new private key leaves the SQL,
pool bound and normal service configuration unchanged.

The [earlier integrated assessment](managed-release-e6ea6b85f.md) records the
V3 regression, Admin tiering decision and results before context reuse in
Gateway. Follow the [pre-batch history](managed-release-8bb7f0552.md) for
the original comparisons, rejected changes and failed trials.

* Lease contexts for detached Gateway spend reads. Each call still queries
  the database. The [four PostgreSQL runs](dotnet11-isolated-database.json)
  passed 705 tests apiece, plus ten separate metrics tests. Keep the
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

All 21 [CI jobs](https://github.com/nickna/Conduit/actions/runs/47598489929) passed at `4f333a6d6886411af1243c46863d04d9b4b26c32`.
We verified six ZIP digests, image layers, scan results and four swap rehearsals.
Preserve the archives and their receipts in durable storage before the first
expiry on **January 5, 2027 at 02:49 UTC**.
The runner registries are temporary. Use the full digests from the receipts.

| Image manifest prefix | Linux x64 | Linux ARM64 |
| --- | --- | --- |
| Admin | `fc8fc62682451f67` | `b1da92757eb8ef74` |
| Gateway | `925120902e0d7376` | `fae82394bb42cd4d` |
| WebAdmin on every leg | `e92d5ffea700ed04` | `34953763010be5fd` |
| Fallback Admin | `f74dcbbe5756907b` | `5871634820aaf130` |
| Fallback Gateway | `ca9c94dcce0bc296` | `82c64a0d7932c46b` |

The native runners used Linux 7.0.0-1018-aws on x64 and 7.0.0-1020-azure on ARM64, with PostgreSQL 16.16 and
17.12. The receipts identify the service, database, Redis and browser
versions. No scan reported a high or critical finding. Each API image had
128 medium and five low findings. WebAdmin had none. Rescan before promotion.
The injected worker faults exited 139 on x64 and 133 on ARM64. Investigate
any such exit outside this deliberate failure test.

To reproduce the receipts, follow the [archive instructions](../../scripts/ci/managed-qualification/README.md#reproduce-the-image-receipts)
with run ID `47598489929`, both tiering checks set to `disabled`,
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
