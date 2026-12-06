# PostgreSQL compatibility for .NET 11

**Decision for [#1769](https://github.com/nickna/Conduit/issues/1769), December 4, 2026.**
Keep EF Core and Npgsql 11 for managed services on PostgreSQL **16 and 17**.
The tested application includes the [transaction failure fix](https://github.com/nickna/Conduit/commit/ef6acc1079e6fa3f1175060fb012ad01da169da2).
Both server majors passed migration and persistence checks. The
[managed release decision](dotnet11-managed-qualification.md) also depends on
image-specific rollback and workload evidence. Confirm each deployment separately.

## Deployment scope

- [Package pins](../../Directory.Packages.props) select EF Core, Relational,
  Design, the Npgsql provider and driver 11.0.0. The [tool manifest](../../.config/dotnet-tools.json)
  pins `dotnet-ef` 11.0.0. SQLite 11 is used in tests only.
- [Compose](../../docker-compose.yml) uses PostgreSQL 16. Keep existing supported
  majors during the application upgrade. Use 17 for new installations and
  keep each server patched. Both targets satisfy the
  [provider's PostgreSQL 16 default](https://www.npgsql.org/efcore/release-notes/11.0.html).
  No older target was identified in the deployment files. No dialect override
  is needed. PostgreSQL 15 and earlier and 18 or later are outside this qualification.
- Before deployment run `SHOW server_version_num` on the actual primary and
  replicas, verify the major and record the patch. Stop on an untested major.
  No live deployment inventory was inspected. Remove obsolete multiplexing
  options from [connection strings](postgresql-connection-configuration.md).
  If dashboards group by pool name, check the [Npgsql 11 application-name
  label change](https://www.npgsql.org/doc/release-notes/11.0.html).
- Use the [standalone migrator](../../scripts/migrations/README.md). This fix
  changes neither schema nor compiled model. The separate batch feature
  adds four migrations and requires a compatible fallback. Retain migration history and test
  fallback application images against the migrated database before promotion.

## Checks on the intended database versions

The [private pool registration](https://github.com/nickna/Conduit/commit/4f333a6d6886411af1243c46863d04d9b4b26c32)
passed **705 cases on each of PostgreSQL 16.15, 16.16, 17.11 and 17.12**
with Redis 7.4.11. The [test record](../../evidence/dotnet11-qualification/dotnet11-isolated-database.json)
covers 627 persistence, 18 migration, 23 composition and 37 provider tests
per version, plus ten separate metrics tests. None failed or skipped.
The four additional [composition cases](../../Tests/ConduitLLM.Tests/HostCompositionTests.cs)
register an unrelated pool before and after each host configures its services.
Each detached reader still selects the same database as its writer.

### Before isolating the read pool

The [pooled spend build](https://github.com/nickna/Conduit/commit/ba8640fa226633c96ec85fadac4de7d45111f520)
passed **701 cases on each of PostgreSQL 16.15, 16.16, 17.11 and 17.12**
with Redis 7.4.11. Each run covered 627 persistence, 18 migration, 19 host
composition and 37 provider cases. None failed or skipped. Ten separate
metrics tests passed. The [result hashes and image IDs](../../evidence/dotnet11-qualification/dotnet11-pooled-database.json)
identify the four local Release runs.

After [batch inference](https://github.com/nickna/Conduit/pull/1805) merged,
the [integrated application](https://github.com/nickna/Conduit/commit/4c27aed236e2ff7f83af1bcb824950eed3c3d1b0)
passed **694 cases on each of PostgreSQL 16.15, 16.16, 17.11 and 17.12**.
The [test record](../../evidence/dotnet11-qualification/dotnet11-integrated-database.json)
includes local image IDs, result hashes and both attempts on 17.11. The first
concurrent run had two Windows socket address conflicts opening connections.
All suites passed on fresh 17.11 containers. Each completed set includes
623 persistence, 18 migration, 16 composition and 37 provider cases with
no skips. Ten metrics endpoint tests passed separately.

We repeated the same checks at the [Admin tiering revision](https://github.com/nickna/Conduit/commit/e6ea6b85f91e3014be5531b93d0f01e8b544fdab)
after changing the managed Release Admin tiering default. All 694 cases
passed on each of the four versions in sequence. The ten metrics tests
also passed again. See the [separate result hashes](../../evidence/dotnet11-qualification/dotnet11-release-database.json).

These tests cover upgrading from the pre-batch schema with existing synchronous
accounting data. The [packaged rehearsal](../../scripts/ci/managed-qualification/README.md)
checks the standalone upgrade and swaps between two builds that recognize
all 58 migrations. The historical .NET 10 fallback expects the earlier
schema. Keep the upgraded schema and use compatible rollback binaries.

### Earlier builds

The [evidence file](../../evidence/dotnet11-qualification/dotnet11-database-evidence.json) records source revisions,
immutable server images, local TRX hashes, SQL hashes and individual read
timings. Tests used SDK 11.0.100 and runtime 11.0.0 on Windows x64 with
disposable Linux x64 PostgreSQL and Redis 7.4.11 containers.

| Original check at `ef6acc107` | PostgreSQL 16.16 | PostgreSQL 17.12 |
| --- | ---: | ---: |
| Release migration gate | 18/18 | 18/18 |
| Shared EF and typed Npgsql parity selector | 610/610 | 610/610 |
| Transaction recovery subset, also rerun separately | 11/11 | 11/11 |

No failures or skips occurred in these runs. The subset is included in the
610. Migration cases exercise empty and previous schemas, safe reruns, failure
and repair, Wolverine provisioning and relationship data through upgrade and
rollback. The shared suite includes amount precision, idempotency, ledger
replay, request logs, cancellation, routing and pricing. Its local process
probe used the managed build. The earlier [managed CI](https://github.com/nickna/Conduit/actions/runs/46378111795)
and [Native AOT workflow](https://github.com/nickna/Conduit/actions/runs/46378111742)
cover the original EF 11 merge, including compiled-model checks. Native
promotion and isolated query precompiler failures remain separate work.

## Managed Gateway spend reads

Gateway can reuse up to eight idle EF contexts for the detached spend
snapshot. Each call leases its own context and queries current group
membership and balance. No balance or membership is cached. Full reads,
writes and transactions retain the ordinary factory. The
[shared registration](../../Shared/ConduitLLM.Configuration/Repositories/ReadContextFactoryExtensions.cs)
uses the same factory identity check as Admin. Custom factories retain
control of reads. Both services use a private registration key for their
own pool. A host can supply an unrelated pool before or after composition
without changing which database handles these reads. Native AOT keeps its
typed store.

The [PostgreSQL tests](../../Tests/ConduitLLM.IntegrationTests/Tests/VirtualKeyRuntimePersistenceParityTests.SpendProjection.cs)
observe distinct leases on one context, interleave ordinary reads, change
membership and balances, commit and roll back writes, and cancel waits for
connections and SQL. Keep those checks when changing context state,
interceptors or factory lifetimes.

## Managed Admin settings reads

The [Admin change](https://github.com/nickna/Conduit/commit/28d4b2e7654e5de0cde305aea8b67692e34840db)
addresses the [measured cost of Admin reads](../../evidence/dotnet11-qualification/dotnet11-runtime-matrix.md).
Managed Admin can reuse EF contexts for the three detached global-setting
queries. Each call still issues fresh SQL, honors cancellation and returns
independent entities. Writes retain the original factory. Native AOT keeps
its typed Npgsql store. The [factory correction](https://github.com/nickna/Conduit/commit/e430f455b291a7dba9f8f66114557f95e308b673)
checks the factory that the repository actually received against the
original singleton for that provider. A replacement handles both reads
and writes, even when it has the same type, uses a different database,
changes on each resolution or removes the original EF options.

The process keeps up to eight idle read contexts, matching the measured
concurrency. More calls may lease separate contexts immediately. Each query
disposes its lease and returns its connection to the host-owned data source.
The pool uses the ordinary EF options, model, retry policy and singleton query
monitor. The context carries no tenant or request state. Revisit reuse before
introducing such state, mutable interceptors or per-request connection options.
The standalone EF pool has no disposal API. Its idle managed contexts live
with the host and hold no open transaction or checked-out connection.

On December 5 UTC the Release repeat at `28d4b2e76` passed 18 migration cases and all 611
shared parity cases on each of the same two server images. The 11 recovery
cases and the new [pooled read case](../../Tests/ConduitLLM.IntegrationTests/Tests/GlobalSettingRepositoryParityTests.cs)
also passed separately on both. They are included in the 611. The new case
checks fresh data across writes, mutation isolation, cancellation and
concurrent reads. All 14 [host composition tests](../../Tests/ConduitLLM.Tests/HostCompositionTests.cs)
passed with the PostgreSQL 16 and Redis setup, including same-type overrides.

The `e430f455b` repeat passed the same 18 migration and 611 parity
cases on both versions, including separate runs of all 11 recovery cases
and the pooled read case. The PostgreSQL 16 setup passed 16 host composition
cases. The two added cases exercise transient factories and removal of the
original options. Neither repeat had skips. The SQL and timing study below
remains the original run.

## Managed Gateway provider selection

The [provider read](../../evidence/dotnet11-qualification/provider-selection.md)
at `aa77c9b3d` uses one database statement per managed chat route for
provider status and credentials. Both now reflect the same snapshot.
Rotation committed after the read takes effect on the next selection.
There is no new cache or migration. Explicit readers and custom credential
policies keep their existing paths.

We tested the same product with the added tests at
[`924abc3e7`](https://github.com/nickna/Conduit/commit/924abc3e7fe28374fe19788826a68b09620ee079).
On each of PostgreSQL 16.16 and 17.12, the Release build passed all 616
persistence cases, 18 migration cases, 16 host composition cases and 35
focused provider selection and client factory tests. The same counts passed
on 16.15 and 17.11. There were no skips. These runs used disposable Linux
containers with Redis 7.4.11 and the Windows x64 .NET 11 test host.
After adding the Configuration type forwarder, we repeated all four suites
at [`7b13a4e52`](https://github.com/nickna/Conduit/commit/7b13a4e52c8c71d84efe20406aac4f4f25a72924)
on 16.16 and 17.12. All 685 cases passed on each version without skips.
The two contract boundary checks also passed with the forwarder.

After changing the Prometheus subscription, we rebuilt and tested both
[`5bb966c66`](https://github.com/nickna/Conduit/commit/5bb966c663541fd7411cbf9602cd6516e825dc9d)
with normal tiering and [`8bb7f0552`](https://github.com/nickna/Conduit/commit/8bb7f055257d940a31f9cc6930446a97909e3b7e)
with Gateway dynamic PGO off. All 685 cases passed for each build on
**each** of 16.15, 16.16, 17.11 and 17.12 with Redis 7.4.11. None were
skipped. All ten scrape endpoint tests passed separately on both. See the
[earlier packaged assessment](../../evidence/dotnet11-qualification/managed-release-8bb7f0552.md)
for image, host and rollback evidence.

The [shared snapshot test](../../Tests/ConduitLLM.IntegrationTests/Tests/ProviderPersistenceParityTests.RuntimeSelection.cs)
now covers both the EF and typed Npgsql readers, including deletion and
fresh credential rotation. The EF test enables split queries by default
and checks that the selection still executes one command.

## Managed Gateway spend reads

The [spend projection](../../evidence/dotnet11-qualification/spend-projection.md)
at `bd5ae502a` reads just the group ID and balance for billing through EF.
It uses one fresh query and leaves authentication, writes and the typed
Npgsql path unchanged. We tested a Release build from `eba925cd4`, which
adds integration tests and documentation to that same application.

Both 16.16 and 17.12 passed 18 migration cases and all 615 parity cases.
The 11 recovery cases, pooled read case and six
[spend cases](../../Tests/ConduitLLM.IntegrationTests/Tests/VirtualKeyRuntimePersistenceParityTests.SpendProjection.cs)
also passed separately on both. Two existing spend cases now run against
each adapter. Two additional EF cases check transaction visibility and
retry after a serialization failure. The 16.16 setup passed 16 host
composition cases. No tests skipped. The earlier SQL hashes and timings
cover the original repository reads.

## Transaction failures and recovery

The non-retrying provider can now surface transient errors directly.
Wolverine schema preflight already inspects direct PostgreSQL, Npgsql and timeout
errors as well as wrapped causes. Admin and Gateway configure up to five provider
retries with a ten-second maximum delay. A retry strategy does not make a
provider dispatch or a second application request safe to repeat.

During `SaveChanges`, SQLSTATE `40001` (serialization failure) and `40P01`
(deadlock) can surface as `DbUpdateConcurrencyException` with a PostgreSQL
cause. Explicit transaction commits can report the database error directly.
Ten repository handlers previously treated every concurrency exception as a
stale row, potentially returning false, reporting a lost lease or reapplying
edits. They now [handle only conflicts without an underlying failure](../../Shared/ConduitLLM.Configuration/Utilities/DbUpdateExceptions.cs).
This covers async tasks, functions, IP filters, notifications, providers and
virtual keys. A transaction error propagates with its cause intact.

- [Execution tests](../../Tests/ConduitLLM.IntegrationTests/Tests/FunctionExecutionPersistenceParityTests.TransactionFailures.cs)
  inject both SQLSTATEs from PostgreSQL triggers. These are deterministic
  server aborts, independent of lock scheduling. Both EF writers expose the
  PostgreSQL cause directly under the concurrency exception or under the
  retry-limit chain after exhaustion. Failed updates retain version 7 and a
  later successful write advances it once to 8. Genuine stale snapshots still
  lose to the stored winner. After an incurred provider call, a failed result
  write followed by successful error recording preserves the response and
  exact 0.12345678 cost with one dispatch.
- [Balance tests](../../Tests/ConduitLLM.IntegrationTests/Tests/VirtualKeyRuntimeRetryPersistenceTests.cs)
  abort the ledger insert after the group update. Each retry starts a new
  transaction. Cancellation leaves 100 and no debit, including interruption
  of nonzero backoff. Recovery and same-key replay leave 97 and exactly one
  debit of 3. A conflicting amount is rejected and the single connection is
  reusable.
- Persistent storage failure after dispatch still requires reconciliation.
  Preserve the execution ID, response, usage evidence and outstanding holds.
  Check the durable claim and ledger before any compensation. Never redispatch
  solely because an update failed. An unkeyed caller resubmitting a request can
  cause another external action.

## Query review

The [EF 11 breaking changes](https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-11.0/breaking-changes)
for Cosmos and SQL Server do not apply. No application split-query mode,
owned JSON collections or shared owned navigations were found. The migration
gate checks discovery and the existing migration chain. The design package
remains explicit under `ConduitEfTooling`. Existing converted collection
values are covered by the persisted-value parity cases.

The [read comparison](../../scripts/qualification/compare-persistence-reads.cs)
ran the same repository methods with EF 10.0.15 and provider/driver 10.0.4
from `729acba5`, then with EF/provider/driver 11.0.0. Both used .NET 11.
Captured SQL and parameter types matched across server versions. Comparing
providers, virtual-key reads, alias routing, scalar model prices, route policy,
credential selection and eligible function pricing were unchanged.

For model-cost graphs by ID, name and page, EF 11 dropped the final implicit
identifier ID sort. The parent ordering, joins and filters remained intact.
Each build returned 439 costs and all 445 identifier-to-model relationships,
checked against the tables. Pricing tests membership with `Any` and ranks the
parent costs. Admin association arrays have no documented order and can
appear in a different order. Consumers should use IDs for identity.

The table gives pooled median / nearest-rank p95 elapsed milliseconds for
the changed repository reads, including client materialization. Each server
used four alternating pairs of fresh Release processes, ten warmups and 50
measured iterations per process, one caller, a warm database and the migrated
catalog. Each iteration loaded one multi-identifier price by ID and then all
five pages. SQL logging was disabled during timing.

| Server | Read | EF 10 | EF 11 |
| --- | --- | ---: | ---: |
| 16.16 | By ID | 1.92 / 2.81 | 1.84 / 2.38 |
| 16.16 | All pages | 30.85 / 41.69 | 30.95 / 42.22 |
| 17.12 | By ID | 2.01 / 2.73 | 1.87 / 2.66 |
| 17.12 | All pages | 33.75 / 41.43 | 30.51 / 41.54 |

The shared development host showed variation between pairs and no consistent
slowdown warranting a query rewrite. These diagnostic timings cover repository
reads only. They establish no release budget, production throughput, CPU,
allocation or cache-hit claim. Recheck plans against deployment cardinality
if pricing misses or Admin catalog loads slow down.

## Reproduce

Use an isolated PostgreSQL server with permission to create test databases
and a disposable Redis. Set `CONDUIT_LOCK_TEST_POSTGRES` to an Npgsql
connection string, `DATABASE_URL` to the same target, and
`CONDUIT_LOCK_TEST_REDIS` and `CONDUIT_CACHE_TEST_REDIS` to the Redis endpoint.
Repeat on each version. The [two-major workflow](../../.github/workflows/distributed-lock.yml)
also runs the 11 recovery cases and retains their TRX results.

```powershell
$env:CONDUIT_CI_REQUIRED_INFRASTRUCTURE = 'true'
dotnet test Tests/ConduitLLM.Tests --filter 'Component=ReleaseMigration'
dotnet test Tests/ConduitLLM.Tests -c Release --filter 'FullyQualifiedName~HostCompositionTests'
dotnet test Tests/ConduitLLM.Tests -c Release --filter 'FullyQualifiedName~ProviderRuntimeSelectionTests|FullyQualifiedName~DatabaseAwareLLMClientFactoryTests'
$selector = Select-String .github/workflows/native-aot.yml -Pattern 'filter: FullyQualifiedName~PersistenceParityTests'
if (@($selector).Count -ne 1) { throw 'Check the shared persistence selector in native-aot.yml' }
dotnet test Tests/ConduitLLM.IntegrationTests --filter $selector.Line.Trim().Substring(8)
dotnet run --project tools/ConduitLLM.Migrator
dotnet run -c Release --file scripts/qualification/compare-persistence-reads.cs
dotnet run -c Release --no-build --file scripts/qualification/compare-persistence-reads.cs -- --measure
```

For the control, copy the same probe to the same relative path in a separate
`729acba5` checkout. Run the final two commands there against the same
already migrated catalog. Compare SQL output using LF line endings. Alternate
the measurement order by pair. The local TRX hashes identify the observed
runs and are not expected to match a rerun with fresh IDs and timestamps.
