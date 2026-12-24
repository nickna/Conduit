# Gateway rate limits

Check the HTTP status, `error.code` and `X-RateLimit-Scope` before changing a
quota. A virtual key can have capacity while its group or a model alias is
already at its limit. Access checks and prepaid balances apply separately.

## Diagnose a rejection

| Response | Next step |
| --- | --- |
| `429` with `rate_limit_exceeded` | Identify the scope below. Honor `Retry-After` before sending more work. |
| `503` with `rate_limit_unavailable` | Gateway could not verify the limit and failed closed. Check [Redis connectivity](redis-connection-configuration.md). The retry hint is five seconds. |

| `X-RateLimit-Scope` | What to check |
| --- | --- |
| `RPM`, `RPD`, `TPM` | The key's requests per rolling minute, requests per rolling 24 hours or tokens per rolling minute |
| `concurrency` | Requests still in flight, including open streams |
| `group:RPM`, `group:RPD`, `group:TPM`, `group:concurrency` | Combined use by all keys in the group |
| Group scope ending in `:saturation` | A low-priority key reached its share of the group's capacity |
| `model:{alias}:rpm`, `model:{alias}:tpm` | The alias sent by the client, including any matching prefix rule |
| `discovery`, `model-capability` | Separate [security limits](../../Services/ConduitLLM.Gateway/Services/SecurityService.RateLimiting.cs) by IP |

The [HTTP headers](../../Shared/ConduitLLM.Core/Utilities/RateLimitResponseContract.cs)
report `X-RateLimit-Limit`, `X-RateLimit-Remaining` and `X-RateLimit-Reset`
(Unix seconds) for one scope. Allowed requests can also carry these headers.
A later check can replace an earlier scope. A 429 includes `Retry-After` in
seconds, rounded up. Other requests can consume newly available capacity.
For concurrency the wait is an estimate because requests finish at different
times.

Model scopes preserve the alias spelling sent by the caller. In the header,
Gateway percent-encodes the UTF-8 bytes of non-ASCII and control characters.
For example, `Straße` can appear as `model:Stra%C3%9Fe:rpm` in the header
and `model:Straße:rpm` in the 429 message.

Use the [Admin usage endpoint](../../Services/ConduitLLM.Admin/Features/VirtualKeys/VirtualKeysEndpoints.RateLimitUsage.cs)
at `GET /v1/admin/virtual-keys/{id}/rate-limit-usage` to compare key and group
limits with current counts. `requestsToday` covers the last 24 hours. Group
counts are absent when no group ceilings apply. If `unavailable` is true, Admin
has no shared limiter configured and the counts are not measurements.
Check alias limits on the key itself.

## Configure keys and groups

Set `rateLimitRpm`, `rateLimitRpd`, `rateLimitTpm` and `maxParallelRequests`
through Admin or WebAdmin. A blank field leaves that dimension unlimited
at that scope. On a key, `modelRateLimits` adds per-alias limits. For example,
adapt this fragment to aliases configured on your deployment.

```json
{
  "modelRateLimits": {
    "chat-mini": { "rpm": 1000, "tpm": 200000 },
    "chat-*": { "rpm": 100 }
  }
}
```

