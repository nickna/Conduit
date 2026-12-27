# Deploy database migrations

**Even a beta tag can take running APIs out of service.**
The [production job](../../../.github/workflows/release.yml) requires a signed
[operator receipt](operator-migration.md) for the standalone migrator from
the verified Admin image before publishing the three managed images.
Each API in `Wait` mode checks for its exact schema at startup and
on every readiness probe. Reverting image tags leaves the database upgraded.

## Before tagging

1. Verify the private migration target and identify every service sharing it.
   Only the authorized operator needs private database connectivity. Configure
   the temporary public grant in the production environment. Compare the
   ordered history on the primary
   with the candidate's [migration inventory](../../../scripts/ci/managed-qualification/schema.json)
   (`previous` followed by `upgrade`). Investigate gaps and unknown entries.
   If the history table is missing, stop and confirm this is a fresh install.

   ```sql
   SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" COLLATE "C";
   ```

2. Review the pending changes in the `conduit-migrations-idempotent` artifact
   from the candidate's [migration CI](../../../.github/workflows/migration-validation.yml).
   CI applies the SQL twice to an isolated database and compares the history
   with EF's inventory after each pass. The SQL covers EF migrations only.
   The [migrator](../../../tools/ConduitLLM.Migrator/MigrationRunner.cs) also
   seeds defaults and provisions Wolverine storage for both hosts.
3. Rehearse on a restored copy. Check [mapping aliases](#mapping-alias-upgrade)
   and [function relationships](../function-inverse-relationship-migration.md)
   if those migrations are pending. Follow the [managed rollout procedure](../dotnet11-managed-qualification.md#managed-rollout-and-rollback-procedure)
   to verify backups, qualify a recovery set against the upgraded schema
   and drain traffic **before** starting the release.

## Release sequence

1. Follow the [release procedure](../../Versioning.md#prepare-a-release).
   After registry preflight, the authorized operator runs the tested Admin digest
   once for the database, even when publishing for multiple architectures.
   Avoid starting a second migrator alongside the release job.
2. Check the migrator's exit code and logs before signing the receipt. It requires
   exit code `0`. [Seeding errors](../../../Shared/ConduitLLM.Configuration/Data/SimpleMigrationService.cs)
   can still produce `0`. Stop on `Error seeding default data` and resolve it
   before signing or promoting.
3. Verify migration history and deploy the three digests from `image-set.json`.
   Check `/health/ready` on Admin and Gateway. If promotion stopped, keep
   traffic drained and follow [release recovery](../ci-validation.md#release-recovery).
4. On a fresh install, [import the catalog](../../api-guides/model-catalog.md)
   or configure models and prices before enabling billable routes.
   Before [scheduled cleanup](media-cleanup-configuration.md#enable-scheduled-deletion-safely),
   verify a default policy with `GET /v1/admin/media-retention-policies`.
   If missing, create or select an appropriate policy, use
   `POST /v1/admin/media-retention-policies/{id}/set-default` and check again.
   This covers groups without an assigned policy or override.

## Mapping alias upgrade

For `20261221013457_EnforceMappingAliasUniqueness`, pause mapping and
identifier edits through cutover. Complete the [alias and destination checks](../../../scripts/migrations/README.md#check-model-mapping-aliases-before-upgrading).
Disabling a mapping still reserves its alias. Even when the canonical model
stays the same, a request may reach a different provider after the upgrade.

On the upgraded copy, start recovery Admin and Gateway in `Wait` mode and
check readiness. Test direct and chat routing for the approved client
spellings with fixture providers. Check the matching WebAdmin. Retain the
results and all three digests independently of channel tags.
The [CI rehearsal fallback](../../../scripts/ci/managed-qualification/README.md)
uses older alias behavior. Qualify a separate production recovery set.

## Run the migrator

[Compose](../../../docker-compose.yml) runs the one-shot service automatically
on `docker compose up -d`. To run only the migration and its dependencies,
first confirm the Compose project and target database.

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

## Troubleshooting and retries

- **Another migrator holds the lock.** A PostgreSQL advisory lock covers EF,
  seeding and message storage. After acquiring it, the next job checks the
  history again. [Lock timeout](../../../Shared/ConduitLLM.Configuration/Data/MigrationStartupOptions.cs)
  `CONDUIT_MIGRATION_LOCK_TIMEOUT_SECONDS` defaults to 300 seconds. The
  private release operator sets 600. Zero waits indefinitely for the lock.
- **The migrator failed.** Check applied migrations and logs before retrying
  the same candidate. For `23514` from `PairFunctionInverseRelationships`,
  follow [function relationship recovery](../function-inverse-relationship-migration.md).
  Never edit migration history to make a host ready.
- **Readiness returns 503.** Compare the [applied and expected versions](../../../Shared/ConduitLLM.Configuration/HealthChecks/PendingMigrationsReadinessCheck.cs)
  and verify that both APIs and the migrator use the intended database and
  release. Keep `CONDUIT_MIGRATION_MODE=Wait` and
  `ConduitLLM__Messaging__Wolverine__AutoProvision=false` on the APIs.
  `CONDUIT_MIGRATION_WAIT_TIMEOUT_SECONDS` limits startup polling before
  shutdown. Zero waits indefinitely. Do not use `Skip` to bypass a failed
  migration.
