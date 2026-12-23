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

Use the [operations guide](operations/README.md) to plan a release, set up
backing services or operate batch and media jobs. Before tagging a release,
including a beta, review [database preflight](operations/deployment/migration-deployment-strategy.md#before-tagging)
and the [managed rollout checklist](operations/dotnet11-managed-qualification.md#managed-rollout-and-rollback-procedure).

### Troubleshoot an incident

Start with [health, metrics and logs](monitoring.md) and [billing alerts](billing-alerting.md).
[Find the recovery procedure by symptom](operations/README.md#troubleshoot-an-incident)
for failed upgrades, stale prices, missing callbacks, interrupted tasks
or unresolved charges.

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

Use the [validation guides](operations/README.md#validate-a-change) for managed
.NET qualification, PostgreSQL compatibility and NativeAOT canaries.

## Maintaining these docs

Give each topic one home and link it here. Keep instructions for repeatable
tasks and explain decisions that still constrain changes. Link to the
[environment template](../.env.example), contracts or code for details that
change with the implementation. Put plans, progress updates and investigations
in the relevant issue or PR. Keep active measurements in [evidence](../evidence/)
and cite archived material by full Git commit SHA.
