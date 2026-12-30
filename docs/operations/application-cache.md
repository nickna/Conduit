# Shared application cache

If a price, mapping or discovery result looks stale, start with the record in
Admin. Then check the reader that serves the affected request. **Never flush
shared Redis to refresh a price.** Virtual keys, provider errors, tasks and
spend tracking use separate stores in the same deployment.

## Mapping and price changes

1. Confirm the provider ID, alias, mapping, price association and effective
   times. A price in the Admin catalog can be inactive or scheduled.
   A concurrent mapping or price update can return HTTP 409. Read the current
   record and reapply the intended change. Mapping PATCH preserves omitted
   fields and removes a nested option when set to `null`.
2. Trace the [Admin write and Gateway read](../architecture/README.md#follow-a-change).
   With PostgreSQL messaging, [the outbox](../../Shared/ConduitLLM.Messaging.Wolverine/ModelCatalogOutbox.cs)
   commits the price, links and `ModelCostChanged` together. A failed outbox
   write rolls back the edit. If the edit committed, check pending delivery
   and the [Gateway queue](messaging-throughput.md) before repeating the write.
   In-memory messaging offers best-effort delivery only.
3. Check the [Gateway handler](../../Services/ConduitLLM.Gateway/Consumers/ModelCostCacheInvalidationHandler.cs).
   It expires prices, mappings, discovery and affected pricing rules before
   queuing legacy Redis cleanup. A [mapping change](../../Services/ConduitLLM.Gateway/Consumers/ModelMappingCacheInvalidationHandler.cs)
   expires routing and discovery. Check retries on the affected hosts.
4. Repeat the same read through a warmed Gateway. Check the selected mapping
   and effective price separately. The [routing reader](../../Shared/ConduitLLM.Configuration/ModelProviderMappingReader.cs)
   selects enabled routes by priority and ID for a single alias. A candidate
   list can still contain disabled rows. The cache keeps alias, candidate,
   ID and catalog lookups separate under `mappings:v2`.

[Managed billing](../../Shared/ConduitLLM.Core/Services/FusionModelCostReader.cs)
caches an active price by ID or exact model identifier for up to 12 hours
by default. A missing price lasts at most one minute. Both refresh by the
next scheduled transition, even without an edit. Prices apply at the effective
instant and stop at expiry. Priced discovery also checks its own deadline.
A configured zero rate is valid. Missing prices can require
[reconciliation](indeterminate-streaming-usage.md).

Managed scheduled reads use `schedule-v1:`. Readers without schedule data
load identifiers directly and cache only successful ID lookups. NativeAOT
scalar prices and complete price graphs have separate keys. See
[price ownership](../decisions/0010-gateway-pricing-ownership.md) and
[pricing rules](../architecture/pricing-rules.md).

## Function prices

[Function prices](../../Shared/ConduitLLM.Functions/Utilities/FunctionCostCache.cs)
share application Redis storage and its environment prefix. They have their
own `FunctionCost:Generation:v1` marker and `FunctionCost:v2:` entries.
Changing the `Functions` discovery policy leaves this cache independent.

Each read checks the marker before using local (15 minutes) or distributed
(one hour) prices. A failed marker read bypasses both tiers. A missing
configuration price stays uncached. Admin edits and explicit clears rotate
the marker. Failed clears surface an error. Without Redis, Admin clears only
local prices.

When moving from `conduit:` and `conduit-tasks:` prefixes, pause function
price edits until both hosts are upgraded. Use the upgraded Admin's
[`POST /v1/admin/function-costs/cache/clear`](../../Services/ConduitLLM.Admin/Features/Functions/FunctionCostsEndpoints.cs)
before resuming edits. Older Gateways cannot see this clear. Let old payloads
expire and restart readers with cold local caches before rollback.

## Gateway IP filter changes

Admin publishes `IpFilterChanged` after a rule edit. One competing
[Gateway consumer](../../Services/ConduitLLM.Gateway/Consumers/IpFilterCacheInvalidationHandler.cs)
rotates the shared `generation:ip-filters` token and notifies the other
Gateways through the Redis backplane. Each [Gateway](../../Services/ConduitLLM.Gateway/Interfaces/IpFilterService.cs)
keeps the global and per-key rule lists in memory for up to five minutes.
Only the generation token is shared. A check that sees a new token loads
the current rules from PostgreSQL. An overlapping load retries once if
it observes an edit. If Redis cannot confirm the token, checks use the
database directly. The [policy switches](../configuration.md#global-settings-reload-requests)
reload separately.

During a rolling upgrade, older consumers still clear only their own lists.
Verify the same address and key on each Gateway after the rollout. Account
for the five-minute lifetime of any rule lists cached before the upgrade.

## Configuration and upgrade

Use the same [Redis database](redis-connection-configuration.md) and
`ApplicationCache:Environment` for all cooperating hosts. Isolate deployments.
The environment defaults to the host environment and is lowercased. Use
1–64 ASCII letters, digits, underscores or hyphens. The [shared cache](../../Shared/ConduitLLM.Persistence.Composition/Extensions/ApplicationCacheExtensions.cs)
uses `conduit:app-cache:{environment}:v1:`. Admin without Redis uses a
process-local cache. Gateway requires Redis.

[Options](../../Shared/ConduitLLM.Core/Caching/ApplicationCacheOptions.cs)
use `ApplicationCache:Domains:{domain}`. For example, these environment
variables cap function discovery at six hours and cache mappings for ten
minutes.

```text
ApplicationCache__Environment=production
ApplicationCache__Domains__Functions__MaximumDuration=06:00:00
ApplicationCache__Domains__Mappings__Duration=00:10:00
```

| Domain | Default and overrides | Former region |
| --- | --- | --- |
| `Discovery` | `Discovery:CacheDurationMinutes` defaults to 360. Explicit domain `Duration` wins. `Discovery:EnableCaching=false` bypasses caching. | `ModelDiscovery` |
| `Functions` | Minimum participating `CacheTtlMinutes` or request override. No TTL means no write. Set only `MaximumDuration` as a cap. | `FunctionDiscovery` |
| `Mappings` | Ten minutes | `ModelMetadata` |
| `Costs` | Twelve hours for an active price, subject to schedule | `ModelCosts` |
| `PricingRules` | Fifteen minutes. [Rules](../../Shared/ConduitLLM.Core/Services/FusionPricingRulesService.cs) use cost ID and configuration hash. Invalid JSON stays uncached. | `PricingRules` |

[Function discovery](../../Shared/ConduitLLM.Core/Services/FusionFunctionDiscoveryCacheService.cs)
also checks `Functions.DiscoveryCacheEnabled` on each access. Only `true`,
`1`, `yes` or `enabled` permits caching. A missing or failed lookup bypasses
the cache. Cancellation propagates.

- Remove `CacheManager` and `ApplicationCache:Implementations` before upgrade.
  Startup rejects either section. Transfer region `Enabled` and `MaxTTL` to
  domain `Enabled` and `MaximumDuration`. Move cost and rule `DefaultTTL`
  overrides to `Duration`. Old priority and eviction settings have no equivalent.
- Domain durations and caps must be positive and within the global
  `MaximumDuration` (seven days by default, 12 hours to 30 days allowed).
  Local cache (L1) `LocalDuration` defaults to five seconds and permits
  positive values up to five seconds. Mappings, costs and rules cap L1 at
  100 ms. Distributed cache (L2) reads use `DistributedReadTimeout`,
  250 ms by default and at most one second.
- To bypass a domain, set its `Enabled` to `false` on every serving process
  and restart. Reads and writes bypass the cache. Invalidation remains active.

## FusionCache freshness and failure behavior

Each load captures a [domain generation](../../Shared/ConduitLLM.Core/Caching/ApplicationCacheGeneration.cs).
Invalidation rotates that token so a late result cannot repopulate the new
namespace. Keep the persistent generation keys intact. Tag markers
expire one day after the global maximum duration. Old payloads expire
naturally, so repeated invalidations can temporarily increase Redis memory.

Local generation metadata lasts up to one second for discovery and functions
and 100 ms for mappings, costs, pricing rules and IP filters. The cache
tests allow two seconds for discovery and functions and one second for
mappings, costs and pricing rules to converge after successful invalidation
even when a backplane message is missed. These bounds exclude queued
delivery, outages and operations already in progress.

A detected disconnect bypasses cached metadata. A storage failure uses the
current loader result. Failure to cache a completed load does not repeat
the business operation. For mappings, costs, pricing rules and IP filters,
recovery rotates the generation before trusting cached results again.
While that fails, watch database load. Cancellation and loader failures
still propagate to the caller's failure handling.

Writers await storage and invalidation. Required invalidation failures
raise `ApplicationCacheInvalidationException`. [Wolverine](../../Shared/ConduitLLM.Messaging.Wolverine/WolverineMessagingExtensions.cs)
schedules retries at one, five and then 30 seconds indefinitely.
Check the retry backlog and repeat the affected read before declaring recovery.

## Legacy Gateway Redis entries

Keep older readers drained during repricing until eviction is verified.
An older process may consume the event, and a restart can lose pending
in-memory cleanup. Current billing invalidation runs separately.

- [Cost cleanup](../../Services/ConduitLLM.Gateway/Services/RedisModelCostCache.cs)
  checks `modelcost:id:<id>` and scans `modelcost:pattern:*` per primary
  for matching top-level cost IDs. Each batch scan traverses the logical
  database. With `CacheInvalidation:Enabled=false` cleanup runs immediately
  on a best-effort basis. After the final old reader and rollback window
  retire, set `CacheInvalidation__InvalidateLegacyModelCosts=false` on all
  Gateways to stop automatic scans.
- [Credential cleanup](../../Services/ConduitLLM.Gateway/Services/RedisProviderCredentialCache.cs)
  deletes `provider:<numeric-id>`. Check refresh and [status notifications](provider-key-auto-disable.md)
  separately. Never clear `provider:*`, which includes provider health and errors.

## Rollout and rollback

Inventory serving and rollback versions, jobs and external Redis readers.
Check each primary and logical database for legacy key writes and expiration.
Single-server statistics and invalidation attempt counts cannot prove cluster
eviction. Keep cleanup through the rollback window and the longest observed
legacy TTL after the last writer stops. Investigate persistent keys separately.

Before restoring older readers, drain affected traffic. Bypass reads where
supported. Disabling writes alone leaves stale values readable. Expire every
verified variant of the affected legacy domain, restart all its readers to
discard L1 and check pending durable invalidations with the restored version.
Preserve other domains, active cache keys and non-cache data.

## Monitoring and reproduction

Watch [`conduit_application_cache_operations_total`](../../Shared/ConduitLLM.Core/Caching/ApplicationCacheMetrics.cs)
by domain, operation and result. Separate business errors from serialization,
Redis and invalidation failures. The counter measures cache operations.
Track memory, connections and retry backlog alongside it.

Use the [cache probes](../../tools/ConduitLLM.CacheProbe/README.md) with
isolated `CONDUIT_CACHE_TEST_REDIS` and `CONDUIT_CACHE_TEST_POSTGRES` fixtures.
The durable tests interrupt proxy connections and need permission to create
and remove a disposable database. Never point them at production.
