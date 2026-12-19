# Webhook delivery

Use the final destination URL and deduplicate callbacks by `X-Webhook-Id`.
A receiver may accept a POST before the worker records success. A retry or
operator replay preserves the same event ID.

## Receiver HTTP contract

Each dispatch performs one POST. The HTTP client follows no redirects,
persists no cookies and leaves retries to the delivery worker.
Custom request headers and existing JSON, X-Webhook-Type, and X-Webhook-Timestamp
behavior are preserved for image/video terminal callbacks and video progress.

`Webhooks:Delivery:AttemptTimeoutSeconds` defaults to 10 (allowed 1–300).
`Webhooks:Delivery:ConnectTimeoutSeconds` defaults to 5 and must be between 1 and
the attempt timeout. Invalid options fail startup. Custom sender timeouts may be
between zero (exclusive) and 300 seconds. Caller cancellation propagates to the
worker; receiver timeouts return a distinct retryable outcome. Response-header
completion and immediate disposal avoid buffering arbitrary receiver bodies.
The response header limit is 64 KiB. Actual 2xx/other response codes are retained.
Retry-After delta-seconds and HTTP dates are returned to the delivery policy;
malformed values are ignored. Diagnostics exclude receiver reason phrases, raw
exception messages, callback URLs, and credentials.

## Delivery identity and claims

The additive `AddDurableWebhookDeliveries` migration creates indexed PostgreSQL
receipts. The existing domain `EventId` is the logical identity; it survives retry
and operator replay, while different progress occurrences have different IDs.
Receipt scope hashes that ID, the owner, and the immutable callback URL. Wolverine
envelope IDs are excluded. `X-Webhook-Id` is reserved and replaces any custom header
of the same name, case insensitively. Legacy queued messages retain their original
EventId, Timestamp, RetryCount, and NextRetryAt; new cycle fields default to zero/null.

The adapter atomically claims a record and persists a Wolverine lease-recovery
message. Concurrent workers cannot acquire an unexpired claim. Starting an actual
attempt persists its count before sending; success and scheduling are fenced by
the claim token and expiry. The saved request snapshot remains authoritative for
retries. Scheduling updates delivery state and Wolverine's scheduled inbox in one
transaction. A failed scheduling write leaves the previous claim/recovery message
intact.

## Retry policy

The consumer uses PostgreSQL claims and receipts. It returns immediately for
delivered, actively claimed, future-due, and obsolete-cycle work. It sends the
reserved X-Webhook-Id alongside the saved custom headers. A committed receipt
suppresses sends even if subsequent SignalR or circuit reporting fails.

The [delivery options](../../Shared/ConduitLLM.Core/Configuration/WebhookDeliveryOptions.cs)
under `Webhooks:Delivery` set the attempt budget and deadlines. By default,
each cycle permits up to 100 reserved attempts. Terminal callbacks have
24 hours and progress events have five minutes. Backoff starts at two seconds,
uses jitter and caps at one hour.

2xx succeeds. Network failures, receiver timeouts, 408, 429, 500, 502, 503, and 504
retry. Other statuses (including redirects, authentication failures, 501, and 505)
exhaust deliberately. Invalid URLs/JSON and oversized payloads exhaust without a
send. The legacy null-payload fallback remains compatible. Retry-After cannot
shorten the normal backoff, and all retry/deferral times are capped at the deadline.
Open circuits durably defer without consuming a send attempt. No receiver backoff
sleeps in a worker. Terminal exhaustion retains the NonRetryableMessageException
path to Wolverine error storage and the endpoint's `Retry: null` protection.

Counts are reserved immediately before the send. A crash between that write and
HTTP can consume a slot without a POST; this conservatively prevents exceeding the
budget after restart. A crash after remote acceptance and before the receipt can
redeliver. Delivery is at least once: receivers should deduplicate X-Webhook-Id.
The lease recovery envelope also protects work when a schedule/receipt write or
shutdown interrupts handling. Optional notifications never control scheduling.

## Terminal media callbacks

Gateway terminal writers lock the authoritative task, check its version and worker
lease, and commit the terminal result and Wolverine callback envelope together.
Identity derives from the task and committed execution version. Concurrent or
repeated terminal writes cannot replace an outcome or create another callback.
Callback recovery sends the saved intent without invoking a provider or spending.
Cache, SignalR, and provider-error reporting run after the authoritative commit;
their failures cannot manufacture a failed callback after completion.

Running image and video tasks preserve the destination, headers, owner and
correlation when they complete, fail or are cancelled. Pending cancellation,
timeout and indeterminate outcomes do not guarantee a callback. If the
provider outcome is unknown, [reconcile the task](indeterminate-media-tasks.md)
before considering another generation.

## Admission and circuit isolation

`GlobalConcurrency` defaults to 32 and `DestinationConcurrency` to 8. With Redis,
these are aggregate limits across instances sharing the admission namespace; a
process-local cap also applies. Without Redis (or during an outage), limits and
circuits are local: N instances can admit up to N times each configured limit.
PostgreSQL claims, receipts, and scheduled retries remain authoritative in both
modes. Optional Redis failures never remove durable work.

