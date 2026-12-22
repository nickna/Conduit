# Deploy database migrations

Run the [standalone migrator](../../../tools/ConduitLLM.Migrator/MigrationRunner.cs)
once per release against the target [PostgreSQL database](../postgresql-connection-configuration.md).
It applies EF Core migrations, attempts to seed default data and provisions Wolverine
storage for both APIs. Gateway and Admin only check the schema during startup.

## Release sequence

1. Build and [validate the candidate images](../ci-validation.md). Plan the
   rollout and fallback around the target schema. **Both APIs check for an
   exact schema version on every readiness probe.** Older instances may
   become unready when the schema advances.
2. Run the migrator from the tested Admin image. A multi-architecture release
   needs one run on the release runner's native platform.
3. Require exit code `0` before promoting tags or deploying either API.
   [Seeding failures](../../../Shared/ConduitLLM.Configuration/Data/SimpleMigrationService.cs)
   can still return `0`. Check each run's log for `Error seeding default data`.
4. Verify `/health/ready` on both hosts. Before [enabling scheduled cleanup](media-cleanup-configuration.md#enable-scheduled-deletion-safely),
   check `GET /v1/admin/media-retention-policies` for a default. If missing,
   create or select an appropriate policy and use
   `POST /v1/admin/media-retention-policies/{id}/set-default`. Verify the default
   again so age-based cleanup covers groups with no assigned policy or override.
5. On a fresh install,
   [import the catalog](../../api-guides/model-catalog.md) or configure
   models and prices manually before enabling billable routes.

The [release workflow](../../../.github/workflows/release.yml) uses the
`CONDUIT_RELEASE_DATABASE_URL` secret in the `production` GitHub environment.
The runner needs database access. The workflow runs the tested Admin digest
before promoting the verified image set.

## Mapping alias upgrade

Before authorizing a release that applies
`20261221013457_EnforceMappingAliasUniqueness`, finish the
[alias and destination checks](../../../scripts/migrations/README.md#check-model-mapping-aliases-before-upgrading).
Drain the old hosts and pause mapping and identifier edits through cutover.

**Do not start production migration until a complete recovery image set
is qualified and retained by digest.** On an isolated copy of the upgraded
database, start the recovery Admin and Gateway in Wait mode, check readiness,
and test direct and chat routing for the approved client spellings with
fixture providers. Check the matching WebAdmin against those hosts. Keep
the results and all three digests available independently of channel tags.
The [rehearsal pin](../../../scripts/ci/managed-qualification/README.md)
uses older alias behavior and cannot serve as this recovery set.

If promotion fails after migration, keep traffic drained. Restoring the old
tags leaves the database upgraded and the previous APIs fail readiness.
Deploy the qualified set together, verify readiness and routes again, and
follow [release recovery](../ci-validation.md#release-recovery) to reconcile
the registry and promotion ledger before resuming traffic.

## Run the migrator

[Compose](../../../docker-compose.yml) runs the one-shot service automatically
on `docker compose up -d`. This command runs the migration step separately.

```sh
docker compose run --rm migrate
```

For a different container platform, supply `DATABASE_URL` through the
environment and set `ADMIN_IMAGE` to the candidate image including its digest.

```sh
docker run --rm --entrypoint dotnet \
  -e DATABASE_URL \
  -e CONDUIT_MIGRATION_LOCK_TIMEOUT_SECONDS=600 \
  -e ConduitLLM__Messaging__Wolverine__AutoProvision=false \
  "$ADMIN_IMAGE" /app/migrator/ConduitLLM.Migrator.dll
```

From a source checkout with `DATABASE_URL` set, run
`dotnet run --project tools/ConduitLLM.Migrator`. For schema development, use
the [EF migration tools](../../../scripts/migrations/README.md).
[Migration CI](../../../.github/workflows/migration-validation.yml) validates
the model and publishes idempotent SQL for review.

## Troubleshooting and retries

- **Another migrator is running.** A PostgreSQL advisory lock serializes
  the entire job, including message storage setup. A waiting job checks
  migration history again after acquiring the lock.
  `CONDUIT_MIGRATION_LOCK_TIMEOUT_SECONDS` bounds the wait. Zero waits
  indefinitely.
- **The migrator failed.** Stop the rollout, inspect the logs and correct
  the cause before retrying the same command. For error `23514` during
  `PairFunctionInverseRelationships`, follow the
  [function relationship recovery procedure](../function-inverse-relationship-migration.md).
  Check the applied migration ID before rolling back. A tag rollback leaves
  database changes in place.
- **Readiness returns 503.** Keep `CONDUIT_MIGRATION_MODE=Wait` and
  `ConduitLLM__Messaging__Wolverine__AutoProvision=false` on the APIs.
  Compare the applied and expected versions reported by the
  [schema check](../../../Shared/ConduitLLM.Configuration/HealthChecks/PendingMigrationsReadinessCheck.cs).
  Check that the migrator and APIs use the same database and release.
  `CONDUIT_MIGRATION_WAIT_TIMEOUT_SECONDS` limits startup polling before
  shutdown (zero waits indefinitely). Do not use `Skip` to bypass a failed
  migration.
