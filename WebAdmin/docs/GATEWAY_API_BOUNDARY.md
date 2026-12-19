# Gateway API boundary

WebAdmin owns its Gateway integration under `src/lib/gateway-api`. Application code must not import
external client packages. The repository-local client is the supported WebAdmin boundary.

`src/generated/gateway-api.ts` is regenerated from the authoritative Gateway OpenAPI document.
Ordinary JSON operations flow through an `openapi-fetch` client parameterized by its generated
`paths` type. The local client intentionally exposes only the capabilities WebAdmin uses: ephemeral-key creation,
discovery, function execution, JSON and streaming chat, image generation, asynchronous video generation,
cancellation, and media upload.

Browser calls obtain short-lived virtual keys through WebAdmin's ephemeral-key route and send them
as opaque Bearer tokens. Chat parsing preserves standard chunks plus reasoning, tool, metrics,
final-metrics, and error SSE events. The Streaming switch and model capabilities select the response format.
SignalR reports video progress. Only the authenticated task status determines the final outcome,
including after cancellation. Keep the task ID when the provider outcome is unknown. Do not
resubmit generation to recover a status read. File uploads retain local validation and progress reporting. SSE parsing, XHR upload
progress, and SignalR are explicit transport exceptions; their HTTP paths are still checked against
the generated contract. Credential, upload, function-execution, and video-task state responses are
validated with Zod.

Transient failures can trigger bounded retries on reads. Function execution can be replayed
only with the same explicit idempotency key and request body. A 409 requires checking the
existing execution before submitting another test. Other writes have no automatic retry.

Run `npm run check:api-boundary` to enforce both local API boundaries. Offline OpenAPI generation
and CI fail if either WebAdmin generated type file drifts from its authoritative contract.