Destination scope is SHA-256 of the exact accepted URL, including path/query; no
URL or authentication data appears in Redis keys. Five retryable failures open the
destination circuit for 60 seconds (`CircuitFailureThreshold`, `CircuitOpenSeconds`).
Afterward `RecoveryProbes` (default 1) bounds simultaneous probes across instances.
Leases expire after attempt timeout plus 30 seconds, including after process exit.
Atomic async Redis scripts use Redis server time and generation fencing. Late or
expired results cannot close/reopen a newer circuit. Success of an ordinary older
request does not erase the open circuit. Unused Redis state expires in 30 minutes;
local destination state is pruned after 30 minutes and capped at 4096 entries.

Admission never waits for capacity. Denial durably schedules the event and returns
the worker slot, with no HTTP attempt. Per-destination capacity leaves slots for
other receivers. Capacity denial uses `CapacityDeferralMilliseconds` (default 250,
10–60000); an open circuit uses its remaining open interval. The longer
`DeferralSeconds` (default 30) applies when the bounded local destination registry
is full. Separating capacity from circuit delays keeps healthy bursts from waiting
30 seconds for a short-lived HTTP slot. Gateway scans durable scheduled work every
250 ms so short capacity deferrals are not stretched by a multi-second scheduler
cadence. This adds up to four idle scheduled-work polls per second per Gateway.

## Recovery and retention

Use the [Admin API](../api-guides/openapi-maintenance.md) with `X-Master-Key`.
All routes below require Admin's `MasterKeyPolicy`. They expose safe receipt
metadata and omit request JSON, callback URLs, custom headers, and payloads.
The receipt and dead-letter lists return `data` and `pagination`. The `limit`
parameter (default 50) bounds the records retrieved before `page` and
`pageSize` select a page. The total count describes that bounded set.
An empty page returns `data: []`.

* `GET /v1/admin/webhook-deliveries?owner=1&taskId=...&eventId=...&limit=50`
  filters by owner/task/event (maximum 100 rows).
* `GET /v1/admin/webhook-deliveries/backlog` returns retained state counts,
  reserved attempts, replay cycles, and oldest pending age.
* `GET /v1/admin/webhook-deliveries/dead-letters?limit=50` lists supported Wolverine
  error-envelope references linked to delivery records. Admin uses the configured
  Gateway durability schema (`Webhooks:GatewayDurabilitySchema`, default
  `wolverine_conduit_gateway`) through Wolverine 6.14's public persistence adapter.
  This query-only adapter never starts a Gateway listener or joins its node cluster.
* `POST /v1/admin/webhook-deliveries/{id}/replay` accepts JSON
  `{"operationId":"<new UUID>","virtualKeyId":1,"expectedCycle":0,"deadLetterId":null}`.
  Repair the receiver's configuration first; the saved URL/payload/headers remain
  immutable. Exhausted, retained records alone qualify. A fresh internal cycle and
  delivery deadline commit with the canonical outbox intent and authenticated actor
  audit. The receiver EventId stays unchanged. Repeat the same operation ID after an
  uncertain response. Concurrent calls or stale expected cycles cannot start extra
  cycles. Delivered events cannot be replayed. An optional matching dead-letter ID
  is discarded through the supported API after commit; cleanup failure is harmless.
* `POST /v1/admin/webhook-deliveries/purge?limit=100` deletes expired terminal
  receipts and replay audit in bounded batches (maximum 1000 each), plus at most 100
  expired webhook error envelopes using Wolverine's filtered discard API. Pending
  work is never purged. Run this operator command regularly; retention is eligibility
  for explicit purge, not an automatic background deletion promise.

`RetentionDays` defaults to 30 (1–365). Payloads and credentials in canonical receipt
snapshots remain until the delivery deadline plus retention; replay extends that
deadline. Audit stores actor, operation ID, cycle, time, prior attempts, and optional
error-envelope reference, with the same bounded retention. Protect database backups
and access accordingly. A master key shared by operators has actor `master-key`;
identity claims, when available, provide individual attribution. No bulk replay is
provided. Error cleanup and application replay have separate transactions; the
canonical cycle guard makes old error-envelope redelivery harmless.

## Monitoring

HTTP telemetry is sourced only from `WebhookMetricsHandler`:
`conduit_webhook_requests_total{status}`, `conduit_webhook_duration_ms{status}`, and
`conduit_webhook_active_requests`. Status labels contain numeric HTTP codes or
`error`/`cancelled`, never URL/owner/task labels. `conduit_webhook_scheduled_total`
distinguishes `admission` deferrals from `receiver_retry`. The notification service
refreshes receipt state, oldest age, replay, and reservation gauges each minute;
use max across replicas for shared-state gauges and sum rates for process HTTP
counters. Alert on growing pending age/count, exhaustion, and sustained receiver
failure rates. Reserved attempts conservatively include a crash-before-send slot;
they are explicitly distinct from measured HTTP invocations.

