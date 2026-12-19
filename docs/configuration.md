# Configuration

Set infrastructure and service secrets in the deployment environment.
Use WebAdmin or the Admin API for providers, credentials, pricing and access
rules. Changes to those records take effect as services refresh their caches.
See [core concepts](concepts.md) for how the records fit together.

## Deploy-time configuration (the environment)

Restart each affected service after changing its environment.
Hierarchical settings use a **double underscore** as the section separator, so a setting documented
as `Section:Sub:Value` is set as `Section__Sub__Value` in the environment.

Start with the annotated [environment template](../.env.example). In Compose,
check which settings [each service receives](../docker-compose.yml).

- **Authentication and secrets** — the single backend/master key that lets WebAdmin and internal
  services reach the Admin and Gateway APIs, and a separate key that guards the health endpoints
  (see [Monitoring](./monitoring.md#securing-the-health-endpoints)). Configure
  [WebAdmin sign-in](#webadmin-sign-in) before allowing network access.
- **Database** — set the [PostgreSQL connection](operations/postgresql-connection-configuration.md)
  on both hosts. Run the [standalone migrator](operations/deployment/migration-deployment-strategy.md)
  before rolling out the APIs. Each service checks the exact schema version for readiness.
- **Customer mode** — `CONDUIT_CUSTOMER_MODE` decides how much provider error detail customers see
  in every customer-facing emission (HTTP error responses, SSE error events, async task status,
  webhook payloads, SignalR failure events). `External` (the default) returns classified generic
  messages — a rate limit reads as "the model provider rate-limited this request" with no provider
  name, raw text, or billing/key state — and is the right mode for public or paid deployments.
  `Internal` adds the provider name, upstream HTTP status, and the redacted raw provider message
  (plus a structured `error.metadata.provider_error` object) for teams running Conduit as their own
  router. HTTP status codes are identical in both modes. Set it on **both** the Gateway and Admin
  services — the Admin only uses it to report the active mode on WebAdmin's System Information page.
- **Redis** — [configure Redis](operations/redis-connection-configuration.md) for every
  Gateway, including single-node deployments. It backs caching, rate limiting, spend
  coordination, ephemeral keys and the SignalR backplane. Admin can run without Redis
  but then cannot manage provider errors. Redis 7.4 or newer supports per-connection
  field expiration for SignalR monitoring. Set
  `SignalR__ConnectionMonitor__EnableHashFieldExpiration=false` to use periodic cleanup.
- **Messaging** — Wolverine uses PostgreSQL for internal events. See
  [messaging throughput](operations/messaging-throughput.md) for tuning.
- **Media storage** — use memory for local development or S3-compatible storage for
  durable media. [Batch files](operations/batch-rollout.md#private-storage) require
  private storage separate from public media.
- **Security** — IP filtering, rate limiting, failed-auth banning, and security headers are each
  configurable per service (the Admin and Gateway APIs have their own prefixes). One setting is easy
  to miss: correct client-IP handling behind a load balancer or CDN requires enabling **trusted-proxy
  / forwarded-headers** support — it is **off by default**, and without it IP-based rules act on the
  proxy's address, not the caller's.
- **Rate limiting** — per-key and per-group ceilings on requests, tokens and concurrency are set at
  runtime through the Admin API, not by environment variable. Two deploy-time knobs matter:
  `CONDUIT_RATE_LIMIT_FAILURE_MODE` decides whether a Redis outage admits or rejects limited traffic
  (it admits by default), and the token-reservation defaults bound what a single uncapped request
  can hold. See [Rate limiting](./operations/rate-limiting.md).
- **Observability** — metrics are exported by prometheus-net on each service's `/metrics` endpoint
  and scraped by Prometheus; dashboards and alert routing live in the Grafana stack. Distributed
  tracing is **opt-in**: it starts only when both `Telemetry:TracingEnabled=true` and an explicit
  `Telemetry:OtlpEndpoint` are set, since there is no collector in the default deployment. Covered
  in [Monitoring](./monitoring.md).

### Async-task retention

Gateway's scheduled worker and Admin's `POST /v1/admin/tasks/cleanup` act on the same task records.
Root Compose passes the following settings to both services. For other deployments, give both hosts
the same values so manual cleanup preserves the configured retention window.

| Setting | Default | Effect |
| --- | --- | --- |
| `AsyncTaskRetention__DeleteArchivedAfter` | `30.00:00:00` | Delete records archived for more than 30 days. |
| `AsyncTaskRetention__ArchiveStaleAfter` | `7.00:00:00` | Archive stale tasks after 7 days. |
| `AsyncTaskRetention__BatchSize` | `500` | Number of records per delete batch. |

Gateway runs hourly by default. Use `AsyncTaskRetention__Enabled` and `AsyncTaskRetention__Interval`
to control the schedule. The worker uses `AsyncTaskRetention__ArchiveCompletedAfter` (default 24 hours).
Manual cleanup takes its completed-task threshold from `olderThanHours`. Zero selects 24 hours
and negative values select one hour. Disabling the worker leaves manual cleanup available.

### Scheduled media lifecycle cleanup

Admin owns scheduled media deletion. Start in dry-run mode and check which
groups, objects and quotas the first run would affect. Storage costs continue
until objects are permanently purged. Direct CDN reads bypass Conduit's
recent-access tracking. Follow the [media cleanup runbook](operations/deployment/media-cleanup-configuration.md)
for approvals, recovery windows, deletion budgets and reconciliation.

### Security settings in root Compose

The root `docker-compose.yml` explicitly forwards the security settings published
in `.env.example` to `admin` and `api` (Gateway). This includes the Gateway's
aggregate security-header switch and request-limit values. Defaults match the
template: rate limiting is enabled on both APIs, IP filtering is disabled, and
Admin IP banning is disabled. Set the corresponding variables in the root `.env`
to change the intended container's configuration.

Admin's four numeric settings also accept their previously published aliases:

| Canonical suffix after `CONDUIT_ADMIN_` | Legacy suffix |
| --- | --- |
| `RATE_LIMIT_MAX_REQUESTS` | `RATE_LIMITING_MAX_REQUESTS` |
| `RATE_LIMIT_WINDOW_SECONDS` | `RATE_LIMITING_WINDOW_SECONDS` |
| `MAX_FAILED_AUTH_ATTEMPTS` | `FAILED_AUTH_MAX_ATTEMPTS` |
| `AUTH_BAN_DURATION_MINUTES` | `FAILED_AUTH_BAN_DURATION_MINUTES` |

Compose chooses a nonempty canonical value first, then a nonempty alias, then the
documented default. Remove the canonical entry when using an alias; a canonical
default copied from the template still takes precedence. To add another process
setting, include it in the intended service's `environment` map or a Compose override.

### Audit queues and retention

Each managed host buffers audit records in memory and drains its own queues
during graceful shutdown. Abrupt exits can lose buffered events. Only the
leader runs shared retention. Losing leadership stops retention while local
queues continue flushing. The NativeAOT profiles have separate writers and
exclude the managed retention workers.

## Runtime configuration (in the Admin UI)

### WebAdmin sign-in

**Keep the [Quick Start stack](../README.md#quick-start) on an isolated development host.**
Use Docker Engine 28.0.0 or later to isolate all published development ports.
The [development overlay](../docker-compose.dev.yml) selects the WebAdmin dev
image. It binds port 3000 to `127.0.0.1` and sets `NODE_ENV=development` and
`CLERK_AUTH_ENABLED=false`. WebAdmin skips sign-in and can return the backend
master key to anyone who can reach it. Supplying Clerk keys alone leaves this
[development bypass](../WebAdmin/src/lib/server/site-admin-auth.ts) active.

Base Compose uses the [production WebAdmin image](../WebAdmin/Dockerfile).
For shared access, deploy it
behind HTTPS with `NODE_ENV=production`, `CLERK_AUTH_ENABLED=true` and the
[Clerk keys](../WebAdmin/README.md#environment-variables). Include the administrator's
`siteadmin: true` public metadata in the session's `metadata` claim. Before opening
access, verify that signed-out users must sign in and that non-admins are denied.

Set `CONDUIT_API_EXTERNAL_URL` and `CONDUIT_ADMIN_API_EXTERNAL_URL` to the
HTTPS Gateway and Admin URLs the browser can reach. Keep the internal base URLs
for server calls. Set both `GatewayApi__AllowedOrigins__0` and
`AdminApi__AllowedOrigins__0` to the WebAdmin origin, for example
`https://admin.example.com`, without a trailing slash. Check that the reverse
proxy preserves CORS headers, including `Retry-After` and `Function-Execution-Id`.

### Configure your first chat route

Open WebAdmin locally at `http://localhost:3000` for the isolated Quick Start
or [sign in as an administrator](#webadmin-sign-in) on a shared deployment.

1. Open **Models** and [import a chat model and its price](api-guides/model-catalog.md#first-import).
   Check the rates and units under **Model Pricing**.
2. Under **LLM Providers**, choose **Add Provider**. Configure the account
   settings and a working provider credential for the imported model.
3. Open **Model Mappings → Add Mapping**. Select the model, give it a client
   alias such as `my-chat`, and select the provider configuration. If the
   provider is missing, check the model's association with that provider type.
4. In **Virtual Key Groups**, create a group with a positive initial balance
   or add credits to an existing group. In **Virtual Keys**, create a key
   for that group and allow access to the alias.
5. [List models and send a chat request](api-guides/openapi-maintenance.md#using-the-api)
   with the virtual key and alias. Chat can incur provider charges. Check
   **Request Logs** for the selected model and recorded usage.

Once the route works, set [rate limits](operations/rate-limiting.md) or
adjust [routing and failover](routing.md#turning-routing-off-and-configuring-it)
without redeploying.

### Global-settings reload requests

Admin and Gateway each load a complete settings snapshot at startup. If the
database or schema is unavailable, the process keeps its previous snapshot or
defaults and retries with exponential backoff up to 30 seconds. A successful
load ends background recovery. Readers keep the last complete snapshot during
reloads and after a failed refresh.

Redis pub/sub broadcasts reload IDs. Publication alone does not confirm
that every replica refreshed. Check subscription failures separately from
database load failures. A process without Redis reloads locally. If replicas
disagree, check each host's database and Redis connectivity, inspect
`GET /v1/admin/global-settings/cache/stats` and request a reload through
`POST /v1/admin/global-settings/cache/reload`. If a replica logged
`Failed to subscribe to global settings reloads` at startup, restore Redis
connectivity and restart that replica to subscribe again. Verify its effective
settings after the reload against the database and the other replicas.

Concurrent deliveries of the same ID share a result. Each process remembers
up to 10,000 successful IDs for 24 hours. Failed loads can retry. After
eviction, expiry or restart, a repeated event reloads the database instead
of applying an old value.