[Admin](../../Services/ConduitLLM.Admin/Features/VirtualKeys/AdminVirtualKeyService.ModelRateLimits.cs)
rejects unknown aliases, unmatched prefixes and duplicate rules under the
[routing alias comparison](../../scripts/migrations/README.md#check-model-mapping-aliases-before-upgrading).
An exact alias and a prefix with the same stem can coexist. A PATCH can
update or remove a rule by an equivalent spelling if it identifies one rule.

An [exact rule](../../Shared/ConduitLLM.Core/Services/ModelRateLimitPolicy.cs)
wins, followed by the longest matching prefix. On one key, `chat-mini` and
`CHAT-MINI` share the first rule's RPM and TPM windows across all provider
routes. Each other matching alias has its own 100 RPM window. Key and group
limits still apply.

Gateway compares ASCII names locally. If the alias or any rule contains
non-ASCII characters, Gateway obtains all uppercase spellings in one
PostgreSQL query using the ICU root locale (`und-x-icu`). For example,
`Straße` and `STRASSE` share counters. If this lookup fails, Gateway
returns 503 before reserving model or token capacity, even when Redis
checks are configured to fail open.

`rateLimitPriority` controls how much of a shared group ceiling the key may
use. Normal (`1` or null) and high (`2`) use the full ceiling. Low (`0`)
uses `floor(groupLimit × threshold)` against the same shared usage for
each group dimension. With the default threshold, a group at 80 of 100 RPM
rejects low-priority calls but leaves 20 requests for other keys. A ceiling
of one rounds down to zero for low priority. The key's own limits stay intact.

### Upgrading per-model limits

Before upgrading from case-sensitive counters, check PostgreSQL for existing collisions.
This read-only query lists virtual key IDs and conflicting spellings. Keeping the trailing
`*` in the comparison separates prefix rules from exact rules.

```sql
SELECT k."Id" AS virtual_key_id, array_agg(r.pattern ORDER BY r.pattern COLLATE "C") AS spellings
FROM "VirtualKeys" k
CROSS JOIN LATERAL jsonb_object_keys(
    CASE WHEN jsonb_typeof(k."ModelRateLimits") = 'object' THEN k."ModelRateLimits" ELSE '{}'::jsonb END
) AS r(pattern)
GROUP BY k."Id", upper(r.pattern COLLATE "und-x-icu") COLLATE "C"
HAVING count(*) > 1;
```

After upgrading Admin, use one [conditional PATCH](../api-guides/admin-contract-migration.md#update-a-resource) per affected key
to set the intended ceilings on one spelling and remove the others by setting their original
`modelRateLimits` members to `null`. Repeat the query to verify the repair. Until then, the
upgraded Gateway takes the lowest positive RPM and the lowest positive TPM independently
across equivalent rules.

Gateway reuses the Redis windows for lowercase ASCII aliases. Other spellings may have
separate windows on older replicas, so mixed versions can undercount usage. To keep limits
strict during upgrade or rollback, pause new requests for affected keys across all replicas.
Wait at least 60 seconds after the last admission on the outgoing version and resume only
when every serving replica runs the target version. Let in-flight requests finish so TPM
reconciliation uses the windows recorded at admission. Leave Redis keys in place to expire
naturally.

## How Gateway counts a request

Gateway checks capacity in stages. **A later denial can still consume an
earlier request slot in a rolling window.**

1. [Virtual key middleware](../../Services/ConduitLLM.Gateway/Middleware/VirtualKeyRateLimitMiddleware.cs)
   checks key and group RPM and RPD together in one atomic operation.
   A denial here consumes none of those windows.
2. Gateway then [acquires concurrency slots](../../Services/ConduitLLM.Gateway/RateLimiting/ConcurrencyRateLimitService.cs)
   for the HTTP request. Completion, failure or disconnect releases them.
   An asynchronous job occupies a slot only during submission. Set the slot
   lifetime above the longest legitimate stream so a live slot cannot expire.
3. After binding chat, Responses or embedding input, the [endpoint filter](../../Services/ConduitLLM.Gateway/RateLimiting/TokenRateLimitFilter.cs)
   checks model RPM and all applicable TPM windows together. A model RPM rule
   alone needs no token count. These checks do not cover image, video or audio
   requests.

The [estimator](../../Services/ConduitLLM.Gateway/RateLimiting/RequestTokenEstimator.cs)
adds a completion budget to the prompt. Chat uses `max_completion_tokens`
before `max_tokens`. Responses counts the translated input, including
`instructions`, and uses `max_output_tokens`. Embeddings count input only.
The [reservation](../../Services/ConduitLLM.Gateway/RateLimiting/TokenRateLimitService.cs)
uses at least one token and caps the estimate at the tightest positive
ceiling. An oversized estimate can therefore fill an empty window.
Reconciliation adjusts each token window to actual usage. Without
reconciliation the estimate ages out after one minute.

[SignalR](../../Services/ConduitLLM.Gateway/Authentication/VirtualKeySignalRRateLimitFilter.cs)
checks method invocations against per-key RPM and RPD. Connections have a
separate `MaxConnectionsPerVirtualKey` ceiling.

## Deployment settings and monitoring

Gateway requires Redis. For virtual-key HTTP checks, `open` admits work
when the store cannot evaluate a limit. `closed` rejects that work with 503.
A request with no applicable limits skips the limiter store.

| [Gateway setting](../../Services/ConduitLLM.Gateway/Extensions/RateLimitingServicesExtensions.cs) | [Default](../../Shared/ConduitLLM.Persistence.Abstractions/Configuration/Options/RateLimitOptions.cs) | Purpose |
| --- | --- | --- |
| `CONDUIT_RATE_LIMIT_FAILURE_MODE` | `open` | Choose `open` or `closed` for degraded checks |
| `CONDUIT_RATE_LIMIT_SATURATION_THRESHOLD` | `0.8` | Low-priority fraction above zero and up to one. Set to `1` to disable shedding |
| `RateLimiting__FailureDebounceSeconds` | 10 | Suppress repeated warnings |
| `RateLimiting__DefaultCompletionTokenBudget` | 1024 | Completion estimate without a declared ceiling |
| `RateLimiting__MaxCompletionTokenReservation` | 32768 | Cap on the completion part of the estimate |
| `RateLimiting__ConcurrencySlotTtlSeconds` | 900 | Expire abandoned slots |
| `RateLimiting__ConcurrencyRetryAfterSeconds` | 1 | Retry hint when all slots are occupied |

Alert on `conduit_gateway_rate_limit_degraded_total` by `scope` and `mode`.
Check `conduit_gateway_rate_limit_errors_total` for aggregate errors and
`conduit_gateway_rate_limit_decisions_total` by `outcome` and `scope` for
sustained rejections. These [counters](../../Services/ConduitLLM.Gateway/Metrics/GatewayRateLimitMetrics.cs)
measure checks. A request can trigger more than one.
