# Conduit tools

Run examples from the repository root in PowerShell 7. Use the
[repository SDK](../global.json) for the [solution](../Conduit.slnx)
and Node.js 22 for the [CI jobs](../.github/workflows/ci.yml). The EF
diagnostics below have their own package versions.

## Check a development stack

With [local development](../scripts/README.md#start-a-local-stack) running,
check whether Gateway can answer a request from the host.

```powershell
dotnet run --project tools/ConduitLLM.HealthProbe -c Release -- http://127.0.0.1:5000/health/live
```

The [health probe](ConduitLLM.HealthProbe/Program.cs) defaults to
`http://localhost:8080/health/live` inside the native API images. A single
request exits silently with code 0 for HTTP 2xx and 1 for other responses.
The default timeout is five seconds. Append
`--requests 4 --concurrency 2 --timeout-seconds 5` to print JSON with
failures, throughput and latency percentiles. Use
[readiness](../docs/monitoring.md#health-endpoints) to decide whether to
send traffic.

- [Cache probe](ConduitLLM.CacheProbe/README.md) checks serialization,
  invalidation and concurrent misses. Start without services, then add
  disposable Redis or PostgreSQL. Check the [known pricing failures](ConduitLLM.CacheProbe/README.md#diagnose-pricing-and-database-failures)
  before interpreting results.
- [Local inference and storage](local-media/README.md) covers optional
  Compose profiles for CPU chat, GPU image and video generation, and MinIO.

## Work with PostgreSQL and EF

- **Apply a schema change.** Follow the [migration procedure](../docs/operations/deployment/migration-deployment-strategy.md#run-the-migrator).
  The [migrator](ConduitLLM.Migrator/MigrationRunner.cs) applies EF migrations
  and provisions Wolverine storage for the PostgreSQL transport.
- **Find EF calls.** The [inventory collector](../docs/operations/ef-semantic-query-inventory.md#collecting-evidence)
  builds a [Roslyn analyzer](ConduitLLM.EfQueryInventory/EfQueryInventoryAnalyzer.cs)
  and compares managed and native builds without a database. See the
  [analyzer tests](../Tests/ConduitLLM.EfQueryInventoryTests/README.md).
- **Investigate EF 10 tooling.** Use the [query reproducer](EfQueryPrecompilerRepro/README.md)
  to isolate generation and compiler errors. Use the [startup probe](EfTasksStartupContract/README.md)
  to check which startup property EF Tasks accepts.

## Exercise recovery and delivery

Use disposable resources for these checks. Several deliberately interrupt
processes, write to queues or remove data.

| Check | Where to start |
| --- | --- |
| [Distributed locks](ConduitLLM.LockProbe/Program.cs) | Follow [lock validation](../docs/operations/distributed-locks.md#validate-in-isolation). The [workflow](../.github/workflows/distributed-lock.yml) sets `CONDUIT_LOCK_PROBE_POSTGRES`. The probe terminates database sessions. |
| [Media dispatch](ConduitLLM.MediaDispatchProbe/Program.cs) | Run [integration tests](../Tests/ConduitLLM.IntegrationTests/README.md) with Docker and `-Filter 'Component=MediaDispatch'` or `-Filter 'Component=Webhooks'`. The [fixture](../Tests/ConduitLLM.IntegrationTests/Infrastructure/MediaDispatchFixture.cs) launches the child process and supplies `CONDUIT_MEDIA_TEST_POSTGRES`. |
| [Wolverine messages](WolverineSmokePublisher/Program.cs) | Use the [two-host smoke script](../scripts/test/wolverine-two-host-smoke.ps1) with PostgreSQL, Redis and `psql`. The separate `--rollback-spend` mode creates a real debit in the isolated `phase2_rollback` fixture. |
| [Webhook throughput](ConduitLLM.WebhookBenchmark/Program.cs) | The [historical benchmark](../docs/operations/webhook-delivery.md#historical-webhook-benchmark) requires `CONDUIT_WEBHOOK_BENCH_POSTGRES` targeting `conduit_webhook_bench`. It migrates the database and truncates tables between cases. |

## Maintain contracts and CI checks

- [OpenAPI tools](openapi/package.json) generate both API contracts and
  WebAdmin types with `generate:offline`. Follow the [generation and verification steps](../docs/api-guides/openapi-maintenance.md#maintaining-documentation)
  for `validate:openapi` and `verify:offline`. Plain `generate` reads running
  hosts and updates only the types.
- The packaged application jobs install [Playwright](ci/package.json) and
  load the [browser smoke test](ci/browser-smoke.mjs). Use the
  [benchmark procedure](../docs/operations/ci-validation.md#refresh-the-browser-benchmark)
  to interpret [timings](ci/browser-benchmark.mjs).
- [Batch qualification](batch/qualify.py) can submit **billable** work.
  The helper expects a flat mapping list. Admin returns pages of mappings
  in `data`. Use the [batch rollout procedure](../docs/operations/batch-rollout.md#check-the-route-without-inference)
  for a live check. Only submit with explicit approval and spending,
  request and time limits. CI checks [batch alerts](batch/test-alerts.py)
  separately with `promtool`.

To run the [mock batch tests](batch/test_qualify.py) without credentials
or charges, install the [Python SDK dependencies](openapi/sdk-smoke/requirements.txt)
in a virtual environment and run the following command.

```powershell
python -m unittest discover -s tools/batch -p 'test_*.py' -v
```
