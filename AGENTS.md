# Working on Conduit

This is the single repository guide for coding assistants. Start here for every
change. Keep shared instructions here and link to the relevant technical guides
for detailed procedures. For building agents **with** Conduit, see
[agentic workflows](docs/api-guides/agentic-workflows.md).

## Before editing

1. Read the request and check `git status --short --branch`. Preserve unrelated
   edits, local settings and data. Never discard another contributor's work.
2. Use the [feature map](docs/architecture/README.md) to find the owning project,
   callers and regression tests. Check the code and current configuration before
   relying on examples. Some types retain their original namespace after moving.
3. Trace a bug to its cause and reproduce it with a focused test when practical.
   For cross-service changes, trace the write, event, next read and billing effects.
4. Challenge risky assumptions constructively. Explain the trade-offs and
   recommend an alternative when a request could cause data loss, compromise
   access controls or incur unexpected costs. Clarify decisions the code cannot resolve.

Work in small, coherent steps. Follow neighboring patterns, keep unrelated cleanup
separate and verify each behavior change. Include regression coverage for bug fixes.
Update the owning documentation when behavior, commands or prerequisites change.

## Local development and safety

Run commands from the repository root using PowerShell 7. Use the .NET SDK
selected by [global.json](global.json) and the Node version in [CI](.github/workflows/ci.yml).
See [local setup](README.md#quick-start) and the [scripts guide](scripts/README.md)
for prerequisites and service commands.

- Start the stack with `./scripts/dev.ps1`. It combines both Compose files,
  creates a missing `.env` and preserves existing settings. Use `-InitOnly`
  for setup without Docker and `-NoWatch` for background startup.
- **Keep development private.** The [Clerk bypass](docs/configuration.md#webadmin-sign-in)
  can return the backend master secret to anyone who can reach WebAdmin.
  Never expose the development stack on a shared network.
- Use `./scripts/dev.ps1 -Status` for health and `./scripts/dev.ps1 -Down` to
  stop while preserving data. **`-Clean` deletes volumes, including PostgreSQL.**
  Get explicit authorization before a destructive reset or data deletion.
  Check the Compose project name when using multiple worktrees.
- Keep secrets out of source, logs, screenshots and test output. Use mocks and
  disposable resources. [Paid provider tests](docs/operations/ci-validation.md#net-tests)
  require explicit opt-in, isolated credentials and spending, request and time limits.
- Use the host for WebAdmin checks. Compose Watch manages the development container's
  dependencies and `.next` volume. Run production builds in a separate environment.

## Where changes belong

- [Gateway](Services/ConduitLLM.Gateway/README.md) serves inference with virtual
  keys. [Admin](Services/ConduitLLM.Admin/README.md) manages providers, mappings,
  keys, pricing and policies. Keep HTTP binding, use cases and response mapping
  together in the owning feature. Keep endpoint registration explicit.
- [WebAdmin](WebAdmin/README.md) owns its [Admin](WebAdmin/docs/ADMIN_API_BOUNDARY.md)
  and [Gateway](WebAdmin/docs/GATEWAY_API_BOUNDARY.md) clients. Use generated
  wire types and existing adapters. Avoid external SDK imports and ad hoc URLs.
  Follow the [route standard](WebAdmin/docs/API_ROUTE_STANDARD.md) for server-only
  work. Authenticate before reading sensitive input or calling a backend.
  Keep persistent credentials server-side. In production, direct browser calls
  use single-use Admin keys and short-lived Gateway tokens.
- Use [provider IDs](docs/concepts.md#the-core-objects) for identity and relationships.
  Multiple instances can share a provider type. Model aliases resolve through
  mappings. Preserve [routing and failover](docs/routing.md), including the rule
  against replaying a stream after its first chunk.
- PostgreSQL holds configuration, billing and durable messages. Redis is required
  for Gateway, including single-instance deployments. Use [environment settings](docs/configuration.md)
  for deployment and Admin for runtime configuration. Use [SignalR](docs/monitoring.md#real-time-event-streams)
  for operation progress and Prometheus/Grafana for metrics.
- Respect the [dependency boundaries](docs/operations/aot-dependency-boundaries.md)
  and [allowed project references](scripts/architecture/project-edges.json).
  Keep persistence contracts in `Persistence.Abstractions`, managed EF implementations
  in `Configuration` and registration in `Persistence.Composition`. For native
  operations, follow the [typed Npgsql and parity rules](docs/architecture/persistence.md).
  Managed builds ship to production. NativeAOT builds are canaries.

## Implementation rules

- Follow [.editorconfig](.editorconfig) and existing C# conventions. Use four spaces,
  Allman braces, PascalCase public members, camelCase parameters, `_field` names,
  `I` for interfaces and `Async` for asynchronous methods. Prefer isolated xUnit
  tests named `Method_Condition_ExpectedResult`.
- Follow [WebAdmin ESLint](WebAdmin/eslint.config.mjs). Prefer typed adapters,
  type guards or schema validation for untrusted data. Avoid `any` and double
  assertions through `unknown`. Keep credentials and raw payloads out of diagnostics.
- [Log exceptions once](docs/decisions/0005-exception-logging-ownership.md) where
  the outcome is decided. Catch for recovery, translation or compensation.
  Avoid logging and rethrowing unchanged exceptions. Surface failures that
  affect persistence, access control or billing.
- Register new JSON roots and closed generic wrappers in the owning
  [source-generated context](docs/decisions/0004-json-source-generation-contract-inventory.md).
  Preserve Admin camelCase and Gateway snake_case wire formats. Change endpoint
  metadata or DTOs first, then regenerate contracts and clients together.
- Publish via `IEventBus` and consume via `IEventHandler<T>` from
  [Contracts](Shared/ConduitLLM.Contracts/Messaging/). Wolverine uses the PostgreSQL
  transport and outbox. Preserve transaction boundaries, spend ordering and
  cache invalidation. Regenerate static handlers instead of hand-editing them.
- Use PostgreSQL-compatible expand/contract migrations. Keep each migration
  compatible with the previous release. Defer drops and renames until a later
  release when deployed code no longer needs the old schema.
  Update [ConduitSchemaVersion.Current](Shared/ConduitLLM.Configuration/Data/SchemaVersionProbe.cs).
  The [standalone migrator](docs/operations/deployment/migration-deployment-strategy.md)
  owns EF migrations and Wolverine storage. Both APIs check the exact schema
  version for readiness. Test release and rollback against the migrated database.
- Protect [prepaid group balances and the append-only ledger](docs/concepts.md#how-spend-works).
  Preserve reservation, settlement, decimal precision and idempotency. Follow the
  [pricing rules](docs/architecture/pricing-rules.md) and keep [price objects](docs/decisions/0010-gateway-pricing-ownership.md)
  private to each caller. Account for usage after disconnects.
- Never blindly repeat work that may already have incurred a charge or side effect.
  Preserve the original operation identity and reconcile uncertain outcomes.
  See [function retries](docs/api-guides/function-resources.md#retrying-an-execution),
  [media recovery](docs/operations/indeterminate-media-tasks.md) and
  [streaming usage](docs/operations/indeterminate-streaming-usage.md).
  Start [media cleanup](docs/operations/deployment/media-cleanup-configuration.md) in dry-run mode.

## Verify the change

Choose the rows that apply to the behavior you changed. Start with a focused
check, then cover affected integrations. See [test prerequisites](Tests/README.md) and
[CI validation](docs/operations/ci-validation.md) for filters, infrastructure
and evidence. Avoid concurrent restores and builds in one checkout.

| Change | Checks |
| --- | --- |
| Backend | Build the affected project, e.g. `dotnet build Services/ConduitLLM.Gateway` or `dotnet build Services/ConduitLLM.Admin`. For shared changes use `dotnet build Conduit.slnx`. Run `./scripts/test/test-dotnet.ps1` with an appropriate `-Filter` or the default core suite. |
| WebAdmin | Run `npm ci --prefix WebAdmin` on first use and after lockfile changes. Run `npm --prefix WebAdmin run lint`, `npm --prefix WebAdmin run type-check`, `npm --prefix WebAdmin run check:api-boundary` and Jest with `npm --prefix WebAdmin test -- --runInBand`. Exercise changed UI flows in a browser. |
| HTTP contract | Follow [offline generation](docs/api-guides/openapi-maintenance.md#maintaining-documentation). Regenerate, validate and verify JSON and TypeScript together. Run `./scripts/test/test-dotnet.ps1 -Filter 'Component=OpenApi'`. Check changed endpoints with a local fixture, curl or Scalar at `/scalar/v1`. |
| Serialization | Run `dotnet test Tests/ConduitLLM.SerializationTests -c Debug` and `node --test scripts/ci/json-contract-policy.test.mjs`. Exercise both producer and consumer. |
| Messaging | Follow [static generation](docs/operations/wolverine-static-code-generation.md). Run `./scripts/generate-wolverine-code.ps1`, review both hosts' generated changes and run `./scripts/generate-wolverine-code.ps1 -Verify`. Test delivery across hosts when relevant. |
| Schema | Prepare the [EF tools](scripts/migrations/README.md), run `./scripts/migrations/validate-migrations.ps1 -CheckPending` and run the release migration and schema version tests against disposable PostgreSQL. |
| Billing | Run `dotnet test Tests/ConduitLLM.BillingInvariantTests -c Release` and relevant fault, persistence and replay tests from the [CI jobs](.github/workflows/ci.yml). Verify balances and charges on success, failure and retry. |
| Documentation | Check links, commands and examples. Run `node --test scripts/ci/script-references.test.mjs scripts/ci/agentic-examples.test.mjs`. Keep history and investigations in issues or PRs per the [docs policy](docs/README.md#maintaining-these-docs). |
| CI or tooling | Follow [workflow validation](scripts/README.md#maintain-the-repository). Keep reviewed action pins and the inventory synchronized. |

## Finish and collaborate

- Review the diff and run `git diff --check`. Remove temporary files you created.
  Include required generated artifacts. Never weaken a test, coverage threshold,
  security check or CI gate to obtain a passing result.
- Fix regressions before committing. Report what changed, what passed, what
  failed or could not run, and any remaining risks. Distinguish pre-existing
  failures from those introduced by the change.
- Base feature branches on `master` and target PRs to `master`. Never push directly
  to protected `master`. The `dev` branch is retired.
- Only cut a [release](docs/Versioning.md#prepare-a-release) when authorized,
  using a matching SemVer `v*` tag after `CI required` passes on that exact
  `master` push. Even a beta tag runs the production migrator.
