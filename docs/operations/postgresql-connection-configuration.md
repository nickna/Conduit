# PostgreSQL connection configuration

Set `DATABASE_URL` on Gateway, Admin and the [release migrator](deployment/migration-deployment-strategy.md).
Check that all three target the same database on a [supported PostgreSQL version](dotnet11-database-compatibility.md).
The [connection manager](../../Shared/ConduitLLM.Persistence.Composition/Data/ConnectionStringManager.cs)
requires a host, database and username. Provide a password unless another
authentication mechanism is configured.

Use a PostgreSQL URI (`postgres://` or `postgresql://`) or an Npgsql
connection string. These examples use the same illustrative credentials.

```text
postgresql://app:p%40ss%3Bword@[::1]:5432/conduit%20test?SSL%20Mode=Require&Maximum%20Pool%20Size=80
Host=::1;Port=5432;Database=conduit test;Username=app;Password="p@ss;word";SSL Mode=Require;Maximum Pool Size=80
```

## Troubleshoot an invalid connection string

- URI ports default to 5432. Enclose IPv6 addresses in brackets. Percent-encode
  reserved characters in each URI field. The [shared parser](../../Shared/ConduitLLM.Configuration/Utilities/PostgresConnectionStringParser.cs)
  decodes each value once and treats `+` literally. Use `%20` for spaces.
- Supply query options as `key=value`. The last value wins, including aliases
  and overrides of host, username or database. Standalone loopback probes
  restrict endpoint overrides to keep traffic on their proxy.
- Check for fragments, incomplete percent escapes, unknown options and invalid
  types. Remove `Multiplexing` and `Write Coalescing Buffer Threshold Bytes` when
  upgrading to Npgsql 11, even if multiplexing was disabled.
- Check the effective pool sizes below. Diagnostics mask `Password` and
  `SSL Password` and omit the original input on parsing errors. Keep the
  connection string out of logs and issue reports.

## Pool ownership

Each API host [owns one application data source](../../Shared/ConduitLLM.Persistence.Composition/PostgresServiceCollectionExtensions.cs)
for EF contexts, typed stores, schema checks and warmup. Admin also uses that
pool for the raw `database_health` check. A saturated application pool can
therefore affect health checks even when PostgreSQL itself is reachable.

| Process | Profile | Default minimum | Default maximum |
| --- | --- | --- | --- |
| [Gateway](../../Services/ConduitLLM.Gateway/Extensions/DatabaseServicesExtensions.cs) | `CoreAPI` | 10 | 150 |
| [Admin](../../Services/ConduitLLM.Admin/Extensions/CoreExtensions.cs) | `AdminAPI` | 5 | 75 |

Explicit settings override the corresponding [defaults](../../Shared/ConduitLLM.Core/Data/Constants/DatabaseConstants.cs).
When lowering the maximum below the profile minimum, lower the minimum too.
The migrator and EF design tools use Npgsql defaults for omitted options.

Multiply each pool maximum by the number of replicas, including overlap
during a rollout. For example, two default Gateway replicas and one Admin
can use 375 application connections. Allow additional capacity for
[distributed locks](distributed-locks.md), messaging, migrations and
administrative sessions.

Callers dispose each borrowed connection. Disposing an EF context or a
[factory](../../Shared/ConduitLLM.Persistence.Composition/Data/DatabaseConnectionFactory.cs)
connection returns the lease. The host disposes the data source at shutdown.

## Persistence test fixtures

Use the [parser tests](../../Tests/ConduitLLM.Tests/Core/Data/PostgresConnectionStringParserTests.cs)
for valid and invalid examples. Dispose each fixture-owned data source
after its consumers finish, even if two sources use the same connection
string. Never clear unrelated pools.
The [async-task parity tests](../../Tests/ConduitLLM.IntegrationTests/Tests/AsyncTaskRuntimePersistenceParityTests.cs)
verify that owned backend sessions and schemas disappear while an unrelated
pooled connection remains usable.
