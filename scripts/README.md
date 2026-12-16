# Conduit scripts

Run the examples from the repository root in PowerShell 7. The development stack
needs Docker Compose with Watch. Host checks use the .NET SDK in
[`global.json`](../global.json) and Node.js 22 with npm.

## Start a local stack

```powershell
./scripts/dev/init-env.ps1
./scripts/dev.ps1
```

The initializer copies [`.env.example`](../.env.example) and generates separate
backend and Grafana secrets. It leaves an existing `.env` untouched. Media storage
defaults to `InMemory`. For R2, use the S3 settings in the template before startup.
Keep the stack private because the development WebAdmin bypasses Clerk authentication.

`dev.ps1` merges both Compose files, builds the images, waits for the one-shot
migrator and service health checks, then watches WebAdmin. Ctrl+C stops the
watcher and leaves the stack running. WebAdmin is at http://localhost:3000,
Gateway at http://localhost:5000 and Admin at http://localhost:5002.

| Task | Command |
| --- | --- |
| Start and return once healthy | `./scripts/dev.ps1 -NoWatch` |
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

To issue a one-day virtual key, supply an existing local group ID. The helper
reads `CONDUIT_API_TO_API_BACKEND_AUTH_KEY` from the shell or Compose configuration.
Capture its output to avoid printing the key.

```powershell
$env:CONDUIT_API_KEY = ./scripts/dev/create-test-virtual-key.ps1 -GroupId 1
```

## Run checks

| Task | Command |
| --- | --- |
| Run the core .NET suite with CI's default filter | `./scripts/test/test-dotnet.ps1` |
| Select tests and produce HTML coverage | `./scripts/test/test-dotnet.ps1 -Filter 'FullyQualifiedName~BillingDurationCompatibilityTests' -Coverage` |
| Select release migration tests | `./scripts/test/test-dotnet.ps1 -Filter 'Component=ReleaseMigration'` |
| Run a component of the integration project | `./scripts/test/test-dotnet.ps1 -Integration -Filter 'Component=SignalR'` |
| Regenerate committed Wolverine adapters | `./scripts/generate-wolverine-code.ps1` |
| Regenerate and fail on drift | `./scripts/generate-wolverine-code.ps1 -Verify` |
| Exercise cross-host messaging | `./scripts/test/wolverine-two-host-smoke.ps1` |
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

- [Migration tools](migrations/README.md) cover EF setup, validation and SQL generation.
  Apply committed migrations locally with `docker compose run --rm migrate`.
  Use `scripts/db/approve-legacy-ledger-replay.sql` only as directed by the
  [ledger recovery runbook](../docs/operations/legacy-ledger-replay-recovery.md).
- [Workflow validation](../.github/workflows/README.md) uses `scripts/ci` for job
  selection, evidence checks and release policy. `scripts/architecture` supplies
  the dependency checks used by MSBuild.
- [NativeAOT](../docs/operations/native-publish-evidence.md#compiler-and-linker-checks), [runtime qualification](qualification/README.md)
  and [webhook benchmarks](../docs/operations/webhook-delivery.md) have their own
  prerequisites. Some comparison fixtures are pinned by hash.

Run the workflow and script checks from a checkout with Docker Compose available.

```powershell
npm ci --prefix tools/ci
./scripts/test/validate-workflows.ps1
node --test scripts/ci/*.test.mjs
```
