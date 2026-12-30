# Configure Conduit

Conduit reads infrastructure settings at startup. Administrators can
change [providers, prices and access](concepts.md#the-core-objects)
without redeploying.

| Change | Where to set it | When to verify |
| --- | --- | --- |
| Storage, connections, service credentials and security | [Deployment environment](#deploy-time-configuration-the-environment) | After recreating the affected containers or restarting the processes with the new environment |
| Providers, mappings, prices and key access | [WebAdmin or Admin API](#runtime-configuration-in-the-admin-ui) | After the write and [cache refresh](operations/application-cache.md#mapping-and-price-changes) |
| Global settings, including chat routing | Admin API | After each replica [reloads its settings](#global-settings-reload-requests) |

For a new installation, [secure WebAdmin](#webadmin-sign-in) before
[configuring your first chat route](#configure-your-first-chat-route).

## Deploy-time configuration (the environment)

For local setup, `./scripts/dev.ps1 -InitOnly` creates a missing `.env`
from the [template](../.env.example) with fresh backend, Grafana and Admin
metrics secrets. It preserves an existing file. Keep secrets out of source
control and command output.

**Compose only passes settings wired into the service definition.** Check
the [base file](../docker-compose.yml) and [development overlay](../docker-compose.dev.yml).
For example, both APIs use fixed internal PostgreSQL and Redis addresses
in base Compose. Setting `DATABASE_URL` or `REDIS_URL` in `.env` alone
leaves those addresses unchanged. Use a Compose override to change a
literal or add a missing variable. For .NET configuration sections, replace
each `:` with `__` in environment variables.

| Setting | Base Compose | With the development overlay |
| --- | --- | --- |
| WebAdmin | Production image with Clerk enabled | Development image with [sign-in bypassed](#webadmin-sign-in) |
| `CONDUIT_CUSTOMER_MODE` if unset | `External` | `Internal` |
| Gateway `BillingAdmission__Mode` | `Enforce` | `Shadow` |
| [OTLP tracing](monitoring.md#metrics-and-tracing) | Off by default | Both APIs enable tracing and target `http://jaeger:4317` |

Choose `External` on public or paid deployments. [Gateway](../Shared/ConduitLLM.Core/Services/ProviderErrorTranslator.cs)
returns generic provider errors in HTTP responses, streams, task status,
webhooks and SignalR. `Internal` can disclose provider names, upstream
status and redacted provider messages. HTTP status codes stay the same.
Set the mode on both APIs so Admin reports it accurately in **System Info**.

In `Enforce` mode, [chat spend admission](concepts.md#how-spend-works)
can block dispatch when Gateway cannot estimate or reserve the charge.
`Shadow` records reservation failures but can still send **billable**
requests. Check the effective mode before testing a provider.

### Shared services and storage

- Set the same strong `CONDUIT_API_TO_API_BACKEND_AUTH_KEY` on Gateway,
  Admin and server-side WebAdmin. Use a separate
  [`CONDUIT_HEALTH_MONITORING_KEY`](monitoring.md#securing-the-health-endpoints)
  for external probes.
- Point both APIs and the [standalone migrator](operations/deployment/migration-deployment-strategy.md)
  at the same [PostgreSQL database](operations/postgresql-connection-configuration.md).
  Run the migrator before rolling out the APIs to prepare EF and Wolverine
  storage. Both APIs check the exact schema version for readiness. For queue
  tuning, see [messaging throughput](operations/messaging-throughput.md).
- [Redis](operations/redis-connection-configuration.md) is required for every
  Gateway. Configure Admin to share it for provider error tracking,
  rate-limit usage, ephemeral keys across replicas and cleanup budgets.
- The development template sets `CONDUIT_MEDIA_STORAGE_TYPE=InMemory`.
  Without a value, Compose selects `S3`. Use the same durable media store
  on both APIs and [separate private storage](operations/batch-rollout.md#private-storage)
  for batch files.

### WebAdmin sign-in

**Keep the [development stack](../README.md#quick-start) private.** Use
Docker Engine 28.0.0 or later for loopback isolation. The overlay publishes
the WebAdmin proxy on `127.0.0.1:3000`. With `NODE_ENV=development` and
`CLERK_AUTH_ENABLED=false`, the [local bypass](../WebAdmin/src/lib/server/site-admin-auth.ts)
can [return the backend master key](../WebAdmin/src/app/api/auth/ephemeral-master-key/route.ts)
to anyone who can reach WebAdmin. Supplying Clerk keys alone leaves it active.

For shared access, use the production image and restrict access to backing
services. Base Compose publishes several ports beyond loopback.

1. Serve WebAdmin over HTTPS with `NODE_ENV=production`,
   `CLERK_AUTH_ENABLED=true` and the [Clerk keys](../WebAdmin/README.md#environment-variables).
   Include the administrator's `siteadmin: true` public metadata in the
   session's `metadata` claim.
2. Set `CONDUIT_API_EXTERNAL_URL` and `CONDUIT_ADMIN_API_EXTERNAL_URL` to
   the HTTPS Gateway and Admin service roots reachable from the browser.
   Keep `CONDUIT_API_BASE_URL` and `CONDUIT_ADMIN_API_BASE_URL` for server calls.
3. Set `GatewayApi__AllowedOrigins__0` and `AdminApi__AllowedOrigins__0`
   to the WebAdmin origin, for example `https://admin.example.com`, without
   a trailing slash. Verify that the proxy preserves CORS headers, including
   access to `Retry-After` on both APIs, `ETag` on Admin and
   `Function-Execution-Id` on Gateway.
4. Verify that signed-out users must sign in and non-admins are denied.
   Test both API connections as a site administrator.

### Security settings in root Compose

[Compose defaults](../scripts/ci/security-compose.test.mjs) enable request
limits on both APIs and disable IP filtering and Admin IP banning. Use
`CONDUIT_CORE_` for Gateway and `CONDUIT_ADMIN_` for Admin. Set
[per-key and group limits](operations/rate-limiting.md) through Admin.
Gateway's `CONDUIT_RATE_LIMIT_FAILURE_MODE` defaults to `open` when the
limiter store cannot evaluate a request.

Behind a reverse proxy, both hosts use the socket peer as the client IP
by default. Restrict origin access to trusted proxies and configure
[forwarded headers](../Shared/ConduitLLM.Security/Options/TrustedProxyOptions.cs)
on each host. Enable `CONDUIT_TRUSTED_PROXY_ENABLED=true` and supply the
trusted IPs in `CONDUIT_TRUSTED_PROXY_KNOWN_PROXIES` or CIDR ranges in
`CONDUIT_TRUSTED_PROXY_KNOWN_NETWORKS`. Both accept comma-separated lists.
The default forward limit is one hop.

For these Admin settings, Compose chooses the first nonempty value in
the order shown. A canonical value copied from the template takes
precedence over its legacy alias.

| Suffix after `CONDUIT_ADMIN_` | Legacy suffix | Default |
| --- | --- | --- |
| `RATE_LIMIT_MAX_REQUESTS` | `RATE_LIMITING_MAX_REQUESTS` | 100 |
| `RATE_LIMIT_WINDOW_SECONDS` | `RATE_LIMITING_WINDOW_SECONDS` | 60 |
| `MAX_FAILED_AUTH_ATTEMPTS` | `FAILED_AUTH_MAX_ATTEMPTS` | 5 |
| `AUTH_BAN_DURATION_MINUTES` | `FAILED_AUTH_BAN_DURATION_MINUTES` | 30 |

### Async-task retention

[Gateway's worker](../Shared/ConduitLLM.Core/Options/AsyncTaskRetentionOptions.cs)
and [Admin cleanup](../Services/ConduitLLM.Admin/Endpoints/TasksEndpoints.cs)
operate on the same task records. Match `AsyncTaskRetention__DeleteArchivedAfter`
(`30.00:00:00`), `AsyncTaskRetention__ArchiveStaleAfter` (`7.00:00:00`) and
`AsyncTaskRetention__BatchSize` (500) on both APIs.

Gateway runs hourly and archives completed tasks after 24 hours by default.
Set `AsyncTaskRetention__Interval` and `AsyncTaskRetention__ArchiveCompletedAfter`
to change those values. `AsyncTaskRetention__Enabled=false` leaves manual
cleanup available. `POST /v1/admin/tasks/cleanup` takes the completed-task
age from `olderThanHours`. Zero selects 24 hours and negative values select
one hour.

### Scheduled media lifecycle cleanup

Admin manages media deletion separately. Start in dry-run mode and review
affected groups, quotas and storage objects. Direct CDN reads bypass recent
access tracking. Follow the [media cleanup runbook](operations/deployment/media-cleanup-configuration.md)
before enabling deletion.

### Audit queues and retention

Each managed host drains its [local audit queues](../Shared/ConduitLLM.Configuration/Services/BatchAuditQueueHostedService.cs)
during graceful shutdown. Abrupt exits can lose buffered events. Only the
leader runs shared retention. Local queues keep flushing after leadership
changes. NativeAOT profiles have separate writers and omit managed retention.

## Runtime configuration (in the Admin UI)

### Configure your first chat route

Open WebAdmin locally at `http://localhost:3000` for the isolated Quick Start
or [sign in as an administrator](#webadmin-sign-in) on a shared deployment.
This example uses one alias, `support-chat`, and a dedicated virtual key.
The [key form](../WebAdmin/src/components/virtualkeys/CreateVirtualKeyModal.tsx)
defaults to **All Models**. To limit the key to that alias, change
**Show Advanced Settings → Allowed Models** before saving. Store the issued
key securely.

1. Open **Models** and [import a chat model and its price](api-guides/model-catalog.md#first-import).
   Check the rates and units under **Model Pricing**.
2. Under **LLM Providers**, choose **Add Provider**. Configure the account
   settings and a working provider credential for the imported model.
   For Google Vertex AI, continue to **Manage Keys** to add the service account
   credential. When editing a provider, save endpoint or account changes before
   using **Test saved connection**.
3. Open **Model Mappings → Add Mapping**. Select the model, give it a client
   alias such as `support-chat`, and select the provider configuration. If the
   provider is missing, check the model's association with that provider type.
   For OpenRouter, use **Provider request options (JSON)** to set routing
   options for this mapping. Edit the mapping to change or clear those options.
4. In **Virtual Key Groups**, create a group with a positive initial balance
   or add credits to an existing group. In **Virtual Keys**, create a key
   for that group and [allow access to the alias](../WebAdmin/docs/VIRTUAL-KEY-MANAGEMENT.md#model-access).
5. [List models and send a chat request](api-guides/README.md#using-the-api)
   with the virtual key and alias. Chat can incur provider charges. Check
   **Request Logs** for the selected model and recorded usage.

A model listing alone cannot confirm access or pricing. Check
[routing and failover](routing.md) if a different provider served the request.

### Global-settings reload requests

Both APIs keep a [local snapshot](../Shared/ConduitLLM.Configuration/Services/GlobalSettingsCacheService.cs).
If the database or schema is unavailable at startup, they retain defaults
or the previous snapshot and retry with exponential backoff up to 30 seconds.
A failed refresh leaves the last complete snapshot in use.

If the initial Redis subscription fails, each replica still reads settings
from the database. It [retries the subscription](../Shared/ConduitLLM.Configuration/Services/GlobalSettingsCacheService.Subscription.cs)
and catches up after a reconnect. It subscribes before reading the database
so edits during recovery can still trigger a reload. Retries start after
one second and back off to 30 seconds. If only the database read fails, the
replica keeps the subscription and retries the read.

1. Check database connectivity and the shared Redis endpoint on each replica.
   Use the Infrastructure dashboard in Grafana for cache metrics.
2. Send `POST /v1/admin/global-settings/cache/reload` to Admin. The
   [endpoint](../Services/ConduitLLM.Admin/Endpoints/GlobalSettingsEndpoints.cs)
   returns `202 Accepted` with a `requestId`. The [Wolverine handler](../Shared/ConduitLLM.Core/Consumers/GlobalSettingsReloadHandler.cs)
   broadcasts that ID via Redis pub/sub. A handler without Redis reloads
   only its local process.
3. Verify the effective values on each replica against the database.
   Acceptance alone cannot confirm delivery. If a replica logged
   `Failed to subscribe to global settings reloads`, restore Redis connectivity
   and check for `Global settings reload subscription and snapshot recovered`.

Admin publishes separate notifications for the keys in a routing defaults
or IP filter settings edit. Notifications from the same atomic write share
a commit ID, so each process can refresh the whole snapshot with one read.
Single-key edits and messages from older hosts use the individual event ID.
During a rolling upgrade, older handlers may still request separate reloads.

Concurrent deliveries of the same reload ID share one read. If it fails,
an overlapping Redis delivery can retry the read. Each process remembers
up to 10,000 successful IDs for 24 hours. After expiry, eviction or restart,
redelivery reads fresh database values.
