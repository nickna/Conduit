# Testing Conduit

Run commands from the repository root in PowerShell 7 with the .NET 11 SDK
selected by [global.json](../global.json). For a first check, run a billing
test class that [uses mocks](ConduitLLM.Tests/Core/Services/BillingDurationCompatibilityTests.cs).

```powershell
./scripts/test/test-dotnet.ps1 -Filter 'FullyQualifiedName~BillingDurationCompatibilityTests'
```

**Always filter integration tests.** A solution-wide `dotnet test` or an
unfiltered `-Integration` run can contact live providers, incur charges and
write to a running deployment. [Manual provider tests](ConduitLLM.IntegrationTests/README.md#manual-provider-tests)
require explicit opt-in, an isolated deployment, dedicated credentials and
hard limits on spend, requests and time.

## Choose a suite

The [local runner](../scripts/test/test-dotnet.ps1) builds in Debug. By
default it selects [core tests](ConduitLLM.Tests/README.md) with
`Component!=ReleaseMigration`. An explicit `-Filter` replaces that default.
`-Integration` switches projects and has no default filter.

| What to check | Command | What you need |
| --- | --- | --- |
| Core suite with the CI filter | `./scripts/test/test-dotnet.ps1` | [Disposable PostgreSQL and Redis](ConduitLLM.Tests/README.md#test-databases-and-redis) for full coverage |
| API contracts | `./scripts/test/test-dotnet.ps1 -Filter 'Component=OpenApi'` | Also [regenerate and verify contracts and WebAdmin types](../docs/api-guides/openapi-maintenance.md#maintaining-documentation) after contract changes |
| Release migrations | `./scripts/test/test-dotnet.ps1 -Filter 'Component=ReleaseMigration'` | `DATABASE_URL` for disposable PostgreSQL with database creation rights. See [migration validation](../scripts/migrations/README.md) for the full procedure. |
| Function provider retries | `./scripts/test/test-dotnet.ps1 -Integration -Filter 'Component=Functions'` | Loopback HTTP. See [other integration components](ConduitLLM.IntegrationTests/README.md#automated-components) for Docker and service requirements. |
| [Serialization](ConduitLLM.SerializationTests/ConduitLLM.SerializationTests.csproj) with reflection disabled | `dotnet test Tests/ConduitLLM.SerializationTests -c Debug` | .NET SDK |
| [Billing invariants](ConduitLLM.BillingInvariantTests/ConduitLLM.BillingInvariantTests.csproj) | `dotnet test Tests/ConduitLLM.BillingInvariantTests -c Release` | .NET SDK |
| [Billing fault injection](ConduitLLM.FaultInjectionTests/BillingFaultFixture.cs) | `dotnet test Tests/ConduitLLM.FaultInjectionTests -c Release` | Docker to start PostgreSQL and Redis |

For UI changes, run the [WebAdmin checks](../scripts/README.md#run-checks).

## Verify results

The local runner fails an empty selection. Check which cases ran and
investigate skips. To collect core coverage, append `-Coverage` to a full or
filtered core run. The runner restores pinned tools and writes `index.html`
and `Summary.txt` under `artifacts/tests/local/<id>/report/`.

To reproduce a CI failure, match the project, build configuration, filter,
environment and count limits in the [workflow](../.github/workflows/ci.yml).
The [CI runner](../scripts/ci/run-tests.ps1) defaults to Release, at least one
test and zero skips. The billing invariants job allows one skip for the
[baseline emitter](ConduitLLM.BillingInvariantTests/TokenVocabularyGoldenTests.cs).
Look under `artifacts/tests/<suite>/` for `execution.log`, `<suite>.trx` and
the `<suite>.json` summary from the [Python results check](../scripts/ci/test-evidence.py).
See [CI validation](../docs/operations/ci-validation.md#net-tests) for coverage
and test inventories.

## Add a regression test

1. Find the feature in the [architecture guide](../docs/architecture/README.md).
   Put the test next to cases for the same behavior. Use an xUnit `[Fact]`
   for one case or `[Theory]` for variations. Prefer a descriptive name such
   as `Method_Condition_ExpectedResult`.
2. Reproduce the failure and assert an observable result. Mock external calls
   in unit tests. Use an [isolated fixture](ConduitLLM.Tests/README.md#choose-a-fixture)
   when the behavior depends on a database or network. Clean up resources
   the test owns, including after a failure.
3. Check how CI selects the test. Match the existing `Component` trait or
   class filter. If a new class belongs in CI and the filter misses it, update
   the owning workflow. Check any [test inventories](../docs/operations/ci-validation.md#find-the-failure-evidence)
   affected by a rename or removal.
4. Run the focused case and its owning suite. Record what ran, any skips
   and missing prerequisites. Update the relevant guide if setup changed.

## Run a probe or fixture

These projects are executables. Use their entry points to exercise them.
The [NativeAOT workflow](../.github/workflows/native-aot.yml) shows the Linux
x64 toolchain and services for the published probes.

| Project | How to run it |
| --- | --- |
| [EF query inventory](ConduitLLM.EfQueryInventoryTests/README.md) | Build managed Gateway, then run the analyzer and resume checks. No database is needed. |
| [Schema startup fixtures](ConduitLLM.SchemaStartupFixtures/README.md) | Use the focused tests for database creation and credential protection. The parity scripts call the helper during host startup. |
| [Native Gateway](ConduitLLM.GatewayNativeAotTests/README.md) | Check the loopback fixtures locally or exercise published Admin and Gateway processes on Linux. |
| [PostgreSQL operations](ConduitLLM.PersistenceAotTests/Program.cs) | [Persistence smoke script](../scripts/aot/persistence-native-smoke.ps1) publishes and runs the probe with `DATABASE_URL` pointing to disposable PostgreSQL. |
| [Persisted value converters](ConduitLLM.PersistenceConverterAotTests/Program.cs) | [Converter smoke script](../scripts/aot/persistence-converter-native-smoke.ps1) requires Linux x64, a disposable `DATABASE_URL` and fresh output directories. |

For coupled global settings, compare the [managed and typed PostgreSQL tests](ConduitLLM.IntegrationTests/Tests/GlobalSettingRepositoryParityTests.cs)
with the [native mutation probe](ConduitLLM.PersistenceAotTests/GlobalSettingMutationPersistenceProbe.cs).
The probe checks the IDs and change types used for notifications, rollback when
the second write fails, and a successful retry on the same database connection.

## Benchmarks

Use Release for [BenchmarkDotNet](ConduitLLM.Benchmarks/Program.cs). List the
matching methods first, then remove `--list flat` to measure them. Compare
runs under similar conditions.

```powershell
dotnet run --project Tests/ConduitLLM.Benchmarks -c Release -- --list flat --filter '*StringOperations*'
```

The separate `transport-throughput` command drives a live Wolverine host and
requires a disposable PostgreSQL queue. See [messaging throughput](../docs/operations/messaging-throughput.md).
