# Rehearse the July 2025 Conduit database conversion

Use this one-time, offline conversion on an isolated copy of a PostgreSQL 16 database with only
`20250723043111_InitialCreate` in its EF history. Current EF history starts at a different
baseline. Applying the September baseline directly to July tables fails on existing relations.
Keep this operation separate from automatic migrations, release tags and application startup.

## Scope

The conversion preserves the old schema as `legacy` and uses the [standalone migrator](../../../docs/operations/deployment/migration-deployment-strategy.md)
to create the new `public` and Wolverine schemas. It requires the 62-migration inventory through
`20261224000000_AddFundingAndPostingExport`. Requalify the inventory, seeds, adapter codes and
trigger checks before changing the release. Use only an empty target restored from a trusted
backup. This procedure is for small databases. It takes exclusive locks and hashes every row.

| Legacy records | Staged result |
| --- | --- |
| Provider credentials | Preserve IDs, payloads and endpoints for supported adapters. Disable providers and credentials. Keep unsupported adapters in the archive. A route using one stops the conversion. |
| Provider health | Retain the old configurations and history in the restricted archive. Reconfigure monitoring separately. |
| Model mappings | Preserve aliases, provider associations and capability flags. Create disabled identifiers and inactive models under an unverified catalog entry. Treat inferred chat and context limits as provisional. No prices are created. |
| Virtual keys | Preserve key IDs, hashes, restrictions and metadata. Disable keys. Create one isolated empty group per key without an external ID. Reject spend, budget limits or usage history. No wallet assignments or financial entries are created. |
| Global settings | Preserve values and assign new IDs above the migrator defaults. Abort on collisions. |
| Other tables | Require empty tables except EF history. Stop for additional populated tables, including security or routing policies. |

## Isolated test

Use PowerShell 7, a local Docker engine, the repository .NET SDK and the PostgreSQL 16.16
image. From the repository root run

```powershell
dotnet build tools/ConduitLLM.Migrator/ConduitLLM.Migrator.csproj -c Release
./scripts/migrations/legacy-july/tests/rehearse.ps1
```

The test creates a disposable PostgreSQL instance, runs a synthetic July fixture, checks
preflight failures, forces a late failure, imports, reruns the migrator, tests rollback
refusal after both target and archive changes, and restores the original schema.

## Rehearse a restored copy

1. Keep an independent, tested backup. Compare schema, table counts, sorted row digests and
   sequence positions with a read-only source snapshot. Include roles and privileges in a
   separate security review. The scripts require a standard `pg_database_owner` public schema
   with public usage only. Do not relax production grants to satisfy this requirement.
2. Isolate the copy from application traffic, pools, workers and scheduled jobs. Keep that
   external fence in place across commands. The advisory lock, session checks and table locks
   cover one transaction at a time. Restrict access to the database owner. A database owner
   can read both schemas despite the public privilege revocation. Never attach live Redis,
   billing services, model providers or shared message consumers to the rehearsal.
3. Use a fresh operator session. Set the PostgreSQL client connection (`PGHOST`, `PGPORT`,
   `PGUSER`, `PGDATABASE` and a private credential source) and the migrator's `DATABASE_URL`
   to the **same isolated copy**. Check both targets independently. Use a dedicated account,
   the normal public search path, and the release's PostgreSQL Wolverine configuration.
   Disable statement/parameter logging and keep full diagnostics private. Avoid shell tracing.
4. Run these commands in separate processes, checking the result after each. Supply the
   independently verified database name instead of deriving it from the connection. Do not
   run the included SQL modules individually.

```powershell
$copy = 'conduit_july_copy'
$dir = 'scripts/migrations/legacy-july'
psql -X -v ON_ERROR_STOP=1 -v "expected_database=$copy" -f "$dir/stage.sql"
if ($LASTEXITCODE) { throw 'Staging stopped' }
dotnet tools/ConduitLLM.Migrator/bin/Release/net11.0/ConduitLLM.Migrator.dll
if ($LASTEXITCODE) { throw 'Migration stopped' }
psql -X -v ON_ERROR_STOP=1 -v "expected_database=$copy" -f "$dir/import.sql"
if ($LASTEXITCODE) { throw 'Import stopped' }
psql -X -v ON_ERROR_STOP=1 -v "expected_database=$copy" -f "$dir/verify.sql"
if ($LASTEXITCODE) { throw 'Verification stopped' }
```

Staging and import each commit once. The standalone migrator has its own transactions. A failed
import rolls back the entire import, including sequence restarts. Investigate the reason before
retrying. A second successful import is refused. Verification compares the initial archive and
post-import checkpoints, validates constraints, indexes, sequence positions and disabled access,
and returns only aggregate counts. Independently recheck the original data and rehearse rollback.

## Roll back before activation

While the external fence is still intact, confirm that no clients have been admitted, no work
has been accepted and no external effects have occurred. The following operation accepts the
staged or imported checkpoint. It retains the replacement schemas under `retired_*` and restores
the original `public` name and usage grant. It does not drop the converted tables.

```powershell
psql -X -v ON_ERROR_STOP=1 -v "expected_database=$copy" -v before_activation=yes -f "$dir/rollback.sql"
if ($LASTEXITCODE) { throw 'Preserve this copy for investigation' }
```

Check the original EF history, grants, data fingerprints, sequences, enabled state and routing
references again. The checkpoint and retired schemas remain restricted. Use a new isolated
restore for another rehearsal. If the checkpoint fails, preserve both versions and investigate.
Do not edit the checkpoint, fake EF history or rewind a database after accepting writes.
After activation, pause admission and reconcile any writes with a compatible release.

## Approval gates before a separate cutover

- Confirm each provider and credential. Re-protect imported credentials through Admin using
  the shared deployment key ring, or rotate them. Decide the disposition of archived adapters.
- Verify the catalog, tokenizer, limits, capabilities, route priorities and explicit prices.
  Test routing with isolated fixtures. Re-establish provider health monitoring.
- Verify key ownership and intended access independently. Review budget policy and reconcile
  opening evidence before any group assignment or funding. A spending ceiling is not a balance.
- Qualify the new and recovery images, role grants, cache isolation, funding enforcement and
  reconciliation monitor. Direct SQL does not publish cache invalidations. Use isolated Redis
  state and drain pending work. Do not automatically enable any imported record.
- Plan a new cutover against a fresh fenced snapshot. Keep the old database available until the
  switch is approved. Neither application deployments nor traffic activation are part of these scripts.
