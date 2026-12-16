# PostgreSQL connection configuration

Use a [supported PostgreSQL version](dotnet11-database-compatibility.md).
Set `DATABASE_URL` for Gateway, Admin and the [release migrator](deployment/migration-deployment-strategy.md).
Each process needs a host, database and username. The password is optional when
another authentication mechanism is configured. Both PostgreSQL URIs
(`postgres://` or `postgresql://`) and Npgsql connection strings work. These
examples specify the same connection.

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

[Gateway](../../Services/ConduitLLM.Gateway/Extensions/DatabaseServicesExtensions.cs)
uses the `CoreAPI` profile (10–150 connections) and
[Admin](../../Services/ConduitLLM.Admin/Extensions/CoreExtensions.cs) uses
`AdminAPI` (5–75). Each explicitly supplied setting overrides the corresponding
[default](../../Shared/ConduitLLM.Core/Data/Constants/DatabaseConstants.cs).
When setting a maximum below the profile minimum, set the minimum too.
The migrator and EF design tools use Npgsql defaults for omitted options.
Budget capacity across all replicas, including separate
[distributed lock sessions](distributed-locks.md).

Callers dispose each borrowed connection. Disposing an EF context or a
[factory](../../Shared/ConduitLLM.Persistence.Composition/Data/DatabaseConnectionFactory.cs)
connection returns the lease. The host disposes the data source at shutdown.

## Persistence test fixtures

Dispose each fixture-owned data source after its consumers finish, even if
two sources use the same connection string. Never clear unrelated pools.
The [async-task parity tests](../../Tests/ConduitLLM.IntegrationTests/Tests/AsyncTaskRuntimePersistenceParityTests.cs)
verify that owned backend sessions and schemas disappear while an unrelated
pooled connection remains usable.
