# Core tests

[ConduitLLM.Tests](ConduitLLM.Tests.csproj) covers shared libraries, provider
adapters, both API hosts and persistence. Check the fixture before running a
class. Even a test tagged `Category=Unit` can use [real Redis](Core/Services/RedisRateLimitServiceTests.cs).

## Run a focused check

From the repository root in PowerShell 7, list the mapping tests and then
run them. This example uses an in-process Admin host and SQLite.

```powershell
dotnet test Tests/ConduitLLM.Tests --list-tests --filter 'FullyQualifiedName~ModelProviderMappingEndpointsTests'
./scripts/test/test-dotnet.ps1 -Filter 'FullyQualifiedName~ModelProviderMappingEndpointsTests'
```

The [local runner](../../scripts/test/test-dotnet.ps1) fails an empty
selection. An explicit filter replaces the default `Component!=ReleaseMigration`.
Check which cases ran and why any were skipped before claiming coverage.
See [test results and coverage](../README.md#verify-results) for the CI checks.

## Choose a fixture

| Behavior | Fixture and example |
| --- | --- |
| Calculations and service logic | [TestBase](TestBase.cs) provides AutoFixture, Moq and xUnit output helpers. See the [cost calculation fixture](Core/Services/CostCalculationServiceTestBase.cs) and [billing cases with mocked Redis](Core/Services/BillingDurationCompatibilityTests.cs). |
| Repository reads and writes | [RepositoryTestBase](TestInfrastructure/RepositoryTestBase.cs) wraps [SqliteTestDatabase](TestInfrastructure/SqliteTestDatabase.cs). A keeper connection preserves one in-memory database across independent EF contexts. Dispose the contexts before the database. |
| Admin route authorization and persistence | [AdminEndpointTestHost](Admin/Endpoints/AdminEndpointTestHost.cs) runs the [mapping endpoints](Admin/Endpoints/ModelProviderMappingEndpointsTests.cs) with real repositories. |
| Gateway request binding and responses | [GatewayEndpointTestHost](Gateway/Endpoints/GatewayEndpointTestHost.cs) runs the [image endpoints](Gateway/Endpoints/ImageEndpointsTests.cs) with mocked dependencies. |
| Startup and service registration | Check [host composition](HostCompositionTests.cs). For the Admin entry point, [MediaRequestDelegateHostFactory](Admin/Endpoints/MediaRequestDelegateHostTests.cs) replaces external dependencies and restores process settings. |

Keep tests that change process settings in a nonparallel collection. Restore
the original values even when setup fails. Use synthetic data throughout.
The SQLite helper enables sensitive data logging.

## Test databases and Redis

**Use only disposable test instances.** Check the targets in the invoking
shell before running the suite. Fixtures can create and drop databases,
terminate sessions and interrupt Redis connections. The PostgreSQL role
needs database creation rights and access to the management database.
Keep connection secrets out of logs and test output.

The [core CI job](../../.github/workflows/ci.yml) sets all five variables.
A single isolated PostgreSQL server and a single isolated Redis server can
serve all the fixtures. Supply the settings each test reads.

| Variable | Format and use |
| --- | --- |
| `DATABASE_URL` | PostgreSQL URI or Npgsql connection string for [conditional writes](Configuration/Repositories/ResourceMutationGuardTests.cs), [group membership](Configuration/Repositories/GroupMembershipPostLockTests.cs) and the separate [release migration tests](Configuration/Data/ReleaseMigrationCommandTests.cs). |
| `CONDUIT_LOCK_TEST_POSTGRES` | Npgsql connection string for [schema startup](Configuration/Data/SchemaStartupDatabaseTests.cs), the [release lock](Configuration/Data/ReleaseMigrationStartupProbeTests.cs) and [Wolverine storage](Configuration/Data/WolverineStorageStartupProbeTests.cs). |
| `CONDUIT_CACHE_TEST_POSTGRES` | Npgsql connection string for [distributed discovery](Core/Caching/DistributedDiscoveryCacheTests.cs) and [price scheduling](Admin/Services/ModelCostRepricingTests.cs). Both also need `CONDUIT_CACHE_TEST_REDIS`. |
| `CONDUIT_CACHE_TEST_REDIS` | StackExchange.Redis connection string for [cache tests](Core/Caching/FusionDiscoveryCacheTests.cs). The [disconnect fixture](Core/Caching/RedisNetworkProxy.cs) requires one non-TLS endpoint on an isolated network. |
| `TEST_REDIS_CONNECTION` | StackExchange.Redis connection string for [RedisTestServer](Core/Services/RedisTestServer.cs). When unset, this helper tries `127.0.0.1:6379` and skips dependent cases if unavailable. A configured but unreachable server fails those tests. |

Missing settings can skip local cases. For example, the PostgreSQL
conditional-write tests skip locally without `DATABASE_URL` but fail when
`CI=true` or `CONDUIT_CI_REQUIRED_INFRASTRUCTURE=true`. The
[migration workflow](../../.github/workflows/migration-validation.yml) runs
`Component=ReleaseMigration` separately and requires `DATABASE_URL`.
Follow the [EF tooling guide](../../scripts/migrations/README.md) for full
migration validation. See the [integration project](../ConduitLLM.IntegrationTests/README.md)
for fixtures that start their own containers.
