# Admin NativeAOT feature matrix

Production Admin uses the [managed JIT runtime](../architecture/persistence.md).
For a candidate image, check `GET /health/runtime-capabilities` before using
management routes. The [runtime response](../../Services/ConduitLLM.Admin/Program.Monitoring.cs)
reports `native-aot`, `typed-npgsql-selected-runtime-slices`, no SignalR protocols
and the features enabled or excluded at startup. The OpenAPI document covers
more operations than the native host accepts.

## Management routes

The [native middleware](../../Services/ConduitLLM.Admin/Middleware/NativeAdminRuntimeProfileMiddleware.cs)
checks an exact combination of operation name, route pattern and HTTP method
after authentication, IP filtering, rate limiting and authorization.

| Area | Default native behavior |
| --- | --- |
| Global settings | List, inspect definitions, read by ID or key, create, patch, upsert by key and delete. Inspect cache statistics, reload or invalidate a key. |
| IP filters | Manage rules, inspect and update settings, check an address and list enabled or per-key rules. Conditional updates enforce version preconditions. |
| Batches | Inspect history and details, cancel jobs and download private files under `/v1/admin/batches`. |
| Authentication | Issue ephemeral master keys. The ordinary master-key and Bearer checks still apply. |

For a matched but excluded `/v1/admin` endpoint the middleware returns
`501` with `application/problem+json` and code `not_implemented` before
binding the request body, running endpoint filters or resolving handlers.
Unmatched routes and wrong methods keep their ordinary `404`/`405` behavior.
Pricing tools and pricing audit routes are omitted entirely. Health, metrics
and OpenAPI routes are outside this check.

## Worker coverage

Native Admin uses the typed settings cache and IP-filter repositories.
Settings writes trigger a cluster reload. An HTTP acknowledgment alone cannot
confirm that a particular Gateway has refreshed its local cache.
The billing-audit writer batches events and drains on graceful shutdown.
Audit reads and retention remain outside the profile.

Native Admin omits the model cost canary, startup pricing audit, pricing audit
queue, database-count metrics collector, scheduled OpenRouter metadata sync,
media storage startup guard and media cleanup scheduler. A healthy replica
cannot stand in for a managed Admin running those workers. HTTP metrics,
tracing, heartbeats, schema checks and Wolverine startup remain available.

## Verify a candidate

[Composition tests](../../Tests/ConduitLLM.Tests/HostCompositionTests.cs)
check the selected services. [Route tests](../../Tests/ConduitLLM.Tests/Admin/Middleware/NativeAdminRuntimeProfileMiddlewareTests.cs)
check security order, allowed routes and rejection before binding.
The [native process gate](gateway-native-aot-feature-matrix.md#native-process-gate)
runs Admin alongside two Gateways and checks capabilities, settings, cache
convergence, IP enforcement and ephemeral-key behavior against real dependencies.
Follow the [canary runbook](native-aot-canary.md) for image promotion requirements.

## Opt-in webhook recovery gate qualification

Set `NativeAdmin__EnableWebhookRecovery=true` in the Admin environment or
`NativeAdmin:EnableWebhookRecovery=true` in configuration **before startup**.
A configuration reload leaves the running profile unchanged. Confirm
`experimental-webhook-recovery` in `included_features`.

The experimental profile adds inspection, backlog and dead-letter reads,
and replay under `/v1/admin/webhook-deliveries`. Purge remains excluded and
returns `501`. Other management restrictions remain in force.

To run the [webhook integration test](../../Tests/ConduitLLM.IntegrationTests/Tests/WebhookNativeRuntimeTests.cs),
build both [local native images](native-aot-canary.md#image-contract) first.
Run in a disposable PowerShell session with Docker available.

```powershell
$env:CONDUIT_WEBHOOK_NATIVE_TEST = '1'
$env:CONDUIT_WEBHOOK_NATIVE_ADMIN_IMAGE = 'conduit-admin-native:local'
$env:CONDUIT_WEBHOOK_NATIVE_GATEWAY_IMAGE = 'conduit-http-native:local'
dotnet test Tests/ConduitLLM.IntegrationTests/ConduitLLM.IntegrationTests.csproj -c Release --filter 'FullyQualifiedName~WebhookNativeRuntimeTests'
```

The fixture sets the opt-in on its Admin container. Check that the test ran
without skipping. It verifies both runtimes and the Admin feature label,
then exercises valid and invalid credentials, delivery exhaustion, inspection,
dead letters and replay.
