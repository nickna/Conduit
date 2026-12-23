# Webhook delivery

If a callback is missing, [inspect the delivery receipt](#recovery-and-retention).
A receiver can accept a POST before Gateway records success.
**Deduplicate by `X-Webhook-Id` across retries and operator replays.**
Recovering a callback never requires a new provider invocation.

## Receiver HTTP contract

Provide the final destination URL. Each [HTTP attempt](../../Services/ConduitLLM.Gateway/Extensions/WebhookServicesExtensions.cs)
sends one POST without redirects or persisted cookies. The sender reads up
to 64 KiB of response headers and does not buffer the response body.
Use `X-Webhook-Type` and `X-Webhook-Timestamp` for event details.
[`X-Webhook-Id`](../../Shared/ConduitLLM.Core/Helpers/WebhookIdentity.cs)
overrides any custom header with the same name, regardless of case.

Each progress event has a separate event ID. The receipt key combines the
event ID, owning virtual key and exact callback URL. A Wolverine envelope ID
can change across deliveries.

## Retry policy

The [worker](../../Services/ConduitLLM.Gateway/Consumers/WebhookDeliveryConsumer.cs)
claims each receipt in PostgreSQL and persists a lease-recovery message.
It reserves an attempt immediately before sending. A crash can use an attempt
without sending, or cause redelivery after acceptance. The [store](../../Shared/ConduitLLM.Messaging.Wolverine/WebhookDeliveryStore.cs)
commits a scheduled retry and its receipt update in one transaction.
A committed success suppresses further sends even if notifications fail.

| Result | Action |
| --- | --- |
| HTTP 2xx | Record success. |
| Network failure, receiver timeout, HTTP 408, 429, 500, 502, 503 or 504 | Schedule a retry within the remaining budget. |
| Any other status, including redirects or authentication failures | Mark exhausted. |
| Invalid URL, invalid JSON or payload over 1 MiB | Mark exhausted without sending. A legacy JSON `null` uses the fallback error payload. |

[Delivery settings](../../Shared/ConduitLLM.Core/Configuration/WebhookDeliveryOptions.cs)
live under `Webhooks:Delivery`. Defaults allow 100 attempts per cycle,
24 hours for terminal events and five minutes for start or progress events.
The default timeout is ten seconds per attempt including a five-second
connection timeout. Invalid settings fail startup.
[Backoff](../../Shared/ConduitLLM.Core/Services/WebhookDeliveryPolicy.cs)
starts at two seconds with jitter and caps at one hour. A valid `Retry-After`
can extend the delay up to the configured cap. All delays respect the deadline.

## Admission and circuit isolation

[Admission](../../Shared/ConduitLLM.Core/Services/WebhookAdmission.cs) defaults
to 32 concurrent attempts globally and eight per exact destination URL,
including path and query. Redis shares these limits across replicas.
If distributed admission fails, each process can admit up to its local limits.
PostgreSQL still owns claims, receipts and retries.

Denial schedules another check without consuming an HTTP attempt. A busy
destination defers for `CapacityDeferralMilliseconds` (250 ms by default).
A full local registry of 4,096 destinations uses `DeferralSeconds` (30 seconds).
Five retryable failures open the circuit for 60 seconds by default, then
`RecoveryProbes` permits one probe. Leases expire after the attempt timeout
plus 30 seconds. Late results cannot reset a newer circuit.

## Terminal media callbacks

[Terminal writes](../../Shared/ConduitLLM.Messaging.Wolverine/MediaTaskTerminalWriter.cs)
commit task state and the configured callback together for running image
and video tasks that complete, fail or are cancelled. Pending cancellation,
timeout and indeterminate outcomes do not guarantee a callback. For unknown
provider outcomes [reconcile the task](indeterminate-media-tasks.md).

## Recovery and retention

Use the [Admin API](../api-guides/openapi-maintenance.md) with `X-Master-Key`.
All routes below require Admin's `MasterKeyPolicy`. They expose safe receipt
metadata and omit request JSON, callback URLs, custom headers, and payloads.
The receipt and dead-letter lists return `data` and `pagination`. The `limit`
parameter defaults to 50 and caps the result at 100 records before `page`
and `pageSize` select a page. The total describes that bounded set.

Use managed Admin for the full procedure. The [native opt-in](native-aot-admin-feature-matrix.md#opt-in-webhook-recovery-gate-qualification)
supports inspection and replay only.

### Inspect before replaying

Start with these [read operations](../../Services/ConduitLLM.Admin/Endpoints/WebhookRecoveryEndpoints.cs).

| Read | What to check |
| --- | --- |
| `GET /v1/admin/webhook-deliveries?owner=1&taskId=TASK_ID&limit=50` | Filter by any combination of `owner`, `taskId` and `eventId`. Read `id`, `virtualKeyId`, `eventId`, `state`, `cycle`, `attempts`, `statusCode`, `reason`, `nextAttemptAt` and `retainUntil` from `data`. |
| `GET /v1/admin/webhook-deliveries/backlog` | Compare pending, delivered and exhausted counts with oldest pending age, reserved attempts and replay cycles. |
| `GET /v1/admin/webhook-deliveries/dead-letters?limit=50` | Match the Wolverine `envelopeId` to a `deliveryId` if present. Check Admin's `Webhooks:GatewayDurabilitySchema` (default `wolverine_conduit_gateway`) if expected errors are missing. |

- **Pending.** Check the [next attempt and circuit state](#retry-policy).
  Active claims and future retries already have durable recovery.
- **Delivered.** Confirm processing with the receiver using `eventId`.
  Delivered events cannot be replayed.
- **Exhausted.** Check whether the receiver already processed the event.
  Repair the receiver before replay. The saved URL, payload and custom
  headers cannot be replaced.
- **No receipt.** Confirm the filters and retention window, then check
  [task state](#terminal-media-callbacks) and outgoing envelopes. Missing
  history cannot rule out prior delivery.

### Replay one exhausted receipt

Only a retained, exhausted delivery qualifies. Send
`POST /v1/admin/webhook-deliveries/{id}/replay` with `Content-Type: application/json`.
Use the **receipt ID** in the path. Copy the owner and current cycle from
the receipt and generate a new UUID for this decision.

```json
{
  "operationId": "dbc064ad-4c36-441a-b982-375d6ab67def",
  "virtualKeyId": 1,
  "expectedCycle": 0,
  "deadLetterId": null
}
```

The optional `deadLetterId` must match the original envelope and owner.
[Replay](../../Shared/ConduitLLM.Messaging.Wolverine/WebhookDeliveryStore.Recovery.cs)
commits a fresh cycle, deadline, audit and outbox message together. HTTP
200 returns `Accepted` or `AlreadyRequested` with the cycle. After an
uncertain response, resend the **same operation ID and body**. For 404
or 409, reload the receipt and verify identity and eligibility. Check for
`Delivered` and confirm the receiver applied the event once.

Discarding a matched error envelope occurs after commit. Failure there does
not undo the replay. A shared master key can appear as `master-key` in the
audit, so retain the individual operator and incident reference.

### Purge expired records

Protect the database and backups. Saved requests can contain credentials.
`RetentionDays` defaults to 30 days after the delivery deadline. A replay
extends the deadline. Expiry makes records eligible for manual purge.

After reviewing retention requirements, use managed Admin's
`POST /v1/admin/webhook-deliveries/purge?limit=100`. It permanently removes
expired terminal receipts and expired replay audits in batches of up to
1,000 each, plus up to 100 old webhook error envelopes. Pending receipts
remain. Review the returned count and backlog before another batch.

## Monitoring

- Use [HTTP metrics](../../Services/ConduitLLM.Gateway/Handlers/WebhookMetricsHandler.cs)
  for observed attempts. Sum rates of `conduit_webhook_requests_total` by
  `status` and inspect `conduit_webhook_duration_ms` and
  `conduit_webhook_active_requests`.
- Compare `conduit_webhook_scheduled_total` by `reason` (`admission` or
  `receiver_retry`). Use the maximum across replicas for [shared gauges](../../Services/ConduitLLM.Gateway/Services/WebhookDeliveryTelemetry.cs)
  such as `conduit_webhook_oldest_pending_seconds` and `conduit_webhook_records`
  by `state`. Alert on rising age, pending counts, exhaustion and sustained errors.
- [SignalR delivery notifications](../../Services/ConduitLLM.Gateway/Hubs/WebhookDeliveryHub.cs)
  use the authenticated virtual key and normalized URL. Two keys sharing a URL
  have separate subscriptions. Deliveries without a positive owner ID emit
  no destination notification. Aggregate statistics cover retained records.
  Use the HTTP histogram for latency.

## Deployment and rollback

1. Back up the database and [run the release migrator](deployment/migration-deployment-strategy.md).
   Keep the shared Wolverine transport schema and distinct Admin and Gateway
   durability schemas. Configure Admin recovery to read the Gateway schema.
2. Drain workers that predate durable receipts before starting replacements.
   A queued event's original timestamp and retry count still apply. Inspect
   exhausted events individually. A historical terminal row without a receipt
   may already have reached its receiver.
3. Test an authenticated callback against a controlled receiver. Watch
   pending age, HTTP status, exhaustion and admission deferrals before
   increasing traffic.
4. Before rollback, pause new callbacks and replays. Keep the current workers
   running until active replay cycles and the callback backlog have drained,
   including scheduled lease-recovery envelopes. Only then start older workers,
   which can ignore receipts and send duplicates. Preserve receipts, audit
   records, scheduled work, queued messages and the additive tables.

## Verification

Use [disposable integration fixtures](../../Tests/ConduitLLM.IntegrationTests/README.md)
with Docker. For handler changes [verify static generation](wolverine-static-code-generation.md).

```powershell
dotnet test Tests/ConduitLLM.SerializationTests -c Debug
dotnet test Tests/ConduitLLM.IntegrationTests -c Release --filter 'FullyQualifiedName~Webhook|FullyQualifiedName~MediaDurable|FullyQualifiedName~MediaTerminal'
```

## Historical webhook benchmark

The [archived comparison and reproduction procedure](https://github.com/nickna/Conduit/blob/a499bda6c4ea977f3f70da6522c7279480dfba99/docs/operations/webhook-delivery.md#historical-webhook-benchmark)
describe an older .NET 10 workload. Use disposable databases only. The
benchmark truncates delivery and queue tables between cases.
