# Database migration deployment strategy

Conduit uses one explicit release step to own all schema changes. Gateway and
Admin processes do not call `Database.Migrate`, `EnsureCreated`, or Wolverine
auto-provisioning during normal startup.

## Release sequence

1. Build the Admin, Gateway, and WebAdmin candidate images.
2. Run the standalone migrator bundled in the candidate Admin image.
3. Only after exit code `0`, roll out Gateway and Admin (and promote any floating
   image tags).

For a managed amd64/ARM64 release, qualify both native architectures before this
sequence reaches production. The immutable service indexes must contain the
tested architecture-specific children; run migration once using the candidate
Admin image on the release runner's native platform. Do not run a separate schema
migration merely because the index contains a second architecture. See
[CI and release validation](../ci-validation.md) for image identity and candidate
gates. NativeAOT images remain separate x64 canaries.

The migrator applies EF Core migrations and provisions Wolverine's PostgreSQL
schemas. It runs without downloading a catalog or changing existing model prices.
On a fresh installation, [import models and pricing](../../api-guides/model-catalog.md)
through WebAdmin or configure them manually before enabling billable routes.
A non-zero exit code must stop the rollout. Existing services remain available
because they have not been updated yet.

The catalog migration adds an empty `ModelCostCatalogSources` table. Existing
prices remain locally owned. Both API hosts require the exact migration version,
so use a fallback image that recognizes this schema if a rollback is needed.

The tag-triggered GitHub Actions release workflow implements this sequence.
Configure the `production` GitHub Environment with a
`CONDUIT_RELEASE_DATABASE_URL` secret that is reachable from its runner. Candidate
images are pushed under a `-candidate` suffix; version and `latest`/`beta` tags
are not changed until the migration succeeds.

## Commands

For the repository's Compose deployment, one command performs the migration:

```bash
docker compose run --rm migrate
```

`docker compose up -d` also runs the same one-shot service automatically and
starts both APIs only after it succeeds.

For another container platform, run the release's standalone migrator as a Job or
release hook:

```bash
docker run --rm \
  --entrypoint dotnet \
  -e DATABASE_URL \
  -e CONDUIT_MIGRATION_LOCK_TIMEOUT_SECONDS=600 \
  ghcr.io/nickna/conduit-admin:<version> /app/migrator/ConduitLLM.Migrator.dll
```

For a source checkout:

```bash
dotnet run --project tools/ConduitLLM.Migrator
```

Source builds use the .NET 11 SDK selected by `global.json`. EF Core, Npgsql,
and `dotnet-ef` use version 11. Run the packaged standalone migrator directly
with its .NET 11 runtime. See
[EF migration tools](../../../scripts/migrations/README.md) for developer setup.

Both normal services should use `CONDUIT_MIGRATION_MODE=Wait` (the default) and
`ConduitLLM__Messaging__Wolverine__AutoProvision=false` (also the default).
`Wait` performs a read-only schema-version probe and returns `503` from
`/health/ready` until the schema is current. The readiness message tells the
operator to run the explicit migrator. `Skip` disables this guard for tests or a
deliberate break-glass operation. The removed `Apply` value fails startup with an
actionable error instead of silently mutating the database.

## Retries and concurrency

The command is idempotent. It checks EF's migration history on every run, so a
retry after success is a no-op apart from idempotent seed/provisioning work.

EF migration and seed work is serialized by the session-scoped PostgreSQL
advisory lock `7891011`. A second invocation waits, then rechecks the migration
history after the winner finishes. Wolverine resource setup is idempotent, so
concurrent invocations are harmless. Set
`CONDUIT_MIGRATION_LOCK_TIMEOUT_SECONDS` to bound how long a contender waits;
`0` waits indefinitely.

If the migrator fails, inspect its logs, correct the database or network problem,
and rerun the same command. Do not start a rollout with
`CONDUIT_MIGRATION_MODE=Skip` to bypass a failed release migration.

## Validation

The migration validation workflow runs the release command against:

- an empty database;
- a database at the previous migration;
- an already-current database (safe retry);
- two concurrent invocations; and
- an unreachable database (non-zero release gate).

It also checks for pending model changes and uploads an idempotent SQL script for
DBA review or manual recovery.
