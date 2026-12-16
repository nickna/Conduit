# Persistence and schema ownership

Gateway and Admin use managed .NET with EF Core in production. NativeAOT
canaries select typed Npgsql implementations for specific operations.
Both paths share one PostgreSQL schema. A successful native build alone
cannot establish the behavior of transactions, retries or concurrent writes.

The [standalone migrator](../../tools/ConduitLLM.Migrator/) owns schema changes
and Wolverine storage. The APIs compare the last migration with the version
they expect. When changing the schema, update the expected version and test
both the release and rollback images against the migrated database. Follow the
[migration procedure](../operations/deployment/migration-deployment-strategy.md).

## Adding a persistence operation

1. Put named operations in [Persistence.Abstractions](../../Shared/ConduitLLM.Persistence.Abstractions/).
   Return materialized values. Keep query expressions, ordering delegates,
   database contexts and driver types inside the adapter.
2. Implement the managed behavior in [Configuration](../../Shared/ConduitLLM.Configuration/)
   and wire dependencies through [Persistence.Composition](../../Shared/ConduitLLM.Persistence.Composition/).
   Use the [host data source](../operations/postgresql-connection-configuration.md#pool-ownership).
3. If a native host needs the operation, add the [typed adapter](../../Shared/ConduitLLM.Persistence.Npgsql/).
   Exercise both implementations against the same PostgreSQL contract,
   including rollback, cancellation, contention, and the persisted representation.
   See [database checks](../operations/dotnet11-database-compatibility.md).
4. Verify the selected adapter in a published native process before enabling
   that operation. Check the [Gateway](../operations/gateway-native-aot-feature-matrix.md)
   and [Admin](../operations/native-aot-admin-feature-matrix.md) profiles for
   endpoint and worker coverage. Production promotion has a separate
   [canary procedure](../operations/native-aot-canary.md).

For example, Gateway's [managed function registration](../../Services/ConduitLLM.Gateway/Features/Functions/FunctionServicesExtensions.cs)
and [native registration](../../Services/ConduitLLM.Gateway/Extensions/NativeRuntimePersistenceExtensions.cs)
select the stores for function configuration, credentials and execution.
Both the Chat and Functions features check access before reading configuration.
Pricing and durable execution claims have their own interfaces.

## Batch transactions

Batch workers can run on different replicas. Both adapters share
[PostgreSQL commands](../../Shared/ConduitLLM.Persistence.Npgsql/Batches/)
for work that must serialize across processes.

- **Admission** commits the job, manifest and first due time together.
  Workers claim due rows with `FOR UPDATE SKIP LOCKED`. Every claim gets a
  new token and a deadline. A stale owner cannot commit progress.
- **Submission** belongs to the worker that commits the transition from
  `Ready` to `Submitting`. A replacement must recover the upstream identity
  or suspend the job for reconciliation. Repeating dispatch could cause
  a second charge.
- **Results and settlement** keep the original owner, billing group, route
  and prices. A digest detects changed results on replay. The transaction
  that writes a request log also attaches it to the item. Settlement checks
  outcomes, log counts and totals before releasing the hold.
- **File cleanup** records a tombstone before deleting the private object.
  Expiry prevents client downloads while an active job can still read its
  attached files. Preserve unresolved jobs and their evidence.

See the [shared batch tests](../../Tests/ConduitLLM.PersistenceAotTests/BatchStoreContract.cs)
and [billing recovery](../api-guides/batch-billing.md#operator-recovery).

## Decision history

[ADR 0006](https://github.com/nickna/Conduit/blob/6ca3387d949b1f0c4f9233ff5f77819f65d54b3a/docs/decisions/0006-native-aot-persistence.md)
explains why the production hosts retained EF Core on JIT.
[ADR 0009](https://github.com/nickna/Conduit/blob/6ca3387d949b1f0c4f9233ff5f77819f65d54b3a/docs/decisions/0009-staged-native-persistence-refactor.md)
records the decision to introduce typed adapters one operation at a time.