SignalR event names, payload shapes, and actual receiver statuses remain. Statistics
now report the authoritative retained delivery snapshot (`period: retained`), not
overlapping Redis attempt counters or fabricated no-Redis zeros. Response latency
comes from the HTTP histogram; legacy statistics response-time fields remain zero
and URL statistics empty because the receipt snapshot does not measure them.
Metrics and SignalR cannot control delivery scheduling or resend a committed success.

Webhook destination notifications are partitioned by the authenticated virtual
key and the normalized destination URL. Subscriptions and unsubscriptions derive the
positive virtual key ID from the connection; clients cannot supply another owner,
and administrator keys receive no exception to this notification boundary. Two
keys using the same destination therefore receive only their own delivery
attempts, successes, failures, retries, and circuit-breaker details. Knowing or
subscribing to another key's URL provides no access to its notifications.

Only the server notification service publishes destination events; the hub does
not expose broadcaster methods to SignalR clients. The delivery consumer passes
the durable delivery request's owner to that service. Legacy deliveries whose
owner is missing or nonpositive continue through durable delivery, recovery, and
reporting, but emit no destination notification because their recipient cannot
be authorized. Destination-specific circuit changes are sent only to the owner's
subscribed group. Aggregate statistics are separate from destination notifications.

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

Use a disposable integration environment with Docker. The tests exercise
recovery across restarts, worker contention, HTTP failures and receiver
deduplication with PostgreSQL and Wolverine.

```powershell
dotnet test Tests/ConduitLLM.Tests/ConduitLLM.Tests.csproj -m:2 --filter 'FullyQualifiedName~Webhook|FullyQualifiedName~GenerationOrchestrator|FullyQualifiedName~HybridAsyncTask|FullyQualifiedName~MediaGenerationEventContract|FullyQualifiedName~WolverineEndpointPolicy|FullyQualifiedName~MasterKeyAuthentication'
dotnet test Tests/ConduitLLM.SerializationTests/ConduitLLM.SerializationTests.csproj -m:2
dotnet test Tests/ConduitLLM.IntegrationTests/ConduitLLM.IntegrationTests.csproj -m:2 --filter 'FullyQualifiedName~Webhook|FullyQualifiedName~MediaDurable|FullyQualifiedName~MediaTerminal'
pwsh -File scripts/generate-wolverine-code.ps1 -Verify
pwsh -File scripts/aot/aot-audit.ps1
```

For NativeAOT, run the [opt-in webhook recovery tests](native-aot-admin-feature-matrix.md#opt-in-webhook-recovery-gate-qualification)
against the packaged images.

## Historical webhook benchmark

The [October 2026 experiment](https://github.com/nickna/Conduit/tree/0b5dd684fd85b0445523ff7a86f10ab599a4e475/docs/operations/webhook-validation)
compared `7b3a471d` with `0b5dd684f` on .NET 10. Its `current.json` describes
`0b5dd684f`. The [present benchmark project](../../tools/ConduitLLM.WebhookBenchmark/Program.cs)
uses a newer notification interface that the baseline lacks.

To reproduce that comparison, use PowerShell 7, Git with both commits available,
the .NET 10 SDK (10.0.400 or later in the 10.x series, originally 10.0.401)
and Docker with Linux containers. From
the repository root, export both revisions to a fresh temporary directory and
run the [original script](https://github.com/nickna/Conduit/blob/0b5dd684fd85b0445523ff7a86f10ab599a4e475/scripts/benchmarks/webhook-delivery.ps1)
there. It starts a disposable PostgreSQL 17 container with two CPUs and 2 GiB
of memory. Never substitute an application database. The benchmark migrates
the database and truncates delivery and queue tables between cases.

```powershell
$lab = Join-Path ([IO.Path]::GetTempPath()) "conduit-webhooks-$([guid]::NewGuid())"
New-Item -ItemType Directory -Path $lab | Out-Null
git archive -o "$lab/experiment.zip" 0b5dd684fd85b0445523ff7a86f10ab599a4e475
if ($LASTEXITCODE) { throw 'Could not export the experiment' }
git archive -o "$lab/baseline.zip" 7b3a471dcb9fe328f10210fcf16cb926e4b13759
if ($LASTEXITCODE) { throw 'Could not export the baseline' }
Expand-Archive "$lab/experiment.zip" "$lab/experiment"
Expand-Archive "$lab/baseline.zip" "$lab/experiment/artifacts/webhook-baseline"
pwsh -File "$lab/experiment/scripts/benchmarks/webhook-delivery.ps1"
```

Inspect `environment.json`, `baseline.json` and `current.json` in
`$lab/experiment/artifacts/webhook-benchmark`. The four cases cover healthy
and partially failing receivers with one or two Wolverine hosts in one
process, without Redis. Each observes 200 events over ten seconds after
20 warmups. Keep these results separate from current deployment measurements.
