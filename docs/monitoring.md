# Monitoring

*Audience: operators running Conduit in production. This doc covers how to tell the system is
healthy and how you find out when it is not. For the settings behind these surfaces, see
[Configuration](./configuration.md).*

Conduit exposes four kinds of operational signal: **health endpoints** for load balancers and
uptime checks, **metrics and traces** for dashboards, **real-time event streams** for operation
progress and management notifications, and **structured logs** for after-the-fact investigation.
Billing correctness and client budgets also have targeted alerting paths.

## Health endpoints

Both the Gateway and Admin APIs expose the standard trio:

- **`/health/live`** — process liveness. It answers "is this instance up and serving?" and stays
  healthy as long as the process can respond. Use it for restart decisions.
- **`/health/ready`** — readiness to take traffic. This is the one a load balancer should gate on:
  it checks that the database schema is current, the messaging bus is reachable, and Redis is
  healthy. Redis is required for the Gateway; Admin checks it when configured.
- **`/health`** — an aggregate view for humans and dashboards.

The distinction matters during deploys: an instance can be *live* (don't kill it) while not yet
*ready* (don't send it traffic) — for example while it waits for a migration to finish.

### Securing the health endpoints

Health endpoints reveal system state, so they are protected. Requests from **private networks**
(the usual `10.x`, `172.16–31.x`, `192.168.x`, and loopback ranges) are always allowed, so
in-cluster probes work with no configuration. **External** callers must present the health key in an
`X-Conduit-Health-Key` header; a request without it receives a **`404`** — Conduit hides the
endpoint's existence rather than returning a `401`. Point external uptime monitors (BetterStack,
Pingdom, and the like) at these endpoints with the key configured.

Health path checks are case-insensitive and match complete route segments.
`/health`, `/health/`, and `/health/ready` receive the health policy; unrelated
names such as `/healthy` and `/health-attacker-controlled` follow their normal
endpoint authentication and security checks. Configured security exclusions use
the same segment boundary: `/api` includes that root and slash descendants, while
`/api/` retains its narrower slash-and-descendants scope.

## Metrics and tracing

Conduit instruments requests, streaming, billing, caching, and more, and exports them via
**OpenTelemetry**. A **Prometheus** scrape endpoint (`/metrics`) is exposed for dashboards — itself
gated to private-network or authenticated callers — and the repo ships Grafana dashboards and alert
rules that read from it. Distributed traces export over OTLP to a target you configure.

For Admin, use `GET /metrics` for Prometheus or OpenMetrics text. A
[private-network scraper](../Services/ConduitLLM.Admin/Security/MetricsScrapeAuthorization.cs)
can send `X-Conduit-Metrics-Key` when `AdminApi:MetricsKey` contains at least
32 characters. Compose reads `CONDUIT_ADMIN_METRICS_KEY` and mounts it as a
file for [Prometheus](../grafana/prometheus.yml). The Admin master key also
works for scrapes. The legacy JSON route `/metrics/` requires the master key.

> Operator note: metrics are recorded across two instrumentation stacks, and not every metric family
> is guaranteed to reach `/metrics` in every build. After deploying, confirm your Grafana panels
> actually populate before relying on a metric for alerting — don't assume a named metric is scraped.

Every request carries a **correlation ID** (accepted from inbound `X-Correlation-ID` / `X-Request-ID`
/ tracing headers, or generated), stamped onto logs, returned on the response, and **propagated to
upstream provider calls** — so a single ID ties together the whole path of one request across
services.

## Real-time event streams

The Gateway pushes operation progress and management notifications over **SignalR** (WebSockets,
with fallback to other transports). The streams fall into two groups by audience:

- **Client-facing streams** carry the progress of a caller's own work — long-running image/video/
  task generation, spend and budget notifications, webhook-delivery outcomes — and are scoped to the
  caller's virtual key. The public video-generation hub validates an ephemeral key and checks the
  requested task's virtual-key ownership before subscribing.
- **Operator management notifications** cover virtual-key lifecycle and status changes through the
  Gateway's `/hubs/virtual-key-management` hub. Connections authenticate with Gateway virtual keys;
  administrator audiences and subscriptions to other keys require an administrator role in trusted
  key metadata.

Metrics, health-monitoring, security-monitoring, and usage-analytics hubs have been removed. Use
**Prometheus/Grafana** for metrics and dashboard alerts, the **health endpoints** for health checks,
and **structured security logs** for security-event investigation.

For horizontal scale, SignalR uses a **Redis backplane** so a client connected to any instance
receives events raised on any other. The Gateway requires Redis even in a single-node deployment.
The Admin API maps no SignalR hubs, including when it runs without Redis.

Virtual-key management connections receive administrator and foreign-key notifications only while
their trusted key metadata grants that role. Each Gateway checks its local privileged connections
every five seconds, with a shared five-second audit deadline, including connections receiving events
from other nodes through Redis. A denied management subscription revokes those audiences before
returning its error. Demotion retains the authenticated key's own lifecycle and status notifications;
promotion requires a fresh authorized subscription. Unavailable role lookups revoke access, and a
connection is closed if revocation cannot finish within its deadline.

The [Gateway endpoint map](../Services/ConduitLLM.Gateway/Program.Endpoints.cs) declares the supported
hub routes, including those for [spend notifications](../Services/ConduitLLM.Gateway/Features/SpendNotifications/).
See the corresponding feature or [shared Gateway hubs](../Services/ConduitLLM.Gateway/Hubs/)
for subscriptions and events.

## Provider health

Conduit tracks provider trouble through **error tracking**, not an up/down health probe. Errors from
each provider and key are counted and classified, and when a key (or provider) crosses a fatal
threshold it is **automatically disabled** so routing stops sending traffic to it. Recovery is
manual for invalid credentials and permissions. Keys disabled for insufficient balance enter a
delayed half-open reprobe with exponential backoff and can recover automatically. This error signal
is what [routing](./routing.md#how-candidates-are-scored) reads when it scores mappings down for an
unhealthy provider.

You review and clear provider errors from the **Provider Errors** view in WebAdmin (backed by the
Admin API). Disable and recovery events also create durable admin notifications and best-effort
live announcements. Thresholds, recovery procedures, Redis state, and reprobe troubleshooting are
covered in **[Provider key auto-disable operations](./operations/provider-key-auto-disable.md)**.

If Admin runs without Redis, its provider-error routes return **503 Service Unavailable** with a
problem response explaining that Redis is not configured. Configure Admin with the Gateway's Redis
store to inspect and manage the Gateway's recorded provider errors.

## Alerting: billing correctness and budgets

Two areas have dedicated alerting beyond the general dashboards:

- **Billing correctness** — a background **cost canary** continuously verifies that every enabled
  model mapping can be priced, and raises alerts on revenue-loss events, unexpected zero-cost
  billing, and canary staleness. This is the highest-value alerting Conduit ships; its setup,
  alert catalog, and incident response live in **[Billing correctness alerting](./billing-alerting.md)**.
- **Client budget alerts** — as a key group's balance is drawn down, Conduit emits budget
  notifications at the **50%, 80%, 90%, and 100%** thresholds over the client spend stream, so
  applications can warn users before requests start returning `402`.

## Security monitoring

The security controls from [Configuration](./configuration.md#deploy-time-configuration-the-environment)
— IP filtering, per-virtual-key rate limiting, and failed-auth banning — are enforced in the request
pipeline. The security middleware records violation counters and structured warning logs in both
the Gateway and Admin APIs. Use the metrics for aggregate trends and the logs for investigation;
collect logs from every replica centrally with the retention your operations require. There is no
SignalR security-event stream or in-memory security-event history to subscribe to or query.

## Streaming in production

Disable proxy buffering and set idle timeouts long enough for pauses between
events. See the [nginx example](../nginx/gateway-sse.conf) for the standard
chat route. Apply the same streaming settings to other SSE routes you expose. Test through the deployed ingress and confirm that clients receive
incremental output and the expected [stream ending](api-guides/README.md#gateway-streaming).
Drain in-flight requests during shutdown and verify billing separately.
If usage is missing, follow [unresolved provider usage and pricing](operations/indeterminate-streaming-usage.md).
For load and slow-reader tests, see [streaming qualification](operations/dotnet11-streaming-qualification.md).
