# Admin NativeAOT feature matrix

Production Admin uses [managed .NET](../architecture/persistence.md). Inspect
`GET /health/runtime-capabilities` on each canary replica before using the
management API. The [capability response](../../Services/ConduitLLM.Admin/DTOs/AdminRuntimeCapabilitiesResponse.cs)
uses explicit snake_case names even on Admin. Check `runtime_mode` for
`native-aot`, `persistence_status` for `typed-npgsql-selected-runtime-slices`
and `signal_r_protocols` for an empty array. Compare `included_features` and
`excluded_features` with the [startup profile](../../Services/ConduitLLM.Admin/Program.Monitoring.cs).
The exported OpenAPI contract includes routes unavailable on native Admin.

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
| Wallet funding | Post funding, look up receipts, renew or pause admission, export postings and read a balance snapshot. These five routes require a dedicated funding service bearer credential and a matching wallet binding. |

For a matched but excluded `/v1/admin` endpoint the middleware returns
`501` with `application/problem+json` and code `not_implemented` before
binding the request body, running endpoint filters or resolving handlers.
For `404` or `405`, check the path and method first. The [native route map](../../Services/ConduitLLM.Admin/Program.cs)
omits pricing tools and pricing audit routes entirely. Health, metrics and
OpenAPI routes are outside this check.

## Worker coverage

Native Admin uses the typed settings cache and IP-filter repositories.
After settings writes, [check the reload](../configuration.md#global-settings-reload-requests)
on each Gateway. An Admin acknowledgment alone cannot confirm convergence.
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
and replay under `/v1/admin/webhook-deliveries`. Before replaying a delivery,
[check the original receipt](webhook-delivery.md#recovery-and-retention).
Purge still returns `501`. All other management restrictions remain in force.

To run the [webhook integration test](../../Tests/ConduitLLM.IntegrationTests/Tests/WebhookNativeRuntimeTests.cs),
build both [local native images](native-publish-evidence.md#image-build-and-source) first.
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
