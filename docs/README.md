# Conduit documentation

Conduit gives applications one OpenAI-compatible Gateway for multiple providers.
Operators use WebAdmin or the Admin API to manage credentials, routes, prices
and prepaid balances.

## Get started

1. [Run the local stack](../README.md#quick-start) and check [service readiness](monitoring.md#health-endpoints).
2. Learn how [providers, model aliases, virtual keys and billing groups](concepts.md)
   fit together. Check [which settings require a restart](configuration.md).
3. [Configure a billable chat route](configuration.md#configure-your-first-chat-route)
   in WebAdmin, from importing prices to funding a key group.
4. [List model aliases and send a chat request](api-guides/openapi-maintenance.md#using-the-api).
   Use [model routing](routing.md) to understand which provider served it.

## Use the APIs

The [Gateway contract](../Services/ConduitLLM.Gateway/openapi-gateway.json)
and [Admin contract](../Services/ConduitLLM.Admin/openapi-admin.json) define
the endpoints and schemas. The [API guide](api-guides/openapi-maintenance.md)
covers authentication, streaming, stateless Responses, conditional updates
and error handling.

- Migrate existing clients using the [Gateway](api-guides/gateway-contract-migration.md)
  and [Admin](api-guides/admin-contract-migration.md) guides for the 3.0 API changes.
- [Multimodal chat](api-guides/multimodal-chat.md) covers ordered content parts, file limits and capability checks.
- The [agentic workflows guide](api-guides/agentic-workflows.md) explains how to grant
  tool access, choose who executes calls and monitor the chat loop.
- [Function execution](api-guides/function-resources.md) explains discovery, idempotent retries and uncertain outcomes.
- The [batch chat guide](api-guides/batch-jobs.md) walks through uploading a file, submitting a job and retrieving results.
- [Webhook delivery](operations/webhook-delivery.md) explains callback identity, retries and receiver behavior.

## Deploy and operate

| Task | Guides |
| --- | --- |
| Connect the backing services | [PostgreSQL and pool sizing](operations/postgresql-connection-configuration.md) · [Redis](operations/redis-connection-configuration.md) |
| Deploy a release | [Versions and image tags](Versioning.md) · [Database migrations](operations/deployment/migration-deployment-strategy.md) · [Managed rollout and rollback](operations/dotnet11-managed-qualification.md#managed-rollout-and-rollback-procedure) |
| Control traffic | [Routing and failover](routing.md) · [Rate limits](operations/rate-limiting.md) |
| Monitor the system | [Health, metrics and logs](monitoring.md) · [Billing alerts](billing-alerting.md) · [Messaging throughput](operations/messaging-throughput.md) |
| Operate batch jobs | [Private storage, routing and monitoring](operations/batch-rollout.md) · [Billing and reconciliation](api-guides/batch-billing.md) |
| Manage generated media | [Durable task dispatch](operations/durable-media-dispatch.md) · [Storage cleanup and retention](operations/deployment/media-cleanup-configuration.md) |

### Troubleshoot an incident

| Symptom | Start here |
| --- | --- |
| A provider key was disabled | [Inspect errors and restore credentials](operations/provider-key-auto-disable.md) |
| Prices or settings look stale | [Check cache invalidation](operations/application-cache.md) · [Check settings reloads](configuration.md#global-settings-reload-requests) |
| A scheduled job stalls or skips a run | [Inspect PostgreSQL locks](operations/distributed-locks.md) |
| A media task has an unknown provider outcome | [Reconcile the original operation](operations/indeterminate-media-tasks.md) |
| A callback never arrived | [Inspect receipts and replay a delivery](operations/webhook-delivery.md#recovery-and-retention) |
| A request has missing usage or an open hold | [Reconcile usage and pricing](operations/indeterminate-streaming-usage.md) · [Resolve a batch job](api-guides/batch-billing.md#operator-recovery) |
| A historical debit conflicts with a pending claim | [Verify the original ledger amount](operations/legacy-ledger-replay-recovery.md) |
| A migration reports conflicting function parents | [Resolve the conflicting records](operations/function-inverse-relationship-migration.md) |
| Image promotion stopped partway through | [Recover a release](operations/ci-validation.md#release-recovery) |

## Develop and maintain Conduit

Read the [shared coding instructions](../AGENTS.md) before editing the repository.
The [decision records](decisions/README.md) explain the design choices behind
serialization, logging and pricing.
Use the [scripts guide](../scripts/README.md) for local commands and the
[test guide](../Tests/README.md) to choose a suite and its infrastructure.

- **Find the code** with the [feature ownership map](architecture/README.md),
  [dependency rules](operations/aot-dependency-boundaries.md) and
  [persistence design](architecture/persistence.md).
- **Change an API or event** using the [OpenAPI generation steps](api-guides/openapi-maintenance.md#maintaining-documentation),
  [JSON serialization rules](decisions/0004-json-source-generation-contract-inventory.md),
  [Wolverine generator](operations/wolverine-static-code-generation.md) and
  [exception logging policy](decisions/0005-exception-logging-ownership.md).
- **Change pricing** with the [pricing rules](architecture/pricing-rules.md),
  [duration precision policy](architecture/pricing-rules.md#duration-precision) and
  [pricing object ownership decision](decisions/0010-gateway-pricing-ownership.md).
- **Validate a change** with [CI checks](operations/ci-validation.md),
  [dependency reviews](operations/dependency-updates.md) and
  [npm override checks](operations/npm-lockfile-overrides.md).

### Qualify a runtime

- **Managed .NET 11** — [Release checks](operations/dotnet11-managed-qualification.md),
  [PostgreSQL compatibility](operations/dotnet11-database-compatibility.md)
  and [streaming measurements](operations/dotnet11-streaming-qualification.md).
- **NativeAOT canaries** — Check the [Gateway](operations/gateway-native-aot-feature-matrix.md)
  and [Admin](operations/native-aot-admin-feature-matrix.md) feature limits.
  Follow the [build verification](operations/native-publish-evidence.md) and
  [canary procedure](operations/native-aot-canary.md). Use the
  [EF query collector](operations/ef-semantic-query-inventory.md) to investigate persistence changes.

## Maintaining these docs

Give each topic one home and link it here. Keep instructions for repeatable
tasks and explain decisions that still constrain changes. Link to the
[environment template](../.env.example), contracts or code for details that
change with the implementation. Put plans, progress updates and investigations
in the relevant issue or PR. Keep active measurements in [evidence](../evidence/)
and cite archived material by full Git commit SHA.
