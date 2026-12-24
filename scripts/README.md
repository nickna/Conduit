# Conduit scripts

Run commands from the repository root in PowerShell 7. Start with the
[local stack](#start-a-local-stack), [run checks](#run-checks) against a
change or [validate repository tooling](#maintain-the-repository). For
database changes, go to the [migration guide](migrations/README.md).

## Start a local stack

Use Docker Engine 28.0.0+ and Compose 2.24.4+. Creating `.env` on Linux
or macOS requires PowerShell 7.3+. **Keep the stack private.** The development
[sign-in bypass](../docs/configuration.md#webadmin-sign-in) can expose the
backend key to anyone who can reach WebAdmin. The development overrides
publish ports on `127.0.0.1`. Startup checks the Docker server version
because [older engines can expose loopback ports to other hosts](https://docs.docker.com/engine/network/port-publishing/).

```powershell
./scripts/dev.ps1
```

[dev.ps1](dev.ps1) creates a missing `.env` from [.env.example](../.env.example)
with separate backend, Admin metrics and Grafana secrets. It preserves
existing settings. A new file uses in-memory media storage. To configure
S3 or R2 before starting, run `./scripts/dev.ps1 -InitOnly` first. See
[local models and storage](../tools/local-media/README.md) for optional profiles.
On older checkouts, configure a distinct [Admin metrics key](../docs/monitoring.md#metrics-and-tracing)
for Prometheus.

The script combines the [base](../docker-compose.yml) and
[development](../docker-compose.dev.yml) Compose files, builds the images
and waits up to ten minutes for startup, including the migrator and health
checks. Open [WebAdmin](http://localhost:3000) to configure the
[catalog](../docs/api-guides/model-catalog.md), providers and mappings.
Gateway listens on port 5000 and Admin on 5002. Ctrl+C stops Compose Watch
and leaves services running.

| Task | Command |
| --- | --- |
| Start in the background and return once healthy | `./scripts/dev.ps1 -NoWatch` |
| Inspect all containers, including the one-shot migrator | `./scripts/dev.ps1 -Status` |
| Follow Gateway logs, or omit `-LogService api` for all services | `./scripts/dev.ps1 -Logs -LogService api` |
| Rebuild WebAdmin and restart the watcher | `./scripts/dev.ps1 -WebAdmin` |
| Force a .NET rebuild with cached dependencies | `./scripts/dev.ps1 -Build` |
| Rebuild images without the Docker cache | `./scripts/dev.ps1 -Rebuild` |
| Remove containers and keep volumes | `./scripts/dev.ps1 -Down` |

**`-Clean` deletes the selected Compose project's volumes, including
PostgreSQL data, before starting again.** Confirm the project and obtain
approval before a reset. Use distinct `COMPOSE_PROJECT_NAME` values to
isolate worktree data. Separate projects still compete for the same host ports.

### Issue a local test key

Use an existing virtual key group ID in place of `1`. Confirm that Admin
on localhost port 5002 belongs to this stack. `-NewTestKey` uses
`CONDUIT_API_TO_API_BACKEND_AUTH_KEY` from the shell first, then the resolved
Compose configuration. Capture the returned one-day key privately.

```powershell
$env:CONDUIT_API_KEY = ./scripts/dev.ps1 -NewTestKey -GroupId 1
```

Use `-KeyName` for a custom label. If the request times out, check the
group's keys in Admin before issuing another.

## Run checks

Use the [.NET SDK](../global.json) and [Node.js 22](../.github/workflows/ci.yml)
with npm. The [test guide](../Tests/README.md#choose-a-suite) covers filters,
coverage and disposable PostgreSQL, Redis and Docker fixtures. Always pass
a filter with `-Integration`. An unfiltered run can call paid providers.

| Task | Command or procedure |
| --- | --- |
| Run the core suite with the default CI filter | `./scripts/test/test-dotnet.ps1` |
| Check a mocked billing class with coverage | `./scripts/test/test-dotnet.ps1 -Filter 'FullyQualifiedName~BillingDurationCompatibilityTests' -Coverage` |
| Test integration retries with a local HTTP receiver | `./scripts/test/test-dotnet.ps1 -Integration -Filter 'Component=Functions'` |
| Regenerate Wolverine handlers and check for drift | [Generate, review and verify both hosts](../docs/operations/wolverine-static-code-generation.md). Even `-Verify` rewrites the generated files. |
| Exercise cross-host messaging | [Two-host smoke test](test/wolverine-two-host-smoke.ps1) runs migrations. Use disposable PostgreSQL and Redis and supply `psql` access. |
| Rebuild both services and inspect generated request delegates | `./scripts/test/verify-rdg.ps1 -Service All` |
| Check for duplicate exception logging | [Run the exception logging guard](../docs/decisions/0005-exception-logging-ownership.md#enforcement) |
| Check project references and resolved packages | Run the [dependency graph checks](../docs/operations/aot-dependency-boundaries.md#verify-a-change) one build profile at a time. |
| Check the NativeAOT warning baseline | `./scripts/aot/aot-audit.ps1` |

Run WebAdmin checks on the host. Install dependencies on first use and
after lockfile changes. Compose Watch handles container dependencies.

```powershell
npm ci --prefix WebAdmin
npm --prefix WebAdmin run lint
npm --prefix WebAdmin run type-check
npm --prefix WebAdmin run check:api-boundary
npm --prefix WebAdmin test -- --runInBand
```

For a change to a scoped npm override, follow the
[lockfile and installation checks](../docs/operations/npm-lockfile-overrides.md).

### Check streaming locally

Run `node scripts/test/mock-provider.js` in one terminal. After the mock
reports that it is listening on `127.0.0.1:9099`, open a fresh PowerShell
session and run the [SSE probe](test/sse-soak.mjs) directly against it.

```powershell
$env:CONDUIT_BASE_URL = 'http://127.0.0.1:9099'
$env:CONDUIT_API_KEY = 'local-mock'
$env:CONDUIT_MODEL = 'ci-chat'
node scripts/test/sse-soak.mjs
```

Expect 100 requests and zero failures with the defaults. Each stream must
include a data event and `[DONE]`. This exercises the client and mock only.
Stop the mock with Ctrl+C. A live Gateway and key can incur charges.

## Maintain the repository

After editing documentation, check local script references, project paths,
npm commands, WebAdmin routes and [agentic examples](../docs/api-guides/agentic-workflows.md).

```powershell
node --test scripts/ci/script-references.test.mjs scripts/ci/agentic-examples.test.mjs
```

For workflow changes, install the locked CI tools. Use a checkout with
Docker Compose, Git history, Python and PowerShell available.

```powershell
npm ci --prefix tools/ci
./scripts/test/validate-workflows.ps1
node scripts/ci/native-sdk.mjs
node --test scripts/ci/*.test.mjs
python scripts/ci/test_test_evidence.py
```

The [workflow validator](test/validate-workflows.ps1) verifies the pinned
actionlint archive on Windows and Linux x64. On other platforms pass
`-Actionlint` with a verified executable. Keep [action revisions](ci/action-versions.json)
in sync. See the [workflow map](../.github/workflows/README.md) and
[CI validation](../docs/operations/ci-validation.md) for job selection,
failure evidence and branch protection.

| Task | Guide |
| --- | --- |
| Create or validate EF migrations | [EF tools](migrations/README.md) and [standalone migrator](../docs/operations/deployment/migration-deployment-strategy.md#run-the-migrator) |
| Investigate legacy ledger replay | Follow the [recovery runbook](../docs/operations/legacy-ledger-replay-recovery.md) before using [the approval SQL](db/approve-legacy-ledger-replay.sql). |
| Rehearse a managed upgrade and rollback | [Managed image rehearsal](ci/managed-qualification/README.md) |
| Measure managed runtime changes | [Matched workloads](qualification/README.md) and [offline analysis](qualification/README-analysis.md) |
| Publish and check native canaries | [NativeAOT evidence](../docs/operations/native-publish-evidence.md#compiler-and-linker-checks) |
| Reproduce a historical webhook measurement | [Webhook benchmark](../docs/operations/webhook-delivery.md#historical-webhook-benchmark) |
