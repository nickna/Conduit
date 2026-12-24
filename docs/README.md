# Conduit documentation

Applications send requests to one OpenAI-compatible Gateway. Operators use
WebAdmin or the Admin API to choose providers, set prices and fund access.

[Use the APIs](#use-the-apis) · [Deploy and operate](#deploy-and-operate) ·
[Troubleshoot an incident](#troubleshoot-an-incident) ·
[Contribute](#develop-and-maintain-conduit)

## Get started

1. [Run the local stack](../README.md#quick-start) and check [service readiness](monitoring.md#health-endpoints).
   Keep the stack private while the [development sign-in bypass](configuration.md#webadmin-sign-in) is active.
2. [Follow a chat request](concepts.md) to see how aliases, providers and prepaid groups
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

| Task | Start here |
| --- | --- |
| Locate the implementation and tests | [Feature map](architecture/README.md#feature-entry-points) · [Follow a request](architecture/README.md#follow-a-request) · [Trace a configuration change](architecture/README.md#follow-a-change) |
| Change a project boundary or database query | [Dependency rules](operations/aot-dependency-boundaries.md) · [Persistence](architecture/persistence.md) |
| Change an HTTP contract | [Regenerate OpenAPI and clients](api-guides/openapi-maintenance.md#maintaining-documentation) · [Register JSON types](decisions/0004-json-source-generation-contract-inventory.md) |
| Change an event handler | [Generate Wolverine handlers](operations/wolverine-static-code-generation.md) · [Decide where to log exceptions](decisions/0005-exception-logging-ownership.md) |
| Change billing | [Spend and reservations](concepts.md#how-spend-works) · [Pricing rules](architecture/pricing-rules.md) · [Price object ownership](decisions/0010-gateway-pricing-ownership.md) |
| Review a change | [CI checks](operations/ci-validation.md) · [Dependency reviews](operations/dependency-updates.md) · [npm overrides](operations/npm-lockfile-overrides.md) |
| Prepare a release | [Check the commit and tag](Versioning.md#prepare-a-release) · [Verify the deployed images](Versioning.md#verify-a-deployment) |

### Qualify a runtime

Use the [validation guides](operations/README.md#validate-a-change) for managed
.NET qualification, PostgreSQL compatibility and NativeAOT canaries.

## Maintaining these docs

Keep one guide per topic. Link to the [environment template](../.env.example),
API contracts or implementation for values that change with the code. Keep
repeatable procedures and decisions that still constrain changes here. Use
issues or PRs for plans and investigations, [evidence](../evidence/) for
current measurements and full commit SHAs for archived references.

When moving a section, update links to its old path and heading. Check the
examples against the current configuration and run these checks from the
repository root.

```powershell
node --test scripts/ci/script-references.test.mjs scripts/ci/agentic-examples.test.mjs
git diff --check
```
