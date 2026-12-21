# Integration tests

Run commands from the repository root with the [test prerequisites](../README.md).
Select a component explicitly. Running the whole project also selects tests
that modify a live deployment and can spend provider credits.

## Automated components

For example, run the SignalR tests with Docker available. The fixture starts
its own Redis container. No provider credentials or development stack are
needed for this component.

```powershell
./scripts/test/test-dotnet.ps1 -Integration -Filter 'Component=SignalR'
```

Replace the filter with one of the following to exercise a different component.

| Filter | What it exercises | Local setup |
| --- | --- | --- |
| `Component=SignalR` | [Hub connections and Redis backplane](Tests/SignalRRedisBackplaneTests.cs) | Docker |
| `Component=S3Storage` | [Video storage against S3Mock](Tests/S3VideoStorageTests.cs) | Docker |
| `Component=BillingPersistence` | [Amount precision and schema upgrades](Tests/FinancialAmountPrecisionPersistenceParityTests.cs) | PostgreSQL and Redis via Docker |
| `Component=DistributedLock` | [Lock ownership and recovery](../../docs/operations/distributed-locks.md#validate-in-isolation) | Disposable PostgreSQL and Redis via Docker. Tests deliberately interrupt sessions. |
| `Component=OpenAiSdkSmoke` | [Official clients against Gateway with local provider responses](Tests/OpenAiSdkSmokeTests.cs) | Node.js, Python, SDK dependencies and Redis |
| `Component=BatchProviderSdkSmoke` | [Batch adapters with local fixtures](Tests/BatchProviderSdkSmokeTests.cs) | SDK dependencies, PostgreSQL and Redis |

The [PostgreSQL and Redis fixture](Infrastructure/PostgresLockTestContainerFixture.cs)
starts containers for missing dependencies. Leave `CONDUIT_LOCK_TEST_POSTGRES`
and `CONDUIT_LOCK_TEST_REDIS` unset to use both containers. The
[Gateway SDK fixture](Tests/SmokeGatewayFixture.cs) starts Redis in Docker
unless `TEST_REDIS_CONNECTION` points to a test instance.

For the SDK tests, install dependencies in the same environment as the test
process. Use an isolated Python environment.

```powershell
npm ci --prefix tools/openapi
python -m pip install -r tools/openapi/sdk-smoke/requirements.txt
./scripts/test/test-dotnet.ps1 -Integration -Filter 'Component=OpenAiSdkSmoke'
```

Check the [CI workflow](../../.github/workflows/ci.yml) for the exact selection
and build configuration. Some jobs select classes by name. The local runner
uses Debug, while the [CI runner](../../scripts/ci/run-tests.ps1) defaults
to Release.

## Manual provider tests

**Paid requests require explicit operator opt-in.** Use an isolated deployment,
a dedicated provider account and key, a hard spending ceiling, and request and
time limits. Never supply production credentials to PR jobs. Verify the
intended request, failure or timeout actually occurred. See the
[CI policy](../../docs/operations/ci-validation.md#net-tests).

The [Groq example](Tests/GroqEndToEndTest.cs) creates a provider, credential,
mapping, pricing and virtual key, issues a chat request and checks usage and
cost. Follow these steps for an approved run of that single xUnit test.

1. Start a private, disposable [development stack](../../scripts/README.md#start-a-local-stack).
   The [health checks](Core/TestHelpers.cs) expect Gateway, Admin, PostgreSQL
   and Redis. Messaging runs on Wolverine with PostgreSQL.
2. In `Tests/ConduitLLM.IntegrationTests/Config/`, copy
   [test-config.template.yaml](Config/test-config.template.yaml) to
   `test-config.yaml` and [providers/groq.template.yaml](Config/providers/groq.template.yaml)
   to `providers/groq.yaml` if the local files are missing.
3. Set `environment.adminApiKey` to the isolated stack's backend key and
   confirm the API URLs. The [client](Core/ConduitApiClient.cs) reads the
   [configuration](Core/TestConfiguration.cs) from files copied to the test
   output. Set `provider.apiKey` in the local provider file and verify the
   model and prices. Keep credentials out of templates, logs and commits.
4. Run `./scripts/test/test-dotnet.ps1 -Integration -Filter 'FullyQualifiedName=ConduitLLM.IntegrationTests.Tests.GroqEndToEndTest.GroqProvider_CompleteEndToEndFlow_ShouldWork'`.
   Restrict the test selection even if you edited `activeProviders`. Individual
   provider classes load their own configuration.

The test can leave provider credentials and billing records in the deployment.
Treat `test-context.json`, reports under `Reports/` and copied configuration
in the test output as sensitive. Revoke the test credential and dispose of
the isolated resources after verification.

## Retired critical path tests

The [CriticalPath facts](Tests/CriticalPath/) record retired scenarios from
issue #1464. They intentionally skip and fail if re-enabled without an
implementation. Preserve the skip reasons. A `CriticalPath=true` selection
cannot prove live behavior. Use the [replacement map](../../scripts/ci/critical-path-map.json)
to find the packaged application checks, official SDK tests, focused suites
and manual deployment or provider scenarios.
