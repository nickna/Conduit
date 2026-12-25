# ConduitLLM Admin API

Operators and WebAdmin use Admin to manage providers, model mappings, prices,
virtual keys, routing and media. Send inference requests to [Gateway](../ConduitLLM.Gateway/).

See [how to run the APIs](../README.md#run-the-apis), the
[configuration guide](../../docs/configuration.md), and
[API guides](../../docs/api-guides/README.md).

## Authentication

For standard management operations, send the master key in `X-Master-Key` as defined by the
[Admin contract](openapi-admin.json). Keep the permanent
`CONDUIT_API_TO_API_BACKEND_AUTH_KEY` on trusted servers. Admin falls back to
the deprecated `AdminApi__MasterKey` if the environment variable is absent.

Send just one credential. By default the [credential reader](Security/MasterKeyCredentialReader.cs)
takes the first nonblank value from `X-API-Key`, `X-Master-Key`, then
`Authorization: Bearer …`. An invalid earlier header masks later ones. To change the
primary header or the comma-separated alternatives, set
`CONDUIT_ADMIN_API_KEY_HEADER` or `CONDUIT_ADMIN_API_KEY_ALT_HEADERS`.

### Wallet service requests

The [funding policy](Security/FundingAuthentication.cs) protects only the funding
operation, receipt, postings, balance snapshot and funding health routes. Use
`Authorization: Bearer <service key>` over HTTPS from a trusted worker. Admin
rejects master keys, ephemeral keys and mixed credentials on these routes.
The funding credential grants no other management access.

Configure these values on Admin before enabling a [wallet binding](../../docs/api-guides/funding.md).

- `CONDUIT_FUNDING_SERVICE_KEY` holds an independent, randomly generated secret.
  Use 32–512 bearer token characters, for example 32 random bytes encoded as
  base64url. Keep the `emk_` prefix reserved for ephemeral Admin keys.
- `CONDUIT_FUNDING_SERVICE_ID` names the service (1–50 characters).
- `CONDUIT_FUNDING_ENVIRONMENT` names the deployment (1–100 characters).

Both identifiers are case-sensitive and accept ASCII letters, digits, dots,
hyphens and underscores. Each group needs a matching wallet binding. Missing
or invalid configuration denies access.

### Browser requests

In production, the [WebAdmin server](../../WebAdmin/docs/ADMIN_API_BOUNDARY.md)
authenticates the administrator and uses its permanent key to call
[`POST /v1/admin/auth-tokens/ephemeral-master-key`](Endpoints/AuthEndpoints.cs)
with no body. The returned `ephemeralMasterKey` starts with `emk_` and
expires after five minutes. This endpoint requires a permanent key.

Send the ephemeral key in `X-Master-Key` for one request. The
[authentication handler](Security/MasterKeyAuthenticationHandler.cs) marks it
consumed before the endpoint runs. Obtain a fresh key for each page or retry.
Check whether a write succeeded before repeating it.

**Keep local development private.** The [WebAdmin sign-in bypass](../../docs/configuration.md#webadmin-sign-in)
can return the permanent key to the browser.

## List model mappings

After [checking readiness](../README.md#check-readiness), supply the local
backend key in your PowerShell environment. This request displays only the
page metadata. An empty catalog can still return a successful response.

```powershell
if (-not $env:CONDUIT_API_TO_API_BACKEND_AUTH_KEY) { throw 'Set the local Admin key first.' }
$uri = 'http://localhost:5002/v1/admin/model-provider-mappings?page=1&pageSize=10'
$page = Invoke-RestMethod -Uri $uri -NoProxy -MaximumRedirection 0 -Headers @{
    'X-Master-Key' = $env:CONDUIT_API_TO_API_BACKEND_AUTH_KEY
}
$page.pagination
```

The contract is the source of truth for current routes, request/response shapes,
and security requirements. In **Development**, the host exposes
`/openapi/v1.json` and Scalar interactive documentation at `/scalar/v1`.
Production consumers can use the committed contract. See
[Admin client updates](../../docs/api-guides/admin-contract-migration.md)
and [OpenAPI generation and verification](../../docs/api-guides/openapi-maintenance.md).

### Reading collections

Most lists return `data` and `pagination`. Start with `page=1`, keep filters
and `pageSize` fixed and advance until `pagination.page` reaches
`pagination.totalPages`. An out-of-range page returns empty `data` and keeps
the matching `totalItems`. Check the contract for route-specific limits and
bounded arrays.

For [`GET /v1/admin/webhook-deliveries` and its `/dead-letters` route](Endpoints/WebhookRecoveryEndpoints.cs),
`limit` selects the window of records to page through (default 50, maximum
100). The totals describe that window.

## Troubleshoot access

For protected API routes the [security service](Services/SecurityService.cs)
checks the credential, then the IP ban, request limit and IP filter. Verify
the [client address](../README.md#client-addresses-and-response-headers) when
several callers behind a proxy see the same rejection.

| Status | What to check |
| --- | --- |
| `401` | Check for a missing or stale header or an expired or consumed ephemeral key. Correct it before retrying to avoid a ban. |
| `403` | Check active bans, IP filters and whether the route requires a permanent key. |
| `429` | Respect `Retry-After`. Requests from the same IP share a fixed window. |

[Host defaults](../../Shared/ConduitLLM.Security/Options/AdminSecurityOptions.cs)
differ from [root Compose settings](../../docs/configuration.md#security-settings-in-root-compose).

| Setting | Direct host | Root Compose | Default behavior when enabled |
| --- | --- | --- | --- |
| `CONDUIT_ADMIN_RATE_LIMITING_ENABLED` | Off | On | 100 requests per IP in 60 seconds |
| `CONDUIT_ADMIN_IP_BANNING_ENABLED` | On | Off | 30-minute ban after five failed authentications |
| `CONDUIT_ADMIN_IP_FILTERING_ENABLED` | Off | Off | Apply configured IP rules |

Admin can run without Redis. Point `REDIS_URL` on all replicas at Gateway's
Redis store to share ephemeral keys and read [provider errors](../../docs/monitoring.md#provider-health)
and [virtual key usage](../../docs/operations/rate-limiting.md).

Distributed tracking shares Admin IP counters and bans across replicas by
default. Without a Redis connection configured or with
`CONDUIT_SECURITY_USE_DISTRIBUTED_TRACKING=false`, counters are local to each
instance. During a Redis outage, [rate limits](../../Shared/ConduitLLM.Security/Services/FixedWindowCounter.cs)
and [ban checks](../../Shared/ConduitLLM.Security/Services/FailedAuthTracker.cs)
can fail open. Admin still rejects invalid credentials.

For [Prometheus](../../docs/monitoring.md#metrics-and-tracing), send
`X-Conduit-Metrics-Key` from a private address to exactly `GET /metrics`.
Set `AdminApi__MetricsKey` (`CONDUIT_ADMIN_METRICS_KEY` in Compose) to a
dedicated secret of at least 32 characters. `GET /metrics/` serves JSON and
requires a master key. [Health probes](../README.md#check-readiness) have
separate access checks.

## Development

Find the owning [feature](Features/) in the [architecture map](../../docs/architecture/README.md).
[Program.cs](Program.cs) maps routes. [Program.Composition.cs](Program.Composition.cs)
registers HTTP handlers for both runtime and offline OpenAPI generation.
[AdminFunctionsFeature](Features/Functions/AdminFunctionsFeature.cs) shows
how to separate HTTP registration from runtime dependencies.

From the repository root, build Admin and check key issuance and paging.

```powershell
dotnet build Services/ConduitLLM.Admin
dotnet test Tests/ConduitLLM.Tests --filter 'FullyQualifiedName~EphemeralMasterKeyIntegrationTests|FullyQualifiedName~AdminCollectionContractTests'
```

### Adding or migrating a collection endpoint

Use [AdminPageRequest](Endpoints/AdminPageRequest.cs) to normalize the page and
build the result. Filter and order the query with a unique tie-breaker, then fetch
the requested rows and the matching count. Register `PagedResult<T>` in
[AdminHttpResponseJsonContext](Serialization/AdminHttpResponseJsonContext.cs).

- Use `.Produces<PagedResult<T>>()` for a named schema with typed query parameters.
  Use `.ProducesAdminPage<T>()` to preserve an existing inline page schema.
- For a handler that still returns a full collection, `.ProducesInMemoryPage<T>()`
  installs the compatibility filter. When the query starts fetching one page,
  return a `PagedResult<T>` and switch to `.ProducesAdminPage<T>()`. Passing a
  single page of rows through the filter as a list would apply the offset twice.
- Mark a bounded bare array with `.WithMetadata(AdminCollectionResponse.FixedArray)`
  and declare its response type. Recent provider errors and the provider settings
  catalog use this form.

### Managed runtime

Managed Release builds keep tiered compilation on and default dynamic
profile-guided optimization off. [Admin measurements](../../evidence/dotnet11-qualification/dotnet11-pooled-admin.md)
show little ARM64 memory headroom. Keep Server GC enabled with its default
heap policy. Verify peak memory, first launch and sustained traffic on
the deployment hardware, especially if overriding runtime settings.

Admin uses the same [Prometheus counter filter](../../docs/operations/dotnet11-managed-qualification.md#metrics-on-net-11)
as Gateway. Scraping runtime metrics leaves async profiling available for
explicit tracing sessions.
