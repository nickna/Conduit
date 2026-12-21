# Testing Conduit

Run commands from the repository root in PowerShell 7 with the .NET SDK selected
by [global.json](../global.json). Start with the smallest suite that exercises
your change. A solution-wide `dotnet test` also selects manual tests that can
contact live providers, incur charges and write to a running deployment.

## Choose a suite

| Change | Local command | Prerequisites |
| --- | --- | --- |
| One class in the [core project](ConduitLLM.Tests/README.md) | `./scripts/test/test-dotnet.ps1 -Filter 'FullyQualifiedName~BillingDurationCompatibilityTests'` | Substitute the class name. This example uses mocks. |
| Core suite with the default CI filter | `./scripts/test/test-dotnet.ps1` | [Disposable PostgreSQL and Redis](ConduitLLM.Tests/README_TEST_DATABASE_SETUP.md) for full coverage |
| API contract | `./scripts/test/test-dotnet.ps1 -Filter 'Component=OpenApi'` | Also [regenerate and verify the contracts and WebAdmin types](../docs/api-guides/openapi-maintenance.md) |
| Release migrations | `./scripts/test/test-dotnet.ps1 -Filter 'Component=ReleaseMigration'` | [EF tooling](../scripts/migrations/README.md) and disposable PostgreSQL with database creation rights |
| SignalR | `./scripts/test/test-dotnet.ps1 -Integration -Filter 'Component=SignalR'` | Docker for Redis. See [other integration components](ConduitLLM.IntegrationTests/README.md). |
| Serialization with reflection disabled | `dotnet test Tests/ConduitLLM.SerializationTests -c Debug` | .NET SDK |
| Billing invariants | `dotnet test Tests/ConduitLLM.BillingInvariantTests -c Release` | .NET SDK |
| Billing fault injection | `dotnet test Tests/ConduitLLM.FaultInjectionTests -c Release` | Docker for PostgreSQL and Redis |

The [local runner](../scripts/test/test-dotnet.ps1) uses Debug. It selects
`ConduitLLM.Tests` with `Component!=ReleaseMigration` by default. An explicit
`-Filter` replaces that filter. Always supply a filter with `-Integration` so
the integration project runs only the intended cases. **Paid calls require
explicit operator opt-in**, an isolated deployment, a dedicated account and
key, a hard spending ceiling, and request and time limits. Keep production
credentials out of PR jobs. See [manual provider tests](ConduitLLM.IntegrationTests/README.md#manual-provider-tests).

Use the [WebAdmin checks](../scripts/README.md#run-checks) for UI changes.
The [native Gateway probes](ConduitLLM.GatewayNativeAotTests/README.md),
[schema fixtures](ConduitLLM.SchemaStartupFixtures/README.md) and
[EF query inventory tests](ConduitLLM.EfQueryInventoryTests/README.md) have
their own entry points.

## Verify results

Confirm that the intended cases ran and inspect any skips. The local runner
fails an empty selection. To collect coverage for the core project, add
`-Coverage` to a filtered or full core run. It restores the pinned tools and
writes HTML and text reports under `artifacts/tests/local/`.

To reproduce a CI failure, match the project, configuration, filter,
environment and count limits in the [workflow](../.github/workflows/ci.yml).
The [CI runner](../scripts/ci/run-tests.ps1) uses Python to validate results
and stores the TRX, logs and counts under `artifacts/tests/<suite>/`.
Follow [CI validation](../docs/operations/ci-validation.md#net-tests) for
coverage, expected skips and test inventories.

## Add a regression test

1. Find the feature and its existing tests in the [architecture guide](../docs/architecture/README.md).
   Put the test next to cases for the same behavior. Use an xUnit `[Fact]`
   for one case or `[Theory]` for variations. Prefer a descriptive name such
   as `MethodName_Condition_ExpectedResult`.
2. Reproduce the failure and assert an observable result. Use a fake or Moq
   for external calls in unit tests. Use an isolated fixture for behavior
   that depends on a database, network or other service. Clean up resources
   that the test owns, including after a failure.
3. Check how CI selects the test. Match the existing `Component` trait or
   class filter for that suite. If CI should run a new class and the filter
   misses it, update the owning workflow. Check any [test inventories](../docs/operations/ci-validation.md#find-the-failure-evidence)
   affected by a rename or removal.
4. Run the focused case and its owning suite. Record what ran, any skipped
   cases and missing prerequisites. Update the relevant guide if setup changed.

## Benchmarks

Use Release for [BenchmarkDotNet](ConduitLLM.Benchmarks/Program.cs) and compare
runs under similar conditions. This example selects the string benchmarks.

```powershell
dotnet run --project Tests/ConduitLLM.Benchmarks -c Release -- --filter '*StringOperations*'
```

The separate `transport-throughput` command drives a live Wolverine host and
requires a disposable PostgreSQL queue. See [messaging throughput](../docs/operations/messaging-throughput.md).
