# Recover a disabled provider key

When a provider has no available credentials, identify the provider **ID**,
key ID and `ProviderAccountGroup` before changing anything. Several providers
can use the same type. Re-enabling one balance-disabled key can restore
other keys on the same account and bring the provider back into service.

## Disable thresholds

The [classifier](../../Shared/ConduitLLM.Core/Models/ProviderErrorClassifier.cs)
considers the status and response body. The [disable policy](../../Shared/ConduitLLM.Core/Models/ProviderErrorModels.cs)
counts distinct requests per credential and error type. Retries of one
request count once. Rate limits, server errors, timeouts and network failures
do not by themselves trigger these thresholds.

| Classification | Threshold | Affected keys | Repair |
| --- | --- | --- | --- |
| `InvalidApiKey` (typically 401) | 2 in 60 seconds | Failing key | Rotate and verify the credential |
| `InsufficientBalance` (402 or a billing or quota 403) | 2 in 5 minutes | Failing key and enabled siblings in the same nonzero account group on that provider | Replenish balance or restore quota |
| `AccessForbidden` (other permission failures, typically 403) | 3 in 10 minutes | Failing key | Fix upstream permissions |

Group zero means independent keys. The [tracking service](../../Shared/ConduitLLM.Core/Services/ProviderErrorTrackingService.cs)
demotes disabled keys and promotes an enabled replacement when the primary
is affected. It disables the provider if no enabled key remains.

[Same-request failover](../../Shared/ConduitLLM.Providers/ProviderKeyFailoverLLMClient.cs)
can try up to two other keys. A balance failure excludes the affected
nonzero account group. Failover stops once a stream emits output.
See [routing](../routing.md#failover-and-circuit-breaking) for provider failover.

## Inspecting errors

Use WebAdmin's **Provider Errors** view for routine investigation. Key
disable/re-enable transitions also appear in the admin notification feed.
Messages include the provider, key or account group, classified error type, and
a bounded copy of the upstream error.

Use the [Admin master key](../api-guides/README.md) for these calls.

```bash
ADMIN=http://localhost:5002
read -r -p "Affected provider key ID: " KEY_ID

curl -fsS -H "X-Master-Key: $CONDUIT_API_TO_API_BACKEND_AUTH_KEY" \
  "$ADMIN/v1/admin/provider-errors/keys/$KEY_ID"
```

The [Admin routes](../../Services/ConduitLLM.Admin/Features/Providers/ProviderErrorsEndpoints.cs)
return 503 when Redis-backed error tracking is unavailable. Check the
[host Redis settings](redis-connection-configuration.md) on both services.

| GET under `/v1/admin/provider-errors` | What to inspect |
| --- | --- |
| `/keys/{keyId}` | Current disabled state, fatal history, last status and recent warnings |
| `/recent?providerId=45&keyId=123&limit=100` | Recent feed, optionally filtered by provider or key |
| `/summary` | Provider totals and disabled key IDs |
| `/stats?hours=24` | Aggregate counts over 1–168 hours |
| `/providers/{providerId}/key-errors?hours=1` | Fatal counts by key over 1–24 hours |

## Repairing and re-enabling a key

1. Fix the underlying failure. Confirm the key still belongs to the intended
   provider. Check all group members before restoring a shared account.
2. Decide whether to wait for [automatic balance recovery](#automatic-balance-reprobe)
   or restore manually. For a manual restore, supply the verified key ID and
   a reason without credentials. Admin requires both flags set to `true`.

```bash
curl -fsS -X POST \
  -H "X-Master-Key: $CONDUIT_API_TO_API_BACKEND_AUTH_KEY" \
  -H "Content-Type: application/json" \
  "$ADMIN/v1/admin/provider-errors/keys/${KEY_ID:?Set the verified provider key ID}/clear" \
  -d '{
    "reenableKey": true,
    "confirmReenable": true,
    "reason": "Credential rotated and verified"
  }'
```

3. Read back the provider and affected keys. If the original key was disabled
   for insufficient balance, siblings with the same nonzero account group and
   `InsufficientBalance` classification join the recovery. Admin
   restores the provider when its summary records an automatic disable with
   the reason `All provider keys disabled automatically`. Check operator
   intent before changing a provider without that marker.
4. Verify [cache invalidation](application-cache.md#legacy-gateway-redis-entries)
   and the [status notification](../../Services/ConduitLLM.Gateway/EventHandlers/ProviderKeyStatusNotificationHandler.cs).
   Look for `ProviderKeyReenabled` (info) or `ProviderKeyDisabled` (error).
   A group change lists the affected keys together. Live announcements
   are best effort. Check the persisted feed if WebAdmin missed one.

**Clear only.** Sending `{"reenableKey":false,"confirmReenable":false}` to
the same endpoint removes the per-key failure history, guards and disabled
membership without enabling the credential. This also removes it from
automatic recovery. The recent feed and provider totals retain history.

**Manual disable.** Send `POST /v1/admin/provider-errors/keys/{keyId}/disable`
with `Content-Type: application/json` and a JSON string such as
`"Maintenance window"`. Manual disables do not enter balance recovery.

## Automatic balance reprobe

The [Gateway worker](../../Services/ConduitLLM.Gateway/Services/ProviderKeyReprobeService.cs)
calls the upstream model-list endpoint with the disabled credential.
Only `InsufficientBalance` qualifies. Success restores the affected key
and eligible group members. An invalid-key result stops probing until
manual repair. Other failures increase the delay exponentially.

MiniMax requires manual recovery after an insufficient balance error.
Its [model list](https://platform.minimax.io/docs/api-reference/models/openai/list-models)
does not report the account balance. Verify funding for the account and
any shared keys before restoring access through Admin.

Check the [worker options](../../Services/ConduitLLM.Gateway/Options/ProviderKeyReprobeOptions.cs)
and `next_reprobe_at` when a key stays disabled. Defaults are a five-minute
scan, 50 keys per scan, one hour before the first attempt, a 24-hour
maximum delay and a ten-minute per-key lock. Set
`ProviderKeyReprobe__Enabled=false` to disable automatic probes.

## Redis state

Inspect the [Redis records](../../Shared/ConduitLLM.Core/Services/RedisErrorStore.cs)
only for diagnostics. Use Admin for repairs. PostgreSQL determines whether
the provider and credential are enabled. Changing Redis directly can leave
the database, cache and notification feed inconsistent.

| Key under `provider:errors:` | Purpose |
| --- | --- |
| `recent` | Latest 1,000 global entries |
| `key:{id}:fatal` and `key:{id}:fatal:{type}:requests` | Classification, disable time, probe schedule and distinct request IDs |
| `key:{id}:warnings` | Last 100 warnings |
| `key:{id}:disabling` and `key:{id}:reprobing` | 30-second disable guard and per-key probe lock |
| `disabled_keys` | Keys the worker scans |
| `provider:{id}:summary` and `provider:{id}:disabled_keys` | Totals, automatic disable marker and affected IDs |

Tracked fatal errors, request IDs and warnings have a 30-day expiry.
If a disabled key still receives traffic, verify persisted state and
[status event delivery](../../Services/ConduitLLM.Gateway/EventHandlers/ProviderKeyCredentialCacheInvalidationHandler.cs)
before changing another credential.
