# Core tests

[ConduitLLM.Tests](ConduitLLM.Tests.csproj) covers shared logic, provider
adapters, Admin and Gateway endpoints, host startup and persistence. See the
[testing guide](../README.md) to choose a different project, collect coverage
or add a test.

## Run a focused check

Run these commands from the repository root. The first runs one class.
The second lists the registered tests for that class without executing them.

```powershell
./scripts/test/test-dotnet.ps1 -Filter 'FullyQualifiedName~ModelProviderMappingEndpointsTests'
dotnet test Tests/ConduitLLM.Tests --list-tests --filter 'FullyQualifiedName~ModelProviderMappingEndpointsTests'
```

Use `--logger 'console;verbosity=detailed'` with a filtered `dotnet test`
command to inspect failures. Check the [fixture requirements](README_TEST_DATABASE_SETUP.md)
before running the full core suite. Some tests skip when a database or Redis
connection is unset. Release migration tests run separately.

## Find an example

| Behavior | Start here |
| --- | --- |
| Admin authorization and writes | [Mapping routes with real repositories](Admin/Endpoints/ModelProviderMappingEndpointsTests.cs) |
| Gateway HTTP binding and responses | [Image endpoints with mocked dependencies](Gateway/Endpoints/ImageEndpointsTests.cs) |
| Pricing and spending calculations | [Billing duration and rounding cases](Core/Services/BillingDurationCompatibilityTests.cs) |
| Cache consistency across Admin and Gateway | [Distributed discovery cache](Core/Caching/DistributedDiscoveryCacheTests.cs) |
| Startup and service registration | [Host composition](HostCompositionTests.cs) |
| Schema upgrades | [Release migration command](Configuration/Data/ReleaseMigrationCommandTests.cs) |

Reuse [test infrastructure](TestInfrastructure/) and neighboring fixtures.
[TestBase](TestBase.cs) provides AutoFixture, Moq and xUnit output helpers
for tests that need them.
