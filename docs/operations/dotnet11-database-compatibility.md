# PostgreSQL compatibility for .NET 11

Conduit qualifies managed EF Core and Npgsql 11 services on **PostgreSQL 16 and 17**.
Use the [managed service runbook](dotnet11-managed-qualification.md) for image
qualification and rollback. The [release evidence](../../evidence/dotnet11-qualification/managed-release.md)
records the builds and workloads exercised on each platform.

## Deployment scope

- Check the [package pins](../../Directory.Packages.props) and [EF tool manifest](../../.config/dotnet-tools.json).
  The [Compose stack](../../docker-compose.yml) uses PostgreSQL 16. Keep the server major
  stable during an application upgrade.
- Run `SHOW server_version_num` on the primary and replicas and record the patch.
  Qualify other major versions separately. Remove obsolete multiplexing options
  from [connection strings](postgresql-connection-configuration.md).
- Rehearse the [migration and fallback](deployment/migration-deployment-strategy.md#before-tagging)
  on a restored copy before authorizing the release.

## Managed Gateway spend reads

The [spend projection](../../evidence/dotnet11-qualification/spend-projection.md)
reads current group membership and balance in one query. Gateway may reuse
idle contexts for these detached reads. Full reads, writes and transactions
use the ordinary factory. Neither balance nor membership is cached.

The [PostgreSQL tests](../../Tests/ConduitLLM.IntegrationTests/Tests/VirtualKeyRuntimePersistenceParityTests.SpendProjection.cs)
observe distinct leases on one context, interleave ordinary reads, change
membership and balances, commit and roll back writes, and cancel waits for
connections and SQL. Keep those checks when changing context state,
interceptors or factory lifetimes.

## Managed Admin settings reads

Managed Admin reuses EF contexts for detached global-setting queries. Each call
issues fresh SQL and returns independent entities. The [shared registration](../../Shared/ConduitLLM.Configuration/Repositories/ReadContextFactoryExtensions.cs)
checks factory identity in both hosts. A custom factory retains control of
reads and writes. NativeAOT uses its typed Npgsql store.

Both hosts return the connection to their data source when the lease ends.
Keep tenant and request state out of pooled contexts. Check concurrent reads,
cancellation, mutation isolation and visibility after writes with the
[settings tests](../../Tests/ConduitLLM.IntegrationTests/Tests/GlobalSettingRepositoryParityTests.cs).

## Managed Gateway provider selection

The [provider read](../../evidence/dotnet11-qualification/provider-selection.md)
loads provider status and credentials from one database snapshot. A later
rotation takes effect on the next selection. The [shared snapshot test](../../Tests/ConduitLLM.IntegrationTests/Tests/ProviderPersistenceParityTests.RuntimeSelection.cs)
covers deletion and rotation for both adapters. It also verifies that EF
uses one command even with split queries enabled by default.

## Transaction failures and recovery

The [managed EF registration](../../Shared/ConduitLLM.Persistence.Composition/PostgresServiceCollectionExtensions.cs)
allows up to five database retries with a maximum delay of ten seconds per
retry. Check for direct PostgreSQL, Npgsql and timeout errors as well as
wrapped causes. This database policy gives no assurance that a second
inference request or function dispatch is safe.

During `SaveChanges`, SQLSTATE `40001` (serialization failure) and `40P01`
(deadlock) can surface as `DbUpdateConcurrencyException` with a PostgreSQL
cause. Explicit transaction commits can report the database error directly.
Use the [conflict classifier](../../Shared/ConduitLLM.Configuration/Utilities/DbUpdateExceptions.cs)
to distinguish stale rows from underlying database failures. Preserve the
original cause on aborts. The [execution tests](../../Tests/ConduitLLM.IntegrationTests/Tests/FunctionExecutionPersistenceParityTests.TransactionFailures.cs)
exercise both SQLSTATEs. The [balance tests](../../Tests/ConduitLLM.IntegrationTests/Tests/VirtualKeyRuntimeRetryPersistenceTests.cs)
verify atomic rollback, cancellation and idempotent ledger replay.

Persistent storage failure after dispatch requires reconciliation.
Preserve the execution ID, response, usage evidence and outstanding holds.
Check the durable claim and ledger before compensation. Never redispatch
solely because an update failed. See [function execution recovery](../api-guides/function-resources.md#retrying-an-execution).

## Reproduce

Use an isolated PostgreSQL server with permission to create test databases
and a disposable Redis. Set `CONDUIT_LOCK_TEST_POSTGRES` to an Npgsql
connection string, `DATABASE_URL` to the same target, and
`CONDUIT_LOCK_TEST_REDIS` and `CONDUIT_CACHE_TEST_REDIS` to the Redis endpoint.
Repeat on each version. The [two-major workflow](../../.github/workflows/distributed-lock.yml)
also runs transaction recovery tests and retains their TRX results.

Run the checks from PowerShell 7 at the repository root. Use a fresh shell
for these test settings. Prepare the [EF tools](../../scripts/migrations/README.md)
for the release migration suite. The integration filter comes from the
[shared parity job](../../.github/workflows/native-aot.yml). That job sets
`CONDUIT_PERSISTENCE_PROBE_PATH` to the [published native probe](../../scripts/aot/persistence-native-smoke.ps1).
[Cleanup parity tests](../../Tests/ConduitLLM.IntegrationTests/Tests/NativePersistenceCleanupParityTests.cs)
use `dotnet` when the path is absent. Run the native job for native proof.

```powershell
$env:CONDUIT_CI_REQUIRED_INFRASTRUCTURE = 'true'
dotnet test Tests/ConduitLLM.Tests -c Release --filter 'Component=ReleaseMigration'
dotnet test Tests/ConduitLLM.Tests -c Release --filter 'FullyQualifiedName~HostCompositionTests'
dotnet test Tests/ConduitLLM.Tests -c Release --filter 'FullyQualifiedName~ProviderRuntimeSelectionTests|FullyQualifiedName~DatabaseAwareLLMClientFactoryTests'
$selector = Select-String .github/workflows/native-aot.yml -Pattern 'filter: FullyQualifiedName~PersistenceParityTests'
if (@($selector).Count -ne 1) { throw 'Check the shared persistence selector in native-aot.yml' }
dotnet test Tests/ConduitLLM.IntegrationTests -c Release --filter $selector.Line.Trim().Substring(8)
```

### Compare read queries

Use separate candidate and control checkouts with the same disposable
catalog. Check that `DATABASE_URL` and `CONDUIT_LOCK_TEST_POSTGRES` target
that database. Run `dotnet run --project tools/ConduitLLM.Migrator` from the
candidate checkout. [Import or configure](../api-guides/model-catalog.md)
at least one price linked to two or more model identifiers. A migrated
empty database cannot supply the [read probe](../../scripts/qualification/compare-persistence-reads.cs)
with its sample.

If the control lacks the probe, copy it to the same relative path so its
project reference resolves in that checkout. Run both commands in each
checkout, alternating the measurement order to reduce timing bias.

```powershell
dotnet run -c Release --file scripts/qualification/compare-persistence-reads.cs
dotnet run -c Release --no-build --file scripts/qualification/compare-persistence-reads.cs -- --measure
```

Compare generated SQL, parameter types, result membership and ordering
where the contract guarantees it. Keep the catalog unchanged during timing.
