# Conduit core concepts

An application sends a **virtual key** and a **model alias** to Gateway.
The key identifies the caller and the group paying for the work. The alias
selects the model. Conduit chooses an eligible upstream connection and uses
the credentials configured for that provider.

## Two APIs: data plane and control plane

| Service | Use it to | Credential for direct API calls |
| --- | --- | --- |
| [Gateway](../Services/ConduitLLM.Gateway/openapi-gateway.json) on local port 5000 | List models, run inference, call tools and manage jobs | `Authorization: Bearer <virtual-key>` |
| [Admin](../Services/ConduitLLM.Admin/openapi-admin.json) on local port 5002 | Manage providers, mappings, prices, access and balances | `X-Master-Key` |

Operators can also use WebAdmin on local port 3000. In production, site
administrators sign in through Clerk. Direct browser calls use single-use
Admin keys or short-lived Gateway tokens. WebAdmin handles [server-only
operations](../WebAdmin/docs/API_ROUTE_STANDARD.md) such as batch management.
Keep the [development bypass](configuration.md#webadmin-sign-in) private.
It can return the backend master key to the browser.

## The core objects

Suppose a support team has two applications. Each has its own key and both
draw from the same prepaid group. They send `"model": "support-chat"`.
An operator has configured two routes to the same model.

```mermaid
flowchart LR
  A["Help desk key"] --> G["Support group balance"]
  B["Reporting key"] --> G
  A --> M["Alias: support-chat"]
  B --> M
  M --> X["Mapping on provider 17"]
  M --> Y["Mapping on provider 42"]
  X --> P["Provider 17 credentials"]
  Y --> Q["Provider 42 credentials"]
```

### Caller and balance

- A **virtual key** belongs to one group. It carries access settings, such as
  allowed models, function grants and [rate limits](operations/rate-limiting.md).
  Use a separate key per application so you can revoke one independently.
- A **virtual key group** holds the shared prepaid balance. Adding a key to
  the group gives it access to the same pool of funds. Group limits apply
  across the keys. See [how spend works](#how-spend-works).

### Model and mapping

The **canonical model** describes capabilities and limits. A **model
identifier** names that model in a provider's API. A **mapping** connects
the alias clients send to a provider instance and its model identifier.
The [catalog](api-guides/model-catalog.md) links prices to identifiers, so
two routes to the same model can have different rates.

An alias can appear once per provider, including disabled mappings. Across
providers it must refer to one canonical model. The [alias checks](../scripts/migrations/README.md#check-model-mapping-aliases-before-upgrading)
explain how Conduit compares spellings. In this example either provider can
serve `support-chat`. Disabling one mapping removes that route from selection
while keeping the alias reserved on that provider.

### Provider and credentials

A **provider ID** identifies a configured connection. Providers 17 and 42
can use the same **provider type**, which selects the adapter and protocol.
Use the ID when investigating a route, checking credentials or changing an
instance. The type alone cannot tell you which instance served the request.

The [provider registry](../Shared/ConduitLLM.Providers/Configuration/ProviderConfigurationRegistry.cs)
supplies endpoint defaults and declares supported settings. Where supported,
the instance's `BaseUrl` overrides the default. OpenAI-compatible custom
providers require an explicit endpoint. Store non-secret settings such as
account IDs on the provider and secrets on its encrypted key credentials.

A provider can hold several **provider keys**. A nonzero account group
identifies keys sharing an upstream account within that provider. Group
zero treats them independently. These groups affect [key recovery and
failover](operations/provider-key-auto-disable.md). They are separate from
the virtual key group that pays for the request.

## How a request flows

For `POST /v1/chat/completions` with `"model": "support-chat"`, follow
the request from the caller to the bill.

1. **Check the caller.** Gateway authenticates the virtual key and checks
   model access, group funds, applicable limits and any requested
   [function grants](api-guides/agentic-workflows.md). Listing an alias
   with `GET /v1/models` alone cannot establish that a request will succeed.
2. **Estimate spend.** Gateway looks up the alias and, depending on
   [admission mode](#how-spend-works), can reserve funds before dispatch.
3. **Route and invoke.** The [chat router](routing.md) selects an eligible
   mapping. The adapter calls the upstream model with a provider credential.
   A retryable failure can move the call to a different mapping. Once the
   provider emits the first stream chunk, Gateway stops failover.
4. **Account for the work.** Gateway records the route that actually ran
   each call. An [agentic loop](api-guides/agentic-workflows.md) can involve
   several model and tool calls. Accounting continues if the client disconnects.

The stateless Responses endpoint uses the chat router. [Batch jobs](api-guides/batch-jobs.md)
pin the account and prices at admission. See how Gateway selects a mapping
for [other request types](routing.md#other-request-types).

### Audio support

[Audio endpoints](../Services/ConduitLLM.Gateway/Features/Audio/AudioEndpoints.cs)
check the model's `SupportsSpeechToText` or `SupportsTextToSpeech` flag.
WebAdmin configures these capabilities. Applications call Gateway directly.

- For transcription, send `file` and `model` as multipart fields to
  `POST /v1/audio/transcriptions`. On a streaming model, `stream=true` returns
  `transcript.text.delta` events followed by `transcript.text.done`.
  A mapping to `whisper-1` or `openai/whisper-1` ignores the stream flag,
  even under an alias.
- For text-to-speech, use `POST /v1/audio/speech`.

## How spend works

A billable chat request can fail with `402 insufficient_balance` when
pending spend has already consumed the group's balance. A positive balance
can also be too small to reserve the estimated cost of a new request.

[Chat and Responses admission](../Services/ConduitLLM.Gateway/Billing/ChatSpendAdmission.cs)
uses `BillingAdmission__Mode`. The ordinary balance check applies in all
three modes.

| Mode | Before dispatch |
| --- | --- |
| `Off` | Skip the estimate and reservation. |
| `Shadow` | Attempt a reservation. An unsuccessful estimate or reservation alone does not block the call. This is the [development overlay](../docker-compose.dev.yml) setting. |
| `Enforce` | Require a reservation. Insufficient funds return 402. If pricing or the reservation service is unavailable, expect 503. [Base Compose](../docker-compose.yml) uses this mode. |

**A reservation is a temporary hold.** For example, suppose the group starts
with 10.00 USD and Gateway reserves 0.25 USD. With no other activity, 9.75 USD
remains available. If the final charge is 0.18 USD, settlement releases the
unused 0.07 USD. After the debit posts, the balance is 9.82 USD.

Gateway can queue spend before it reaches the append-only PostgreSQL ledger.
A debit records the amount and resulting group balance. Replaying the same
ledger operation is idempotent. Submitting a new chat request can incur a
new charge.

If usage or pricing is incomplete, Gateway can record known spend and hold
the remainder. Preserve the original request ID and [reconcile the outstanding
amount](operations/indeterminate-streaming-usage.md) before retrying work.
See [billing alerts](billing-alerting.md) for unexpected costs and
[configuration](configuration.md#configure-your-first-chat-route) to set up
a route.
