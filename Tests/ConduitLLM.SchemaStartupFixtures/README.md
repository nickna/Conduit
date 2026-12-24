# Schema startup and function credential fixtures

This [managed helper](Program.cs) prepares disposable databases and encrypted
test credentials for the [native Gateway process checks](../ConduitLLM.GatewayNativeAotTests/README.md#run-the-published-hosts).
Use the focused xUnit tests below to check the helper without publishing the
hosts. Run commands from the repository root in PowerShell 7.

## Test database creation and upgrades

Set `CONDUIT_LOCK_TEST_POSTGRES` to an Npgsql connection string for a
**disposable PostgreSQL server** with permission to create and drop databases.
Leave `Search Path` unset or use `public` and omit session `Options`. The
real database cases skip if the connection string is missing.

```powershell
./scripts/test/test-dotnet.ps1 -Filter 'FullyQualifiedName~SchemaStartupDatabaseTests'
```

The [database tests](../ConduitLLM.Tests/Configuration/Data/SchemaStartupDatabaseTests.cs)
check schema state, migration and cleanup. The C# API also accepts an earlier
`targetMigration` with `previousSchema: true` to exercise the batch billing
backfill.

### How the published hosts recover

The [startup script](../../scripts/aot/schema-startup-native-parity.ps1)
passes `-ManagementConnectionString` to the helper as
`CONDUIT_NATIVE_STARTUP_MANAGEMENT_CONNECTION_STRING`. Point this Npgsql
setting and the hosts' `-DatabaseUrl` PostgreSQL URI at the same disposable
server. The script substitutes the generated database name in the URI.

| Helper arguments | Effect |
| --- | --- |
| `create missing` | Create an empty database from `template0`. |
| `create stale` | Apply migrations through the penultimate one. The latest migration must match `ConduitSchemaVersion.Current`. |
| `drop <generated-name>` | Check the generated name and ownership comment before forcing connections closed and dropping the database. Repeating cleanup after removal is safe. |

Both create commands emit one JSON object with `name`, `connectionString`,
`appliedVersion` and `expectedVersion`. **Capture stdout privately.** The
connection string contains credentials. Let the script manage this lifecycle.

1. Start Admin and two Gateways in `Wait` mode with Wolverine auto-provisioning
   disabled. Twice before migration, check for HTTP 200 at `/health/live` and
   503 at `/health/ready` on all three hosts.
2. Run the standalone migrator with the generated connection string. The same
   processes must return 200 for readiness without restarting.
3. Stop the owned hosts before dropping the database. Inspect private logs
   under `-LogRoot` if a step fails. [Database creation](SchemaStartupDatabase.cs)
   has a three-minute deadline and a separate 15-second cleanup budget.
   If creation had an uncertain outcome, check the generated name in private
   diagnostics and verify ownership before any cleanup.

## Test function credential protection

Use a disposable Redis instance via `CONDUIT_LOCK_TEST_REDIS`
(StackExchange.Redis format) or leave it unset to use Docker.

```powershell
./scripts/test/test-dotnet.ps1 -Integration -Filter 'Component=FunctionCredentials'
```

The [credential tests](../ConduitLLM.IntegrationTests/Tests/FunctionCredentialFixtureTests.cs)
store the key ring under a unique Redis key. They verify that a fresh provider
can decrypt the credential and that corruption, a different purpose or a
different application prevents decryption. Cleanup removes only the test key.

The [Gateway parity script](../../scripts/aot/gateway-native-parity.ps1)
runs `protect-function-key` in a separate process with
`CONDUIT_NATIVE_FUNCTION_PLAINTEXT_KEY` and
`CONDUIT_NATIVE_FUNCTION_REDIS_CONNECTION_STRING`. This command needs no
database. The [helper](FunctionCredentialFixture.cs) uses the hosts' `Conduit`
application name and `Conduit-DataProtection-Keys` Redis key ring. It rejects
blank or already protected input and emits one `enc:v1:` ciphertext line.
Keep both the input and output out of logs.
