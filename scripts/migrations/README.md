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
it wrote a partial file. The required CI workflow also generates an idempotent
deployment script artifact.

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
