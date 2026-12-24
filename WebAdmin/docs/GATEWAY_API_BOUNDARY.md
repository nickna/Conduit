# Gateway API boundary

Use [getBrowserGatewayClient](../src/lib/client/browserGatewayClient.ts)
for discovery, inference, media uploads and function execution. For example,
to populate a function picker with the current WebAdmin key's grants, ask
Gateway what that key can use.

```ts
import { getBrowserGatewayClient } from '@/lib/client/browserGatewayClient';

export async function loadAvailableFunctions() {
  const gateway = await getBrowserGatewayClient();
  return gateway.discovery.getFunctions();
}
```

The [Admin client](ADMIN_API_BOUNDARY.md) lists configurations for management.
An enabled configuration can still be absent from Gateway discovery. Check
[function access](VIRTUAL-KEY-MANAGEMENT.md#function-access) before testing.

## Credentials and transports

[ephemeralKeyClient](../src/lib/client/ephemeralKeyClient.ts) requests a
short-lived credential from `POST /api/auth/ephemeral-key`. It shares a
pending refresh across callers and reuses the cached key until 30 seconds
before expiry. Obtain the client for each action so a rotated key takes
effect. Send the token as an opaque Bearer credential. The parent virtual
key stays on the [server](API_ROUTE_STANDARD.md).

| Operation | Transport |
| --- | --- |
| Discovery, JSON chat, image generation, function calls and video HTTP operations | [GatewayClient](../src/lib/gateway-api/client.ts) uses the [shared HTTP client](../src/lib/conduit-common/client/ContractApiClient.ts) with `openapi-fetch`. |
| [Streaming chat](chat-features.md) | `chat.create` uses `fetch` and the [SSE parser](../src/lib/gateway-api/streaming.ts). For a single JSON response use `chat.complete`. |
| Media upload | Send multipart `file` and optional `media_type`. The client uses XMLHttpRequest when available for progress callbacks and the shared client otherwise. |
| [Video progress](websocket-integration.md) | SignalR reports updates. An authenticated status read determines the outcome, including after cancellation. |

## Retries and uncertain outcomes

- The shared client can retry transient read failures. A video status read
  can also refresh a rejected credential once. Keep the task ID and
  reconcile the existing job after a failed read or a cancellation conflict.
- Chat, media uploads, image and video generation, cancellation and unkeyed
  function calls have no automatic replay. A lost response can leave work
  running. Avoid adding a second retry loop to the UI.
- For [keyed function execution](../../docs/api-guides/function-resources.md#retrying-an-execution),
  pass the same request body and `Idempotency-Key` for the same action under
  the same virtual key. A `409` can indicate a pending, conflicting or
  uncertain execution. Preserve any `Function-Execution-Id` and investigate
  before starting a fresh action.

## Changing an operation

1. Check the [Gateway contract](../../Services/ConduitLLM.Gateway/openapi-gateway.json)
   and [regenerate the contracts and clients](../../docs/api-guides/openapi-maintenance.md#maintaining-documentation)
   together when the wire shape changes.
2. Add the path to [GATEWAY_CONTRACT_ROUTES](../src/lib/api-transport/contract-routes.ts).
   TypeScript checks the paths against the [generated contract](../src/generated/gateway-api.ts).
   Use `materializeContractPath` for encoded parameters. Keep snake_case
   fields in the adapter and validate critical credential, upload, video
   and execution responses with the [Zod schemas](../src/lib/api-transport/critical-response-validation.ts).
3. Test the method, path, headers, body and error mapping in the
   [client tests](../src/lib/gateway-api/__tests__/client.test.ts).
   Check request counts after a dropped response, `503` and cancellation
   with the [operation safety tests](../src/lib/api-transport/operation-safety.test.ts).
   Run the [WebAdmin checks](../README.md#checks).
