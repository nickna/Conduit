# Schema changes and readiness

Start with the [EF tools](../../../scripts/migrations/README.md) to change
[ConduitDbContext](ConfigurationDbContext.cs). Add a forward migration
compatible with the previous release and set [`ConduitSchemaVersion.Current`](SchemaVersionProbe.cs)
to its full ID. Avoid `EnsureCreated` because it bypasses EF history.
[Validate the inventory](../../../scripts/migrations/README.md#validate-migrations)
and test both release and rollback images against the migrated database.

## What the migrator locks

1. The [release runner](../../../tools/ConduitLLM.Migrator/MigrationRunner.cs)
   resolves `DATABASE_URL` through the [design-time factory](ConfigurationDbContextFactory.cs).
   It holds the session lock identified by [`ReleaseMigrationLock.Id`](ReleaseMigrationStartupProbe.cs)
   across EF migration, seeding and Wolverine storage provisioning.
2. [SimpleMigrationService](SimpleMigrationService.cs) takes a separate advisory
   lock on a dedicated connection. It checks pending migrations **after**
   acquiring the lock. EF runs on that same connection without a retry
   strategy, since a new session would lose the lock.
3. Before releasing the EF lock, the service tries to seed a default media
   retention policy only if no policies exist. This also runs when there
   are no pending migrations. A seed error is logged and provisioning can
   continue. Check the policy separately if it is missing.

`CONDUIT_MIGRATION_LOCK_TIMEOUT_SECONDS` limits how long the migrator waits
for each lock. It does not limit work after acquisition.

The [Configuration project](../ConduitLLM.Configuration.csproj) excludes
`SimpleMigrationService.cs`. The [migrator project](../../../tools/ConduitLLM.Migrator/ConduitLLM.Migrator.csproj)
compiles it. See the [release tests](../../../Tests/ConduitLLM.Tests/Configuration/Data/ReleaseMigrationCommandTests.cs)
for fresh databases, upgrades and retries.

## What the APIs check

In the default [`Wait` mode](MigrationStartupOptions.cs), both hosts read the
latest ID in `__EFMigrationsHistory`. Missing history, an older ID or a newer
ID all fail the exact version check.

| Stage | Behavior |
| --- | --- |
| [Startup polling](MigrationWaitService.cs) | Records the first match. `CONDUIT_MIGRATION_WAIT_TIMEOUT_SECONDS` limits the wait before host shutdown. Zero waits indefinitely. |
| [Wolverine startup](../../ConduitLLM.Messaging.Wolverine/WolverineStartupExtensions.cs) | With PostgreSQL transport, the [release probe](ReleaseMigrationStartupProbe.cs) must obtain a shared transaction lock and read a matching ID on the same connection. With automatic provisioning off, startup also checks [message storage](WolverineStorageStartupProbe.cs). |
| [`GET /health/ready`](../HealthChecks/PendingMigrationsReadinessCheck.cs) | Checks the live schema on every request. An upgrade can take a running replica out of rotation. |

For a stalled deployment, distinguish [lock contention](../../../Tests/ConduitLLM.Tests/Configuration/Data/ReleaseMigrationStartupProbeTests.cs)
from a [schema mismatch](../../../Tests/ConduitLLM.Tests/Configuration/Data/PendingMigrationsReadinessCheckTests.cs).
Follow [migration recovery](../../../docs/operations/deployment/migration-deployment-strategy.md#troubleshooting-and-retries).
`Skip` bypasses checks and `Apply` is invalid.
