# Test databases and Redis

## In-process tests

Use [RepositoryTestBase](TestInfrastructure/RepositoryTestBase.cs) or
[SqliteTestDatabase](TestInfrastructure/SqliteTestDatabase.cs) when SQLite
can exercise the behavior. The latter opens a private in-memory database
for the test and keeps it alive across independent EF contexts. Dispose the
contexts before disposing the database.

For HTTP tests, start with [AdminEndpointTestHost](Admin/Endpoints/AdminEndpointTestHost.cs)
or [GatewayEndpointTestHost](Gateway/Endpoints/GatewayEndpointTestHost.cs).
For the full Admin startup path, [MediaRequestDelegateHostFactory](Admin/Endpoints/MediaRequestDelegateHostTests.cs)
shows how to isolate configuration, replace dependencies and restore process
settings. Keep tests that mutate process settings in a nonparallel collection.

## PostgreSQL and Redis

Use disposable instances for PostgreSQL-specific SQL, migrations, concurrency
and distributed cache behavior. Some fixtures create and drop databases or
interrupt connections. Check your shell's environment before running them.

The [core CI job](../../.github/workflows/ci.yml) supplies the following
settings for real service tests. Use the equivalent values for your own
isolated instances.

| Setting | Use |
| --- | --- |
| `DATABASE_URL` | PostgreSQL connection for the application and [release migration tests](Configuration/Data/ReleaseMigrationCommandTests.cs). The migration fixture creates temporary databases. |
| `CONDUIT_CACHE_TEST_POSTGRES` | Npgsql connection string for [distributed cache tests](Core/Caching/DistributedDiscoveryCacheTests.cs). The role needs database creation rights. |
| `CONDUIT_LOCK_TEST_POSTGRES` | Npgsql connection string for [schema startup tests](Configuration/Data/SchemaStartupDatabaseTests.cs) and related fixtures. The role needs database creation rights. |
| `CONDUIT_CACHE_TEST_REDIS`, `TEST_REDIS_CONNECTION` | Redis endpoints for cache and other Redis tests. Use a StackExchange.Redis connection string such as `localhost:6379` for a disposable local instance. |

Missing settings can cause local cases to skip. Check the test output
before claiming coverage. For release migrations, also follow the
[EF setup](../../scripts/migrations/README.md) and the
[migration validation workflow](../../.github/workflows/migration-validation.yml).
The [integration project](../ConduitLLM.IntegrationTests/README.md) uses
Testcontainers for many of its components.
