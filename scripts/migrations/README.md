# EF Core migration tools

Use the repository-pinned .NET and EF tools from PowerShell 7+. Normal service
builds exclude EF design tooling, so prepare the Configuration project first.

The [release migrator](../../docs/operations/deployment/migration-deployment-strategy.md)
owns schema changes. Run `docker compose run --rm migrate` to apply them locally.
For a disposable development stack, `./scripts/dev.ps1 -Clean` deletes the local
Compose volumes and starts over with the committed migrations. Never mark
migrations as applied by hand to work around a failed upgrade.

`global.json` selects the .NET 11 SDK for builds, and application projects target
`net11.0`. EF Core, the Npgsql provider and driver, and the EF health-check
adapter use 11.x versions pinned in
[`Directory.Packages.props`](../../Directory.Packages.props).
Restore the repository's `dotnet-ef` 11 tool from
[`.config/dotnet-tools.json`](../../.config/dotnet-tools.json).

```powershell
dotnet --version
dotnet --list-runtimes
dotnet tool restore
dotnet ef --version
$env:ConduitEfTooling = 'true'
dotnet build Shared/ConduitLLM.Configuration
$env:DATABASE_URL = 'postgresql://conduit:conduitpass@localhost:5432/conduitdb'
```

Remove `ConduitEfTooling` from the shell environment when finished.

When adding a migration, update `ConduitSchemaVersion.Current` in
`Shared/ConduitLLM.Configuration/Data/SchemaVersionProbe.cs` to its full migration
ID. The runtime schema probe and startup gate use this value. Verify
`CompiledSchemaVersionMatchesLatestMigration` and the `Component=ReleaseMigration`
tests against a disposable PostgreSQL database before committing.

The [function inverse relationship migration guide](../../docs/operations/function-inverse-relationship-migration.md)
describes the conflict checks and operator reconciliation required before removing
the legacy function shadow foreign keys.

## Check model mapping aliases before upgrading

`20261221013457_EnforceMappingAliasUniqueness` reserves each alias once per
provider, including disabled mappings. Admin and the index compare the Unicode
uppercase spelling under PostgreSQL's ICU root locale (`und-x-icu`) byte for
byte. For example, `Straße` and `STRASSE` share a key. The original spelling and
whitespace remain in `ModelAlias`. Bulk requests still trim input before saving.
The database must provide the `und-x-icu` collation. Gateway considers every
provider under the same key when routing a request. All mappings for a key
must therefore refer to the same canonical model, even across providers.

Follow the [production recovery requirements](../../docs/operations/deployment/migration-deployment-strategy.md#mapping-alias-upgrade)
before migration. Pause mapping and model identifier edits through cutover.
Run all three checks on the target database. First find conflicts that block
the migration.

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

Review each group. Consolidate duplicate provider entries or give them
distinct keys. If the models differ, assign distinct aliases and update
affected clients and routing policies before switching Gateway. Disabling
a mapping leaves its key reserved. The migration repeats this check while
holding an exclusive lock on mappings and a share lock on model identifiers. A conflict stops
the upgrade with the first group of mapping IDs and leaves all rows intact.
Retry after the query returns no rows. Allow time for PostgreSQL to rewrite
the table when it adds the stored generated key.

Next, review provider destinations. Even when the canonical model is the
same, a spelling that previously selected only one provider may start sending
requests to another provider. This query lists multi-provider keys with
different spellings, including disabled routes. The last column flags keys
that combine distinct lowercase routes under the old database comparison.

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

For each group, confirm that every listed provider is approved to receive
requests for every spelling. Review priorities and failover policies. If
the destinations must stay separate, assign distinct keys and update clients.

Finally, check the **spellings clients send**, including ones absent from
the mapping table. Lowercase and ICU uppercase comparisons can split as well
as combine routes. For example, a client spelling `K` (Kelvin sign) may
previously have reached `K` but lose that route even with a single mapping.
Replace the example rows below with the distinct spellings from client
configuration and request inventories, paired with each spelling's .NET
`ToLowerInvariant()` value. Use the target database's existing locale.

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
alias pointing to the intended model and provider. Verify direct and chat
selection for the client inventory on the candidate and recovery images.
Repeat all checks after repairs. Proceed only when the first query returns
no rows, every required route works and every changed destination is approved.

## Validate migrations

```powershell
./scripts/migrations/validate-migrations.ps1
./scripts/migrations/validate-migrations.ps1 -CheckPending
./scripts/migrations/validate-migrations.ps1 -CheckPending -GenerateScript
```

Every mode obtains the authoritative inventory from `dotnet ef migrations list
--no-build --no-connect`. A failed, empty, or timed-out inventory stops validation;
filesystem enumeration never substitutes additional migrations. Increase
`-InventoryTimeoutSeconds` (default 30, maximum 600) for a slow local machine.
The EF output is retained in `artifacts/migrations/inventory.log`.

Active migration sources must match that inventory and have designers. See the
[decisions on three unshipped drafts](../../Shared/ConduitLLM.Configuration/Migrations/Archive/README.md)
before reconciling databases where operators may have applied them independently.

`-CheckPending` also requires successful pending-model verification. Its timeout
can be configured with `-PendingTimeoutSeconds`, and diagnostics are saved to
`artifacts/migrations/pending-model.log`. Without `-CheckPending`, an unsuccessful
pending-model probe produces a warning. `-GenerateScript` writes a timestamped
SQL file under `artifacts/migrations/` and rejects a failed EF process, even if
it wrote a partial file.

Before publishing `conduit-migrations-idempotent`, the [migration workflow](../../.github/workflows/migration-validation.yml)
applies the full idempotent script twice to the same disposable PostgreSQL 16
database, starting empty. Each run uses `psql -X -v ON_ERROR_STOP=1` and must
produce exactly the migration IDs reported by EF. The `migration-validation-evidence`
artifact includes `migration-ids.txt` and the history from each completed pass
(`applied-1.txt` and `applied-2.txt`).

Terminate raw SQL statements in `migrationBuilder.Sql` with a semicolon. In an
idempotent script EF wraps them in a conditional block, so the last statement
must end before `END IF`.

## Use the EF wrapper

Run the wrapper from the Configuration project. EF options belong inside the
explicit `-Command` array so PowerShell does not bind options such as `-o` as its
own common parameters. Each array element is passed as one process argument,
including paths containing spaces.

```powershell
cd Shared/ConduitLLM.Configuration
../../scripts/migrations/ef-wrapper.ps1 -Command @('migrations', 'list', '--no-build', '--no-connect')
../../scripts/migrations/ef-wrapper.ps1 -Command @('migrations', 'script', '--no-build', '-o', 'output with spaces.sql')
../../scripts/migrations/ef-wrapper.ps1 -Command @('migrations', 'add', 'MigrationName')
```

The wrapper requires `DATABASE_URL`, validates the working directory and EF tool,
and reports connectivity and command errors. SQL generation and `--no-connect`
inventory skip the TCP probe. For other commands, a failed probe warns and
lets EF handle the requested operation.

## Regression checks

The migration-validation CI workflow runs these local checks. They require
PowerShell 7 and loopback networking. They run without EF tooling or a database.

```powershell
./scripts/migrations/test-bounded-command.ps1
./scripts/migrations/test-migration-inventory.ps1
./scripts/migrations/test-ef-wrapper.ps1
```
