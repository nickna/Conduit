# Integration tests

Run commands from the repository root with the [test prerequisites](../README.md).
**Always pass a filter.** Both an unfiltered `-Integration` run and
`Category=Integration` can select [paid provider tests](#manual-provider-tests).

## Automated components

The [Exa and Tavily retry tests](Tests/FunctionProviderRetryTransportTests.cs)
start a local HTTP receiver that drops a response after accepting a request.
They use fake credentials and run over loopback without Docker.

```powershell
./scripts/test/test-dotnet.ps1 -Integration -Filter 'Component=Functions'
```

The [runner](../../scripts/test/test-dotnet.ps1) fails when no tests match.
Check the passed and skipped counts, especially for opt-in tests. Replace the
filter to try another suite without a development stack or provider keys.

| Filter | Coverage | Dependencies |
| --- | --- | --- |
| `Component=SignalR` | [Hub connections and backplane](Tests/SignalRRedisBackplaneTests.cs) | Redis in Docker |
| `Component=FunctionCredentials` | [Credential protection and key sharing](Tests/FunctionCredentialFixtureTests.cs) | Redis in Docker or `CONDUIT_LOCK_TEST_REDIS` |
| `Component=MediaDispatch` | [Durable acceptance and recovery](Infrastructure/MediaDispatchFixture.cs) | Dedicated PostgreSQL container and Docker network |
| `Component=Webhooks` | [Admission, delivery, retries and recovery](../../docs/operations/webhook-delivery.md#verification) | Media dispatch and shared database fixtures |
| `Component=S3Storage` | [Video](Tests/S3VideoStorageTests.cs) and [batch objects](Tests/BatchObjectStorageTests.cs) | S3Mock in Docker |
| `Component=BatchFileCapacity` | [200 MB file admission, rewrite and cleanup](Tests/BatchFileCapacityTests.cs) | S3Mock in Docker and shared database fixture |
| `Component=BillingPersistence` | [Amount precision and schema upgrades](Tests/FinancialAmountPrecisionPersistenceParityTests.cs) | Shared database fixture |
| `Component=DistributedLock` | [Lock ownership and recovery](../../docs/operations/distributed-locks.md#validate-in-isolation) | Shared database fixture and Docker for fixture lifecycle tests |
| `FullyQualifiedName~BatchWorkerRecoveryTests` | [Worker recovery](Tests/BatchWorkerRecoveryTests.cs) | Shared database fixture |

The [shared database fixture](Infrastructure/PostgresLockTestContainerFixture.cs)
also backs `Component=DatabaseHealth`, `Component=ConnectionConfiguration` and
`Component=GlobalSettings`. It starts PostgreSQL and Redis in Docker by
default. Supply either service separately by setting its variable.

- `CONDUIT_LOCK_TEST_POSTGRES` accepts an Npgsql connection string.
- `CONDUIT_LOCK_TEST_REDIS` accepts a StackExchange.Redis configuration string.

**Use disposable instances only.** Tests can drop databases and terminate
sessions. You own cleanup for external services. The
[fixture lifecycle tests](Tests/PostgresLockTestContainerFixtureTests.cs)
(`Component=PostgresFixture`, also in `Component=DistributedLock`) start
containers even with both overrides.

The [native webhook test](Tests/WebhookNativeRuntimeTests.cs) skips by default.
For native coverage, build the current Gateway and Admin images, set
`CONDUIT_WEBHOOK_NATIVE_GATEWAY_IMAGE` and `CONDUIT_WEBHOOK_NATIVE_ADMIN_IMAGE`
to their tags and set `CONDUIT_WEBHOOK_NATIVE_TEST=1` before running
`Component=Webhooks`. Use a private network so only test containers can
reach the receiver.

## SDK smoke tests

Install dependencies on the host in the environment that runs the tests.
Activate an isolated Python environment first.

```powershell
npm ci --prefix tools/openapi
python -m pip install -r tools/openapi/sdk-smoke/requirements.txt
./scripts/test/test-dotnet.ps1 -Integration -Filter 'Component=OpenAiSdkSmoke'
./scripts/test/test-dotnet.ps1 -Integration -Filter 'Component=BatchProviderSdkSmoke'
```

- [OpenAI clients](Tests/OpenAiSdkSmokeTests.cs) use Node.js and Python against
  a local [Gateway with stub providers](Tests/SmokeGatewayFixture.cs). Redis
  starts in Docker unless `TEST_REDIS_CONNECTION` points to a disposable instance.
- [Batch adapters](Tests/BatchProviderSdkSmokeTests.cs) use Python, a local
  upstream and the shared database fixture.

The executable names default to `node` and `python`. Override them with
`CONDUIT_SMOKE_NODE` and `CONDUIT_SMOKE_PYTHON`. To reproduce a
[CI job](../../.github/workflows/ci.yml), check its exact filter and build
configuration. The local runner uses Debug. The [CI runner](../../scripts/ci/run-tests.ps1)
defaults to Release, with Debug specified for both SDK jobs.

## Manual provider tests

**Paid requests require explicit operator opt-in.** Use an isolated deployment,
a dedicated provider account and key, a hard spending ceiling, and request and
time limits. Never supply production credentials to PR jobs. Verify the
intended request, failure or timeout actually occurred. See the
[CI policy](../../docs/operations/ci-validation.md#net-tests).

The [Groq example](Tests/GroqEndToEndTest.cs) creates a provider, credential,
mapping, price, funded group and virtual key. It issues a chat request and
checks usage and calculated cost. For an approved run of this single test,
follow these steps.

1. Start a private, disposable [development stack](../../scripts/README.md#start-a-local-stack).
   The [health checks](Core/TestHelpers.cs) call `/health` on Gateway and Admin
   and connect directly to PostgreSQL and Redis. If the defaults on localhost
   (ports 5432 and 6379) differ, set `DATABASE_URL` (Npgsql connection string)
   and `REDIS_URL` (StackExchange.Redis configuration) in the test process.
2. In `Tests/ConduitLLM.IntegrationTests/Config/`, copy
   [test-config.template.yaml](Config/test-config.template.yaml) to
   `test-config.yaml` and [providers/groq.template.yaml](Config/providers/groq.template.yaml)
   to `providers/groq.yaml` if the local files are missing.
3. Set `environment.adminApiKey` to the isolated stack's backend key. The
   [client](Core/ConduitApiClient.cs) rejects the default empty string.
   Confirm `environment.coreApiUrl`, `environment.adminApiUrl` and
   `defaults.virtualKeyCredit`. Set `provider.apiKey` in the local Groq file
   and verify the model and prices. Keep secrets out of templates, logs and commits.
4. Run `./scripts/test/test-dotnet.ps1 -Integration -Filter 'FullyQualifiedName=ConduitLLM.IntegrationTests.Tests.GroqEndToEndTest.GroqProvider_CompleteEndToEndFlow_ShouldWork'`.

`activeProviders` controls the [provider billing theory](Tests/ProviderBillingIntegrationTests.cs).
An inactive row can pass by returning before any request. The standalone
Groq test [loads its own configuration](Core/TestConfiguration.cs) regardless
of that list. Always filter by the intended test.

The test can leave provider credentials and billing records in the deployment.
Treat `test-context.json`, reports under `Reports/` and copied configuration
in the test output as sensitive. Revoke the test credential and dispose of
the isolated resources after verification.

## Retired critical path tests

The [CriticalPath facts](Tests/CriticalPath/) intentionally skip and fail if
re-enabled without an implementation. A `CriticalPath=true` selection cannot
prove live behavior. Use the [replacement map](../../scripts/ci/critical-path-map.json)
to find the packaged application checks, official SDK tests, focused suites
and manual deployment or provider scenarios.
