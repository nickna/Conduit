# EF Core migration tools

Use these scripts to create and validate migrations for PostgreSQL.
To **apply** a migration, follow the [standalone migrator procedure](../../docs/operations/deployment/migration-deployment-strategy.md#run-the-migrator).
The migrator also seeds defaults and provisions Wolverine storage. Both APIs
check the exact schema version for readiness. Never edit migration history
to make a host ready.

For a database still on the July 23, 2025 InitialCreate schema, first rehearse
the [offline legacy conversion](legacy-july/README.md) on an isolated copy.
The current baseline cannot be applied directly over those tables.

If an upgrade stops with PostgreSQL error `23514`, check the migration name.
See [mapping aliases](#check-model-mapping-aliases-before-upgrading) or
[function relationships](../../docs/operations/function-inverse-relationship-migration.md)
before retrying.

## Prepare the EF tools

Open a dedicated PowerShell 7 session at the repository root with the
[.NET SDK](../../global.json) and [local EF tool](../../.config/dotnet-tools.json).
Set `DATABASE_URL` in that session to a URI or Npgsql connection string for a
disposable PostgreSQL instance. The [design-time factory](../../Shared/ConduitLLM.Configuration/Data/ConfigurationDbContextFactory.cs)
reads it even for offline operations. Leave `CONDUIT_EF_COMPILED_MODEL` unset
because that flag omits query filters.

```powershell
dotnet tool restore
dotnet ef --version
$env:ConduitEfTooling = 'true'
```

[Configuration](../../Shared/ConduitLLM.Configuration/ConduitLLM.Configuration.csproj)
includes EF design packages only with `ConduitEfTooling=true`. To check
existing migrations, go straight to [validation](#validate-migrations).
Close this session before returning to normal service builds.

## Add a migration

Keep the previous release compatible. Add new structures first and defer
drops and renames until deployed code no longer needs them. Replace
`MigrationName` with a descriptive name in this example.

```powershell
Push-Location Shared/ConduitLLM.Configuration
try {
    ../../scripts/migrations/ef-wrapper.ps1 -Command @('migrations', 'add', 'MigrationName')
} finally {
    Pop-Location
}
```

The [wrapper](ef-wrapper.ps1) requires that project directory. Pass each EF
argument separately in `-Command`, including `'-o'` and its output path.
Keep secrets out of arguments because the wrapper prints the command. It
skips the TCP probe for `migrations script` and `--no-connect`. A failed
probe warns and still lets EF run.

1. Review the [migration, designer and snapshot](../../Shared/ConduitLLM.Configuration/Migrations/).
   End each raw SQL statement in `migrationBuilder.Sql` with a semicolon so
   EF can wrap it in an idempotent conditional block.
2. Set [`ConduitSchemaVersion.Current`](../../Shared/ConduitLLM.Configuration/Data/SchemaVersionProbe.cs)
   to the full new migration ID. Update the [expected history](../ci/managed-qualification/schema.json)
   and choose a [rehearsal fallback](../ci/managed-qualification/README.md)
   that expects the same final migration as the candidate.
3. If the EF model changes, [regenerate the compiled model](../../docs/operations/native-publish-evidence.md#compiled-model)
   in a separate session. Return to the migration session for validation.

## Validate migrations

Build the current sources first. Omit `-GenerateScript` if you only need
the inventory and pending-model checks.

```powershell
dotnet build Shared/ConduitLLM.Configuration
./scripts/migrations/validate-migrations.ps1 -CheckPending -GenerateScript
```

The [validator](validate-migrations.ps1) uses `--no-build` and writes to
`artifacts/migrations/`. Check each command's exit code before using its output.
The [active sources and designers](MigrationInventory.ps1) must match EF's
inventory. A model snapshot is required. See [archived drafts](../../Shared/ConduitLLM.Configuration/Migrations/Archive/README.md)
for historical discrepancies.

| Check | What to inspect |
| --- | --- |
| Inventory | `inventory.log` records `dotnet ef migrations list --no-build --no-connect`. Failed, empty, timed-out or duplicate results stop validation. The verified IDs go in `migration-ids.txt`. |
| Pending model changes | Every run checks for changes and writes `pending-model.log`. Use `-CheckPending` to fail on differences, tool errors or timeouts. Without it, a failed probe can produce only a warning. |
| SQL for review | `-GenerateScript` writes `migration-script-<timestamp>.sql` without `--idempotent`. Discard any partial file if EF fails. |

`-InventoryTimeoutSeconds` and `-PendingTimeoutSeconds` each default to
30 seconds and accept 1–600 seconds. If the inventory fails, check that the
build included EF design packages before increasing the timeout.

The [migration workflow](../../.github/workflows/migration-validation.yml)
generates the `conduit-migrations-idempotent` artifact separately with
`--idempotent`. CI applies that SQL twice to the same initially empty
PostgreSQL 16 database with `psql -X -v ON_ERROR_STOP=1`. In
`migration-validation-evidence`, compare `applied-1.txt` and `applied-2.txt`
to `migration-ids.txt`. Both histories must match the full ordered inventory.

## Regression checks

Run the [schema constant check](../../Tests/ConduitLLM.Tests/Architecture/AotDependencyBoundaryTests.cs)
and [release tests](../../Tests/ConduitLLM.Tests/Configuration/Data/ReleaseMigrationCommandTests.cs).
Use a disposable `DATABASE_URL` with access to `postgres` and permission to
create and drop databases. Missing configuration can skip local tests.
The [schema probe](../../Tests/ConduitLLM.IntegrationTests/Tests/SchemaVersionProbeTests.cs)
uses a [separate fixture](../../Tests/ConduitLLM.IntegrationTests/Infrastructure/PostgresLockTestContainerFixture.cs)
that starts PostgreSQL and Redis in Docker unless supplied through
`CONDUIT_LOCK_TEST_POSTGRES` and `CONDUIT_LOCK_TEST_REDIS`.

```powershell
./scripts/test/test-dotnet.ps1 -Filter 'FullyQualifiedName~CompiledSchemaVersionMatchesLatestMigration'
./scripts/test/test-dotnet.ps1 -Filter 'Component=ReleaseMigration'
./scripts/test/test-dotnet.ps1 -Integration -Filter 'FullyQualifiedName~SchemaVersionProbeTests'
```

For changes to these scripts, run the same offline checks as CI. They need
PowerShell 7 and loopback networking. The inherited-pipe check runs on Linux.

```powershell
./scripts/migrations/test-bounded-command.ps1
./scripts/migrations/test-migration-inventory.ps1
./scripts/migrations/test-ef-wrapper.ps1
```

## Check model mapping aliases before upgrading

[`20261221013457_EnforceMappingAliasUniqueness`](../../Shared/ConduitLLM.Configuration/Migrations/20261221013457_EnforceMappingAliasUniqueness.cs)
reserves each alias once per provider, including disabled mappings.
PostgreSQL must support `und-x-icu`. The index compares the ICU root
uppercase form byte for byte, so `Straße` and `STRASSE` share a key.
The original spelling and whitespace remain in `ModelAlias`. Bulk requests
still trim input before saving. Gateway considers providers sharing a key
together. They must all serve the same canonical model.

Follow the [recovery requirements](../../docs/operations/deployment/migration-deployment-strategy.md#mapping-alias-upgrade)
and pause mapping and identifier edits through cutover. Run all three
read-only checks on the target database.

### Find conflicts that block migration

```sql
SELECT array_agg(m."Id" ORDER BY m."Id") AS mapping_ids,
       array_agg(m."ModelAlias" ORDER BY m."Id") AS spellings,
       array_agg(m."ProviderId" ORDER BY m."Id") AS provider_ids,
       array_agg(a."ModelId" ORDER BY m."Id") AS model_ids
FROM "ModelProviderMappings" m
JOIN "ModelIdentifiers" a ON a."Id" = m."ModelProviderTypeAssociationId"
GROUP BY upper(m."ModelAlias" COLLATE "und-x-icu") COLLATE "C"
HAVING count(*) > count(DISTINCT m."ProviderId") OR count(DISTINCT a."ModelId") > 1;
```

Consolidate duplicates or assign distinct keys. If the models differ, give
them separate aliases and update clients and routing policies. Disabling
a mapping leaves its key reserved. The migration repeats the check with an
exclusive lock on mappings and a share lock on model identifiers. It reports
the first conflicting group of IDs and preserves the rows on failure. Allow
time for PostgreSQL to rewrite the table when it adds the stored key.

### Review destinations across providers

A spelling may reach a different provider even if the model stays the same.
Check all multi-provider keys with different spellings. The last column flags
keys that merge formerly distinct lowercase routes.

```sql
SELECT upper(m."ModelAlias" COLLATE "und-x-icu") COLLATE "C" AS alias_key,
       array_agg(m."Id" ORDER BY m."Id") AS mapping_ids,
       array_agg(m."ModelAlias" ORDER BY m."Id") AS spellings,
       array_agg(m."ProviderId" ORDER BY m."Id") AS provider_ids,
       count(DISTINCT lower(m."ModelAlias") COLLATE "C") > 1 AS merges_lowercase_routes
FROM "ModelProviderMappings" m
GROUP BY upper(m."ModelAlias" COLLATE "und-x-icu") COLLATE "C"
HAVING count(DISTINCT m."ProviderId") > 1
   AND count(DISTINCT m."ModelAlias" COLLATE "C") > 1;
```

Confirm that each provider can receive requests for every listed spelling.
Review priorities and failover policies. Assign distinct keys and update
clients where destinations must stay separate.

### Compare client spellings

Include spellings absent from the mapping table. For example, `K` (Kelvin sign)
can lose a route to `K` even with a single mapping. Replace the sample rows
with distinct client spellings and their .NET `ToLowerInvariant()` values.
Use the target database's existing locale.

```sql
WITH requests(spelling, invariant_lower) AS (
    VALUES ('K', 'k'), ('K', 'k'), ('STRASSE', 'strasse')
), matches AS (
    SELECT r.spelling, m."Id", m."ModelAlias", m."ProviderId", m."IsEnabled",
           (m."ModelAlias" = r.spelling OR lower(m."ModelAlias") = r.invariant_lower) AS old_ef,
           lower(m."ModelAlias") = lower(r.spelling) AS old_npgsql,
           upper(m."ModelAlias" COLLATE "und-x-icu") COLLATE "C" =
               upper(r.spelling COLLATE "und-x-icu") COLLATE "C" AS new_match
    FROM requests r CROSS JOIN "ModelProviderMappings" m
)
SELECT * FROM matches
WHERE old_ef <> new_match OR old_npgsql <> new_match;
```

Review each added or lost candidate against the reader in use. For a lost
route, move clients to a supported spelling or add a distinct replacement
alias for the intended model and provider. Verify direct and chat selection
on both candidate and recovery images. Repeat all checks after repairs.
Proceed only when the first query returns no rows, every required route
works and every changed destination is approved.
