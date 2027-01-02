# Monitoring

Use health checks to decide where to send traffic, Prometheus and Grafana to
spot changes across replicas, and request IDs to investigate individual failures.

## Health endpoints

Probe each Gateway and Admin replica directly during deployments.

| GET on either API | What to check |
| --- | --- |
| `/health/live` | Can the process respond? Use this for restart decisions. |
| `/health/ready` | Can this replica take traffic? Gate load balancing on this check. |
| `/health` | Inspect aggregate health. Gateway excludes monitoring and performance checks here. |
| `/health/runtime-capabilities` | Verify the running profile and included or excluded features, especially on [Gateway](operations/gateway-native-aot-feature-matrix.md) and [Admin](operations/native-aot-admin-feature-matrix.md) NativeAOT canaries. |

If a replica is live but unready, keep it out of rotation. Check the
[release migration and schema version](operations/deployment/migration-deployment-strategy.md)
and Wolverine bus readiness on both hosts. The [readiness filter](../Shared/ConduitLLM.Core/Diagnostics/ReadinessChecks.cs)
includes untagged checks and those tagged `ready`.

[Gateway](../Services/ConduitLLM.Gateway/Program.Monitoring.cs) also requires
Redis, even with one replica. [Admin readiness](../Services/ConduitLLM.Admin/Program.Monitoring.cs)
can pass without Redis. To check Admin's Redis connectivity separately, inspect
[`GET /v1/admin/health-status/services`](../Services/ConduitLLM.Admin/Endpoints/HealthMonitoringEndpoints.cs)
and compare the [Redis settings](operations/redis-connection-configuration.md) on both services.

### Securing the health endpoints

The [health middleware](../Shared/ConduitLLM.Security/Middleware/HealthEndpointAuthorizationMiddleware.cs)
allows loopback and private-network probes. For an external monitor, set
`CONDUIT_HEALTH_MONITORING_KEY` in each API process and send its value in
`X-Conduit-Health-Key`. A missing or incorrect key on an external probe returns
`404`. Check the environment inside the service, since the base Compose file
doesn't forward this setting automatically.

The policy matches `/health`, `/api/health` and `/v1/admin/health-status` and
their descendants, case-insensitively. A route such as `/healthy` stays outside
the policy. Behind a reverse proxy, verify the client address each API sees.
If every request appears to come from a private proxy, the private-network
exception can also admit external probes. Review [configuration](configuration.md)
before exposing those routes.

## Metrics and tracing

The [prometheus-net registry](../Shared/ConduitLLM.Core/Extensions/PrometheusMetricsEndpointExtensions.cs)
collects native Prometheus metrics and instruments bridged from .NET meters.
Gateway serves `GET /metrics` to private-network or authenticated callers.

For Admin, use `GET /metrics` for Prometheus or OpenMetrics text. A
[private-network scraper](../Services/ConduitLLM.Admin/Security/MetricsScrapeAuthorization.cs)
can send `X-Conduit-Metrics-Key` when `AdminApi:MetricsKey` contains at least
32 characters. Compose reads `CONDUIT_ADMIN_METRICS_KEY` and mounts it as a
file for [Prometheus](../grafana/prometheus.yml). The Admin master key also
works for scrapes. The legacy JSON route `/metrics/` requires the master key.

> Operator note: metrics are recorded across two instrumentation stacks, and not every metric family
> appears in every build. Verify the series you use for alerts after deployment.

1. Query `up{job=~"conduit-api|conduit-admin"}` in Prometheus. Expect one series
   with value `1` per replica. The [bundled jobs](../grafana/prometheus.yml)
   use DNS discovery and scrape every ten seconds. Check discovery for missing
   targets and the last scrape error for targets reporting `0`.
2. If only Admin fails, check that Prometheus uses `/metrics` without a trailing
   slash and sends `X-Conduit-Metrics-Key` from a private address. Verify the
   [dedicated key](../Services/ConduitLLM.Admin/Security/MetricsScrapeAuthorization.cs)
   matches `CONDUIT_ADMIN_METRICS_KEY` in Compose and has at least 32 characters.
