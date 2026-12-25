# Model routing

The `model` in a chat completion or stateless Responses request is an
[alias](concepts.md#the-core-objects). Gateway ranks the mappings for that alias,
applies session affinity when available and tries the resulting list in order.

To explain a request, start with its Admin request log. `routingDecisionReason`
records the initial choice (`balanced_score`, `affinity_reuse` or `routing_disabled`).
Check `routingAffinityUsed` and `routingFailoverCount` alongside
`modelProviderMappingId`. [Gateway updates the selected mapping](../Services/ConduitLLM.Gateway/Usage/ChatProviderRouting.cs)
as it tries each route, so a fallback can serve the request.

## When routing applies

1. Check that the alias maps to the same underlying model across providers.
   [Mapping lookup](../scripts/migrations/README.md#check-model-mapping-aliases-before-upgrading)
   ignores case. Use the exact stored spelling in requests because per-alias
   policies and affinity cache keys distinguish case.
2. Enable the mapping, its provider instance and its model identifier.
   [Route selection](../Shared/ConduitLLM.Providers/ChatRouteSelection.cs) requires
   all three. With scoring enabled it also excludes mappings with open circuits
   or a recovery probe in progress.
3. Check that every candidate provider has an enabled credential. The
   [client factory](../Shared/ConduitLLM.Providers/DatabaseAwareLLMClientFactory.cs)
   builds the list before making a call, so a misconfigured fallback can prevent
   the first attempt.

## How candidates are scored

The [Balanced scorer](../Shared/ConduitLLM.Providers/ProviderAwareChatRouter.cs)
uses these inputs and default policy weights.

| Input | Preferred value | Weight |
| --- | --- | --- |
| Input price per million tokens plus 0.25 × output price per million | Lower | 0.40 |
| Model identifier's configured `speedScore` | Higher | 0.30 |
| Model identifier's configured `qualityScore` | Higher | 0.30 |

For each input, Gateway scales the known values from 0 (worst) to 1 (best) over
the available candidates. Missing values score 0.5. If the known values are all
equal or there is only one, they also score 0.5. The price estimate is for
ranking. [Billing](concepts.md#how-spend-works) uses the selected route and usage.

Gateway multiplies the weighted sum by each mapping's `weight` (default
1, range 0.1–2) and sorts by decreasing score. **Priority only breaks ties.**
Lower `priority` wins (default 100), then lower mapping ID.

For example, with two different prices, identical speed and quality, and default
weights, the cheaper mapping scores 0.70 and the other 0.30. Changing priority
alone leaves that order unchanged. The 0.40 gap also exceeds the default
affinity allowance.

## Session affinity

To encourage reuse of the last successful mapping, send a stable, opaque
session ID of up to 256 characters. With a generated client, set the
`X-Conduit-Session-Id` request header.

```http
POST /v1/chat/completions HTTP/1.1
Host: localhost:5000
Authorization: Bearer <virtual-key>
Content-Type: application/json
X-Conduit-Session-Id: conversation-123

{
  "model": "support-chat",
  "messages": [{ "role": "user", "content": "Continue my case" }]
}
```

The [chat endpoint](../Services/ConduitLLM.Gateway/Features/Chat/ChatEndpoints.cs)
prefers a nonblank `session_id` in the body over the header. The
[OpenAPI schema](../Services/ConduitLLM.Gateway/OpenApi/StructuredJsonSchemaTransformer.cs)
omits that field. If neither value is present, Gateway uses the first system
or developer message and the first user message to derive affinity.

Gateway scopes the cache key by alias and uses the virtual key hash to
compute an HMAC. Keep sensitive data out of session IDs. The
[OpenRouter adapter](../Shared/ConduitLLM.Providers/Providers/OpenRouter/OpenRouterClient.Mapping.cs)
can forward an explicit ID upstream.

With affinity enabled, Gateway remembers the successful mapping in the distributed
cache for a sliding 30 minutes by default. It moves that mapping to the front
only if it is still available and within 0.10 of the best score. A failed cache
lookup leaves the scored order intact. A failed cache write never triggers a
replay. Stateless Responses skip the chat endpoint's session handling.

## Failover and circuit breaking

**A lost response can still mean a charge.** Once a provider POST may have
been accepted, Gateway stops trying other credentials and mappings. A lost
connection, timeout, HTTP 408 or 5xx after dispatch can still count against
the circuit. A failed poll after a successful submission also stops failover.
Check provider usage before resubmitting an uncertain request.

**Streaming failover stops at the first provider chunk**, even if it carries no
visible text. A later read failure can count against the circuit. Neither
credential nor mapping failover replays the stream. See [streaming usage recovery](operations/indeterminate-streaming-usage.md).

- **Within a provider**, [credential failover](../Shared/ConduitLLM.Providers/ProviderKeyFailoverLLMClient.cs)
  tries enabled keys, primary first then by ID, up to three attempts total for
  invalid credentials, insufficient balance or forbidden access (typically
  401, 402 or 403). A balance failure skips other keys in the same shared
  account group. See [key auto-disable](operations/provider-key-auto-disable.md).
- **Between mappings**, Gateway can advance on [transient failures](../Shared/ConduitLLM.Core/Policies/TransientErrorPolicy.cs)
  before dispatch, such as DNS resolution failure, or an explicit HTTP 429
  rejection. Caller cancellation, validation errors and authentication
  failures stop mapping failover.

Each Gateway process tracks a [circuit per mapping ID](../Tests/ConduitLLM.Tests/Providers/RouteCircuitRegistryTests.cs).
Five counted failures in 60 seconds without a success open it for 30 seconds.
Gateway checks availability again before each attempt. After the pause one
request can claim a recovery probe for 30 seconds. Success clears the failure
history and a failed probe reopens the circuit.

## Prompt-cache controls

Reusing a mapping can help a provider reuse a prompt prefix. A session match
does not guarantee a cache hit. Check `GET /v1/admin/prompt-cache-settings/capabilities`
for supported modes and lifetimes. Read or replace the managed policy with
`GET` or `PUT` on `/v1/admin/prompt-cache-settings/config`. The
[prompt caching decorator](../Shared/ConduitLLM.Core/Decorators/PromptCachingLLMClient.cs)
preserves caller controls and skips invalid managed settings. The provider
adapter still validates the request.

## Turning routing off and configuring it

Use the [Admin routing endpoints](../Services/ConduitLLM.Admin/Endpoints/ConfigurationEndpoints.cs)
with the base path `/v1/admin/routing-configurations/routing`. Read the current
document before a `PUT` and preserve fields you want to keep.

| Path relative to base | Methods | Purpose |
| --- | --- | --- |
| Base path | GET | Inspect routing rules and alias policies |
| `/defaults` | GET, PUT | Read or replace defaults and `chatRoutingEnabled` |
| `/aliases/{alias}` | GET, PUT | Read or replace one alias policy. Set `isEnabled` to `false` to use defaults |

An enabled alias policy replaces the global scoring and affinity settings.
[Policy validation](../Shared/ConduitLLM.Persistence.Abstractions/Configuration/DTOs/RoutingDefaultsDto.cs)
accepts `Balanced` with each weight between 0 and 1 and at least one positive.
Use `cacheAffinityEnabled`, `affinityTtlSeconds` (1–86400) and
`maxAffinityScorePenalty` (0–1) to control reuse.

To change only the routing switch, send `{"key":"Routing.Chat.Enabled","value":"false"}`
to `PUT /v1/admin/global-settings/by-key`. Use `"true"` to restore it. Editing
`Routing.Defaults` alone leaves the switch unchanged. **With routing disabled,
only the configured mapping with the lowest ID is selected.** Chat skips affinity and
still checks that mapping's circuit. If it is open, there is no fallback.

## Other request types

[Batch chat](operations/batch-rollout.md#routing-and-pricing) shares the routing
switch and scoring policy, uses estimated cost for the file, skips session
affinity and pins one upstream account at admission. Embeddings, images, audio,
video and reranking use a single mapping ordered by priority then mapping ID.
