# Persistence and schema ownership

Admin and Gateway share a PostgreSQL schema. Production runs managed .NET
with EF Core for most operations. NativeAOT canaries replace selected stores
with typed Npgsql implementations. Some operations use the same SQL in both
runtimes, including [batch transactions](#batch-transactions).

## Adding a persistence operation

1. Define a named operation in [Persistence.Abstractions](../../Shared/ConduitLLM.Persistence.Abstractions/).
   Specify which rows a caller can see, ordering, empty inputs and cancellation.
   Return materialized results. Keep query expressions, contexts and driver
   types inside the adapter.
2. Implement the managed path in [Configuration](../../Shared/ConduitLLM.Configuration/Repositories/README.md).
   Register shared services and cache decorators through
   [Persistence.Composition](../../Shared/ConduitLLM.Persistence.Composition/PersistenceServiceCollectionExtensions.cs).
   Reuse the [host data source](../operations/postgresql-connection-configuration.md#pool-ownership).
   For writes, trace the transaction, [invalidation event and next read](README.md#follow-a-change).
3. If a native workflow needs the operation, implement it in
   [Persistence.Npgsql](../../Shared/ConduitLLM.Persistence.Npgsql/) and
   select it in the host. Check the [dependency boundaries](../operations/aot-dependency-boundaries.md)
   and exercise both stores against the same [disposable PostgreSQL fixture](../operations/dotnet11-database-compatibility.md#reproduce).
   Compare persisted values and outcomes under contention, rollback,
   cancellation and replay.
4. Verify the selected path in a published native process. Check the
   [Gateway](../operations/gateway-native-aot-feature-matrix.md) or
   [Admin](../operations/native-aot-admin-feature-matrix.md) feature matrix
   for supported endpoints and workers.

For paged Admin history, filter and order rows consistently before taking a
page. Return the filtered count and enrich only the requested page. Compare
the [HTTP tests](../../Tests/ConduitLLM.Tests/Admin/Endpoints/AdminHistoryEndpointTests.cs)
with the [repository tests](../../Tests/ConduitLLM.Tests/Configuration/Repositories/AdminPaginationRepositoryTests.cs)
for notifications and function executions.

### Read coupled settings

Use [`GetValuesByKeysAsync`](../../Shared/ConduitLLM.Persistence.Abstractions/Interfaces/IGlobalSettingRepository.cs)
when several settings form one policy. [Admin IP filtering](../../Services/ConduitLLM.Admin/Features/IpFilters/AdminIpFilterService.cs)
reads the four policy keys together and falls back to configuration for each
missing key. [Routing defaults](../../Services/ConduitLLM.Admin/Services/AdminGlobalSettingService.cs)
read the policy document and the separate chat switch together.

Both [EF](../../Shared/ConduitLLM.Configuration/Repositories/GlobalSettingRepository.cs)
and [typed Npgsql](../../Shared/ConduitLLM.Persistence.Npgsql/GlobalSettings/NpgsqlGlobalSettingRepository.cs)
select only the requested keys and values in one statement. This keeps a
concurrent `UpsertManyAsync` commit from splitting a read across two versions.
The [PostgreSQL tests](../../Tests/ConduitLLM.IntegrationTests/Tests/GlobalSettingRepositoryParityTests.cs)
check the SQL command count, projection, cancellation and visibility after a write.

### Example from Gateway functions

The [configuration contract](../../Shared/ConduitLLM.Persistence.Abstractions/Interfaces/IFunctionExecutionConfigurationStore.cs)
includes disabled rows. Credential reads return primary keys first, then
sort by key name. The caller checks eligibility and decrypts the selected key.
The [parity tests](../../Tests/ConduitLLM.IntegrationTests/Tests/FunctionExecutionConfigurationPersistenceParityTests.cs)
check the [EF](../../Shared/ConduitLLM.Configuration/Repositories/EfFunctionExecutionConfigurationStore.cs)
and [Npgsql](../../Shared/ConduitLLM.Persistence.Npgsql/Functions/NpgsqlFunctionExecutionConfigurationStore.cs)
implementations, including cancellation while waiting for a connection.

[Managed registration](../../Services/ConduitLLM.Gateway/Features/Functions/FunctionServicesExtensions.cs)
selects EF for configuration, pricing and execution records.
[Native registration](../../Services/ConduitLLM.Gateway/Extensions/NativeRuntimePersistenceExtensions.cs)
selects typed stores for those operations. Both use the same
[Npgsql idempotency store](../../Shared/ConduitLLM.Persistence.Npgsql/Functions/NpgsqlFunctionExecutionIdempotencyStore.cs)
for durable execution claims. A failed write after provider dispatch requires
[recovery using the original execution](../api-guides/function-resources.md#retrying-an-execution).

## Batch transactions

[Configuration](../../Shared/ConduitLLM.Configuration/ConduitLLM.Configuration.csproj)
links the [batch SQL from Persistence.Npgsql](../../Shared/ConduitLLM.Persistence.Npgsql/Batches/)
so both batch stores enforce the same PostgreSQL locking and ownership checks.

- **Admission** commits the job, manifest and first due time together.
  Workers claim work with `FOR UPDATE SKIP LOCKED`. Writes check the claim
  token and deadline so a previous worker cannot commit progress after
  losing its lease.
- **Submission** belongs to the [worker](../../Services/ConduitLLM.Gateway/Features/Batches/BatchJobProcessor.cs)
  that commits `Ready` → `Submitting`. A worker that finds `Submitting`
  resumes polling with the saved provider job ID or suspends the job if
  the ID is missing. Another submission could charge twice.
- **Accounting** preserves the original owner, group, route and prices.
  A result digest detects conflicting replays. The [billing writer](../../Shared/ConduitLLM.Persistence.Npgsql/Batches/BatchBilling.cs)
  inserts the request log and attaches it to the item in one transaction.
  Check outcomes, log entries and totals before marking settlement complete.
  A terminal job can still need [billing reconciliation](../api-guides/batch-billing.md#operator-recovery).
- **File expiry** hides files from client reads. Unfinished jobs and
  outstanding settlements keep their files. Record deletion in PostgreSQL
  before removing the private object.

The [upgrade and parity tests](../../Tests/ConduitLLM.IntegrationTests/Tests/BatchRuntimePersistenceParityTests.cs)
run the [same contract](../../Tests/ConduitLLM.PersistenceAotTests/BatchStoreContract.cs)
against both adapters and check historical request logs after migration.

## Schema changes and readiness

The [standalone migrator](../../tools/ConduitLLM.Migrator/MigrationRunner.cs)
holds a PostgreSQL advisory lock across EF migrations, seeding and Wolverine
storage provisioning. With the default PostgreSQL transport in `Wait` mode,
[Wolverine startup](../../Shared/ConduitLLM.Messaging.Wolverine/WolverineStartupExtensions.cs)
checks the [release lock and schema](../../Shared/ConduitLLM.Configuration/Data/ReleaseMigrationStartupProbe.cs).
With automatic provisioning disabled, it also verifies message storage
before starting the bus.

In the default `Wait` mode, both APIs [poll at startup](../../Shared/ConduitLLM.Configuration/Data/MigrationWaitService.cs)
and [check the live schema](../../Shared/ConduitLLM.Configuration/HealthChecks/PendingMigrationsReadinessCheck.cs)
on every `/health/ready` request. The latest migration ID in `__EFMigrationsHistory`
must exactly match [`ConduitSchemaVersion.Current`](../../Shared/ConduitLLM.Configuration/Data/SchemaVersionProbe.cs).
Missing history and both older and newer versions fail readiness. Advancing
the schema can therefore take an already running API out of service.

Use the [migration tools](../../scripts/migrations/README.md) and update the
compiled ID with each migration. Add new structures first and defer drops and
renames until deployed code no longer needs the old schema.
Run the [release migration](../../Tests/ConduitLLM.Tests/Configuration/Data/ReleaseMigrationCommandTests.cs)
and [schema probe](../../Tests/ConduitLLM.IntegrationTests/Tests/SchemaVersionProbeTests.cs)
tests against disposable PostgreSQL. Qualify both release and rollback images
against the upgraded database before [deployment](../operations/deployment/migration-deployment-strategy.md).