3. Query the underlying series for each [dashboard](../grafana/provisioning/dashboards/)
   or [billing alert](billing-alerting.md#alerts) under representative traffic.

To [enable OpenTelemetry tracing](../Shared/Hosting/HostMonitoringExtensions.cs), set
`Telemetry__TracingEnabled=true` and `Telemetry__OtlpEndpoint` to the
OTLP collector URI on each host. Incoming `/health` and `/metrics` requests are excluded.

For an individual failure, capture the response's `x-request-id`, operation ID
and UTC time. The [correlation middleware](../Shared/ConduitLLM.Core/Middleware/CorrelationIdMiddleware.cs)
prefers an incoming `x-request-id`, then trace context, and otherwise generates
an ID. Keep any provider request ID and billing reference separately for reconciliation.

## Real-time event streams

The [Gateway endpoint map](../Services/ConduitLLM.Gateway/Program.Endpoints.cs)
defines the SignalR hubs. Gateway uses a Redis backplane across replicas.
Admin maps no hubs. Use a Gateway virtual key for authenticated subscriptions.

| Gateway route | Purpose |
| --- | --- |
| `/hubs/image-generation`, `/hubs/video-generation`, `/hubs/tasks` | Watch progress for the caller's operations. After a disconnect, check the original task ID before retrying. |
| `/hubs/public/video-generation` | Subscribe with an ephemeral key. The hub checks that its virtual key owns the task. |
| `/hubs/notifications`, `/hubs/webhooks` | Receive system notifications and webhook delivery updates. |
| `/hubs/spend` | Watch spend and budget notifications. |
| `/hubs/virtual-key-management` | Follow key lifecycle and status changes. Administrator audiences and other keys require an administrator role in trusted key metadata. |

For virtual-key management, each Gateway checks local privileged connections
every five seconds with a shared five-second audit deadline. This covers
events relayed from other nodes. Demotion retains the key's own notifications.
A denied subscription or unavailable role lookup revokes privileged audiences.
If revocation times out, the connection closes. Promotion requires a fresh
authorized subscription. See the [hub tests](../Tests/ConduitLLM.Tests/Gateway/Hubs/VirtualKeyManagementHubTests.cs).

## Provider health

If traffic stops reaching a provider, check two independent conditions.

- In WebAdmin's **Provider Errors**, inspect the provider ID, key and account
  group. Repeated fatal errors can disable keys and then the provider if no
  enabled key remains. Fix credentials and permissions manually. Only keys
  disabled for insufficient balance qualify for [automatic recovery](operations/provider-key-auto-disable.md#automatic-balance-reprobe).
  If these Admin routes return `503`, verify access to Gateway's Redis store.
- Check the mapping's [circuit breaker](routing.md#failover-and-circuit-breaking).
  An open circuit can exclude a mapping even with healthy credentials.
  Provider error counts do not apply a numeric penalty to the routing score.

## Alerting, billing correctness and budgets

For pricing failures, missing charges and degraded token estimates, use the
[Grafana billing alerts and recovery steps](billing-alerting.md).

Client [spend notifications](../Services/ConduitLLM.Gateway/Features/SpendNotifications/SpendUpdatedHandler.cs)
can reflect batched updates. When the group's current balance is positive,
the [notification service](../Services/ConduitLLM.Gateway/Features/SpendNotifications/DistributedSpendNotificationService.cs)
compares total spend with that balance. The percentage doesn't measure the
share of the original deposit used. Check the [prepaid balance and reservations](concepts.md#how-spend-works)
when investigating a `402`.

## Security monitoring

Collect structured warning logs from every replica. Use violation counters
to identify spikes, then correlate the time, service, client address and key ID
with IP filtering, failed-auth bans and [Gateway rate limits](operations/rate-limiting.md).
Keep credentials and request bodies out of incident reports. There is no
SignalR security-event feed or in-memory event history.

For database IP filter denials, update alerts that used the `Reason` field
to read `ReasonCode`. A matching block produces `deny-rule` and the matching
address or CIDR in `MatchedRule`. A whitelist miss (`whitelist-miss`) or
default denial (`default-deny`) has `MatchedRule` set to `none`. Per-key
warnings also include `VirtualKeyId`. The Admin address check can still
return a rule description in `deniedReason`. Keep that text out of logs.

## Streaming in production

Disable proxy buffering and set idle timeouts long enough for pauses between
events. See the [nginx example](../nginx/gateway-sse.conf) for the standard
chat route. Apply the same streaming settings to other SSE routes you expose. Test through the deployed ingress and confirm that clients receive
incremental output and the expected [stream ending](api-guides/README.md#gateway-streaming).
Drain in-flight requests during shutdown and verify billing separately.
If usage is missing, follow [unresolved provider usage and pricing](operations/indeterminate-streaming-usage.md).
For load and slow-reader tests, see [streaming qualification](operations/dotnet11-streaming-qualification.md).
