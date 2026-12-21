# Database Migration Infrastructure

Release migration and runtime readiness handling for the single EF Core context
(`ConduitDbContext`, PostgreSQL only). Normal services are read-only with respect
to schema; behavior is governed by `CONDUIT_MIGRATION_MODE` — the full
deployment and rollback rules are in
[Deploy database migrations](../../../docs/operations/deployment/migration-deployment-strategy.md)
and [Persistence and schema ownership](../../../docs/architecture/persistence.md).

## Components

| File | Role |
|---|---|
| `MigrationStartupOptions.cs` | `CONDUIT_MIGRATION_MODE` (`Wait`/`Skip`) + timeout env parsing; rejects legacy `Apply` |
| `SimpleMigrationService.cs` | Applies migrations + seeds default data under a blocking session-scoped `pg_advisory_lock(7891011)` |
| [SchemaVersionProbe.cs](SchemaVersionProbe.cs) | Compares the latest migration with the expected `ConduitSchemaVersion.Current`. Update this value [when adding a migration](../../../scripts/migrations/README.md). |
| [MigrationWaitService.cs](MigrationWaitService.cs) | Polls the schema in `Wait` mode until it matches or the startup timeout expires. |
| [MigrationReadinessState.cs](MigrationReadinessState.cs) | Records completion of the initial wait. |
| [PendingMigrationsReadinessCheck.cs](../HealthChecks/PendingMigrationsReadinessCheck.cs) | Rechecks the live schema on every `/health/ready` request in `Wait` mode, even after startup. |
| `MigrationExtensions.cs` | Read-only readiness registration (`AddDatabaseMigration`) |
| [Standalone migrator](../../../tools/ConduitLLM.Migrator/MigrationRunner.cs) | Holds the release advisory lock across the EF migration step and Wolverine storage provisioning. |
| `ExecutionStrategyExtensions.cs` | `ExecuteInTransactionAsync` — explicit transactions compatible with `EnableRetryOnFailure` |
| `ConfigurationDbContextFactory.cs` | Design-time factory; also resolves `DATABASE_URL` for the standalone migrator |

## Design invariants

- **Migrations only.** Never use `EnsureCreated`. It bypasses `__EFMigrationsHistory`
  and historically corrupted production databases.
- **One session for lock + migration.** The advisory lock and `MigrateAsync` share a
  dedicated `NpgsqlConnection`; if the migrator dies, the lock dies with the
  connection. The migration context deliberately has no retrying execution strategy.
- **Losers block, then verify.** Contending instances block on `pg_advisory_lock`
  (waiter timeout `CONDUIT_MIGRATION_LOCK_TIMEOUT_SECONDS`), then re-check
  `GetPendingMigrationsAsync()` and find nothing to do.
- **Seeding runs under the lock** and is idempotent.
- **Web processes are schema-read-only.** Only `ConduitLLM.Migrator` constructs
  `SimpleMigrationService` or enables Wolverine resource provisioning.
