# Conduit scripts

## Start a local stack

Use Docker Engine 28.0.0+ and Docker Compose 2.24.4+. Open PowerShell 7 at the repository root.
Creating `.env` on Linux or macOS requires PowerShell 7.3+. The development
stack binds published ports to `127.0.0.1`. Keep them private because WebAdmin
bypasses Clerk authentication. Startup checks the server version because
[older engines can expose loopback ports to other hosts](https://docs.docker.com/engine/network/port-publishing/).

```powershell
./scripts/dev.ps1
```

On first startup, `dev.ps1` creates `.env` from [`.env.example`](../.env.example)
and generates separate backend, Prometheus and Grafana secrets. It leaves an existing `.env`
untouched. Media storage defaults to `InMemory`. For R2, run `-InitOnly` first
and configure the S3 settings before startup.

For an older checkout, add `CONDUIT_ADMIN_METRICS_KEY` to `.env` with a new
random value of at least 32 characters to enable Admin scrapes. Keep it distinct
from the backend key. See [local models and storage](../tools/local-media/README.md)
for the optional Docker profiles.

`dev.ps1` merges both Compose files, builds the images, waits for the one-shot
migrator and service health checks, then uses Compose Watch for WebAdmin. Ctrl+C stops the
watcher and leaves the stack running. WebAdmin is at http://localhost:3000,
Gateway at http://localhost:5000 and Admin at http://localhost:5002.

| Task | Command |
| --- | --- |
| Start and return once healthy | `./scripts/dev.ps1 -NoWatch` |
| Create a missing `.env` without running Docker | `./scripts/dev.ps1 -InitOnly` |
| Check all services, including the migrator | `./scripts/dev.ps1 -Status` |
| Follow logs for one service or omit `-LogService` for all | `./scripts/dev.ps1 -Logs -LogService api` |
| Rebuild WebAdmin and resume watching | `./scripts/dev.ps1 -WebAdmin` |
| Force a .NET rebuild with cached dependencies | `./scripts/dev.ps1 -Build` |
| Rebuild all images without the cache | `./scripts/dev.ps1 -Rebuild` |
| Stop and remove containers, keeping data | `./scripts/dev.ps1 -Down` |
| **Delete the Compose project's volumes, including PostgreSQL data**, and restart | `./scripts/dev.ps1 -Clean` |

Use distinct `COMPOSE_PROJECT_NAME` values for checkouts that should have
separate data. They still share the default host ports.

New databases start with an empty catalog. Use [catalog updates](../docs/api-guides/model-catalog.md)
in WebAdmin to import models and prices. Configure providers and mappings separately.
Use the Functions pages for function configuration, credentials and costs.

To issue a one-day virtual key, supply an existing local group ID and optionally
`-KeyName`. This command reads `CONDUIT_API_TO_API_BACKEND_AUTH_KEY` from the shell
or Compose configuration. Capture its output to avoid printing the key.

```powershell
$env:CONDUIT_API_KEY = ./scripts/dev.ps1 -NewTestKey -GroupId 1
```

## Run checks

Host checks use the .NET SDK in [`global.json`](../global.json) and Node.js 22 with npm.

| Task | Command |
| --- | --- |
| Run the core .NET suite with CI's default filter | `./scripts/test/test-dotnet.ps1` |
| Select tests and produce HTML coverage | `./scripts/test/test-dotnet.ps1 -Filter 'FullyQualifiedName~BillingDurationCompatibilityTests' -Coverage` |
| Select release migration tests | `./scripts/test/test-dotnet.ps1 -Filter 'Component=ReleaseMigration'` |
| Run a component of the integration project | `./scripts/test/test-dotnet.ps1 -Integration -Filter 'Component=SignalR'` |
| Regenerate committed Wolverine adapters | `./scripts/generate-wolverine-code.ps1` |
| Regenerate and fail on drift | `./scripts/generate-wolverine-code.ps1 -Verify` |
| Exercise cross-host messaging | `./scripts/test/wolverine-two-host-smoke.ps1` |
| Verify generated request handlers for both services | `./scripts/test/verify-rdg.ps1 -Service All` |
| Check the NativeAOT analyzer baseline | `./scripts/aot/aot-audit.ps1` |

The default filter excludes release migration tests. An explicit filter replaces
it. Coverage uses the repository's tool manifest and writes each core run under
`artifacts/tests/local/`. Check [test prerequisites](../Tests/README.md) and
[CI configuration](../docs/operations/ci-validation.md) before running suites that
require isolated PostgreSQL, Redis or Docker resources.

For WebAdmin checks on the host, install dependencies once per lockfile change.
The pre-push hook uses the same lint command.

```powershell
npm ci --prefix WebAdmin
npm --prefix WebAdmin run lint
npm --prefix WebAdmin run type-check
npm --prefix WebAdmin run check:api-boundary
npm --prefix WebAdmin test -- --runInBand
```

Use `npm --prefix WebAdmin run lint:fix` for automatic fixes. Compose Watch
syncs host edits to the container. To inspect the running container, use
`docker compose -f docker-compose.yml -f docker-compose.dev.yml exec webadmin sh`.

For streaming checks without provider costs, run `node scripts/test/mock-provider.js`
in a separate terminal. In a fresh PowerShell session, point the probe at the mock.
A real Gateway URL and key can incur provider charges.

```powershell
$env:CONDUIT_BASE_URL = 'http://127.0.0.1:9099'
$env:CONDUIT_API_KEY = 'local-mock'
$env:CONDUIT_MODEL = 'ci-chat'
node scripts/test/sse-soak.mjs
```

## Maintain the repository

For documentation changes, run these offline checks from the repository root.
They check the [shared coding guide](../AGENTS.md), local references, project
paths, npm scripts and the [WebAdmin route list](../WebAdmin/docs/API_ROUTE_STANDARD.md).
They also compare the [agentic examples](../docs/api-guides/agentic-workflows.md)
with the API contracts and chat test fixture.

```powershell
node --test scripts/ci/script-references.test.mjs scripts/ci/agentic-examples.test.mjs
```

- [Migration tools](migrations/README.md) cover EF setup, validation and SQL generation.
  Apply committed migrations locally with `docker compose run --rm migrate`.
  Use `scripts/db/approve-legacy-ledger-replay.sql` only as directed by the
  [ledger recovery runbook](../docs/operations/legacy-ledger-replay-recovery.md).
- [Workflow validation](../.github/workflows/README.md) uses `scripts/ci` for job
  selection, evidence checks and release policy. `scripts/architecture` supplies
  the dependency checks used by MSBuild. See [manual CI maintenance](../docs/operations/ci-validation.md#manual-ci-maintenance)
  for branch protection and browser baseline updates.
- [NativeAOT](../docs/operations/native-publish-evidence.md#compiler-and-linker-checks), [runtime qualification](qualification/README.md)
  and the [historical webhook benchmark](../docs/operations/webhook-delivery.md#historical-webhook-benchmark) have their own
  prerequisites. Some comparison fixtures are pinned by hash.

Run the workflow and script checks from a checkout with Docker Compose available.

```powershell
npm ci --prefix tools/ci
./scripts/test/validate-workflows.ps1
node scripts/ci/native-sdk.mjs
node --test scripts/ci/*.test.mjs
python scripts/ci/test_test_evidence.py
```
