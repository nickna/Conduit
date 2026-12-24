# ConduitLLM Gateway API

Gateway serves OpenAI-compatible inference and Conduit extensions. Clients send
a virtual key and a model alias. Gateway selects a provider, streams or returns
the result and accounts for usage. The [Admin API](../ConduitLLM.Admin/README.md)
and [WebAdmin](../../WebAdmin/README.md) manage credentials, mappings, prices and keys.

## List models

[Start the APIs](../README.md#run-the-apis) and [check readiness](../README.md#check-readiness).
Set `$env:CONDUIT_API_KEY` to a [local test key](../../scripts/README.md#start-a-local-stack)
for an existing group.
[Listing models](Features/Discovery/ModelsEndpoints.cs) checks authentication
and reads the catalog without calling a provider.

```powershell
if (-not $env:CONDUIT_API_KEY) { throw 'Set CONDUIT_API_KEY to a local virtual key.' }
$headers = @{ Authorization = "Bearer $env:CONDUIT_API_KEY" }
$uri = 'http://localhost:5000/v1/models'
$models = Invoke-RestMethod -Uri $uri -NoProxy -MaximumRedirection 0 -Headers $headers
$models.data | Select-Object id
```

Each `id` is a model alias. For an empty list, check that the mapping, provider
and model association are enabled. Before [trying chat](../../README.md#using-with-openai-sdks),
[configure a route](../../docs/configuration.md#configure-your-first-chat-route)
and check the key's model access and group balance. Inference can incur charges.

## Authentication

Send `Authorization: Bearer <virtual-key>`. Use HTTPS outside local development.
The [extractor](Authentication/VirtualKeyExtractor.cs) checks that header first,
then `api-key`, `X-API-Key` and `X-Virtual-Key`. A comma-separated list in
`CONDUIT_CORE_VKEY_HEADERS` replaces the default headers in the order given.

[Gateway](Program.Security.cs) uses the `VirtualKey` scheme by default.
Inference routes explicitly require the `VirtualKeyAuthentication` policy.
The `Backend` scheme is for service credentials. For a `401`, check the header,
key status and token expiry. [Authorization](Program.Middleware.cs) can reject
the request before the IP checks run. Billable routes such as chat check
[balance](Endpoints/RequireBalanceEndpointFilter.cs) separately. For a `402`
with `insufficient_balance`, check the [group's available funds](../../docs/concepts.md#how-spend-works).

### Browser requests

Keep persistent keys server-side. The server calls
[`POST /v1/conduit/auth/ephemeral-key`](Endpoints/AuthEndpoints.cs) with a
virtual key. Send `Content-Type: application/json` and `{}` when you have no
metadata. PowerShell's default form content type can cause a `415` response.
Use the returned `ephemeral_key` as the browser's bearer token.
The [token](Services/EphemeralKeyService.cs) starts with `ek_` and expires
after 15 minutes. The [handler](Authentication/VirtualKeyAuthenticationHandler.cs)
resolves it to its underlying key. Configure allowed origins with
`GatewayApi__AllowedOrigins__0` and subsequent indices
[when deploying WebAdmin](../../docs/configuration.md#webadmin-sign-in).

Only `/hubs` and its descendants accept query credentials, checking
`access_token` then legacy `api_key` before headers. Redact credentials and
query strings from logs.

## Request limits

The [security service](Services/SecurityService.Core.cs) checks existing IP bans,
then IP quotas, then IP filters. For an IP-related `403`, verify the
[client address and global rules](../README.md#client-addresses-and-response-headers).
A stored boolean `IpFilter:Enabled` overrides `CONDUIT_CORE_IP_FILTERING_ENABLED`.
Without a stored value, the [Gateway default](../../Shared/ConduitLLM.Security/Options/GatewaySecurityOptions.cs)
is enabled and [Compose](../../docker-compose.yml) defaults to disabled.
When enabled, [per-key rules](Interfaces/IpFilterService.cs) can further
restrict access, even for private addresses that skip global rules. If these
rules fail to load, Gateway logs the error and allows the request through
that check.

[Gateway's IP limits](Services/SecurityService.RateLimiting.cs) use fixed windows.
Replicas share counters through [Redis](../../docs/operations/redis-connection-configuration.md)
by default. Admin has separate [IP counters](../../Shared/ConduitLLM.Security/Services/SecurityServiceBase.cs).
Setting `CONDUIT_SECURITY_USE_DISTRIBUTED_TRACKING=false` makes IP counters
local to each replica. Gateway still requires Redis, even with one instance.

By default, discovery routes share **500 requests per IP per 300 seconds**.
Requests that pass this check also count toward the general limit of
**1,000 requests per IP per 60 seconds**.

The default discovery roots are `/v1/conduit/discovery`, `/v1/models` and
`/capabilities`. Matching covers each root and its descendants, ignoring case
and an optional trailing slash. The additional per-model limit (20 per IP
per 600 seconds) requires a matching path containing `/models/{model}/capabilities/`.
`GET /v1/conduit/discovery/capabilities` counts toward the shared discovery
and general IP limits without triggering that per-model check.

Set overrides in the **Gateway process environment**. This example applies
the discovery limit only to `/v1/models` and its descendants. Indexed paths
replace the entire default list. Each must start with `/` or startup validation fails.

```dotenv
CoreApi__Security__RateLimiting__Discovery__MaxRequests=7
CoreApi__Security__RateLimiting__Discovery__WindowSeconds=60
CoreApi__Security__RateLimiting__Discovery__DiscoveryPaths__0=/v1/models
```

`CoreApi__Security__RateLimiting__Discovery__Enabled=false` leaves the general
limit active. `CONDUIT_CORE_RATE_LIMITING_ENABLED=false` disables both IP checks.
That switch, `CONDUIT_CORE_RATE_LIMIT_MAX_REQUESTS` and
`CONDUIT_CORE_RATE_LIMIT_WINDOW_SECONDS` take precedence over the corresponding
general [options](../../Shared/ConduitLLM.Security/Options/SecurityOptionsExtensions.cs).

[Key and group limits](Middleware/VirtualKeyRateLimitMiddleware.cs) run separately.
They share an [HTTP request snapshot](RateLimiting/HttpRateLimitContext.cs) with
the [token filter](RateLimiting/TokenRateLimitFilter.cs). Token reservations and
[SignalR connections](../../docs/monitoring.md#real-time-event-streams) have their own
lifetimes. For `429`, check `X-RateLimit-Scope` and honor `Retry-After`.
See [diagnosing a rejection](../../docs/operations/rate-limiting.md#diagnose-a-rejection)
for group, model, concurrency and Redis failures.

## API routes

The runtime and offline OpenAPI exporter share
[MapGatewayApiEndpoints](Endpoints/GatewayApiEndpoints.cs). Start there to
find a route, its filters and response metadata.

- [Chat](Features/Chat/ChatEndpoints.cs) applies content, balance and token
  checks to `POST /v1/chat/completions` and `POST /v1/conduit/chat/completions`.
  The latter uses endpoint metadata for extended content validation and named
  streaming events. [Responses](Features/Responses/ResponsesEndpoints.cs)
  translates stateless text requests at `POST /v1/responses` to chat.
- [Spend admission](Billing/ChatSpendAdmission.cs) estimates and reserves funds
  when configured. [Accounting](Usage/ChatProviderRouting.cs) uses the selected
  route. [Failover](../../docs/routing.md#failover-and-circuit-breaking) stops
  at the first stream chunk. After a disconnect, [check unresolved usage](../../docs/operations/indeterminate-streaming-usage.md)
  before retrying.
- [Discovery](Features/Discovery/) shares [capability definitions](../../Shared/ConduitLLM.Core/Services/DiscoveryCapabilities.cs)
  with Admin preview. [Embeddings](Endpoints/EmbeddingsEndpoints.cs) and
  [reranking](Endpoints/RerankEndpoints.cs) have separate handlers.
- [Functions](Features/Functions/) checks for [retries](../../docs/api-guides/function-resources.md#retrying-an-execution)
  before charging. The execution service claims the operation and checks its fingerprint.
- [Batches](Features/Batches/) default to disabled. Check
  [private storage and batch pricing](../../docs/operations/batch-rollout.md)
  before enabling them.
- [Images](Features/Images/), [videos](Features/Videos/) and [tasks](Features/Tasks/)
  share the [ownership check](Features/Tasks/AsyncTaskOwnership.cs).
  [Audio](Features/Audio/) handles transcription and speech.
  [Spend notifications](Features/SpendNotifications/) owns hub subscriptions and alerts.

## Development

Register scoped handlers in [AddGatewayEndpointHandlers](Endpoints/GatewayEndpointServiceCollectionExtensions.cs).
Keep route mappings explicit so the request delegate generator can inspect
them and the exporter can run without external services. After a contract
change, [regenerate and verify](../../docs/api-guides/openapi-maintenance.md#maintaining-documentation)
[`openapi-gateway.json`](openapi-gateway.json) and its clients. In `Development`,
inspect `/openapi/v1.json` or try the API at `/scalar/v1`.

From the repository root, build Gateway and check virtual keys and discovery limits.

```powershell
dotnet build Services/ConduitLLM.Gateway
dotnet test Tests/ConduitLLM.Tests --filter 'FullyQualifiedName~VirtualKeyAuthenticationHandlerTests|FullyQualifiedName~SecurityServiceDiscoveryTests'
```

### Managed runtime

Gateway reuses up to eight idle database contexts for [spend reads](../../docs/operations/dotnet11-database-compatibility.md#managed-gateway-spend-reads).
Each lookup still queries group membership and balance. Managed Release builds
keep tiered compilation and default to [`TieredPGO=false`](ConduitLLM.Gateway.csproj).
Measure sustained throughput on deployment hardware before overriding it.
Scraping `/metrics` keeps runtime counters available without enabling the
.NET 11 async profiler. See [metrics and explicit tracing](../../docs/operations/dotnet11-managed-qualification.md#metrics-on-net-11).
