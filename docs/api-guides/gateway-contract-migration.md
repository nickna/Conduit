# Migrate a Gateway client to the contract reset

Keep the Gateway's `/v1` base URL and use a virtual key as the bearer token.
Update custom clients and proxy allowlists together. Regenerate client types
from the [Gateway contract](../../Services/ConduitLLM.Gateway/openapi-gateway.json)
in the release you deploy. The route changes are breaking.

## Update routes

Keep `/v1/models`, `/v1/chat/completions`, `/v1/embeddings`, `/v1/images/generations`,
`/v1/audio/speech` and `/v1/audio/transcriptions` for OpenAI SDK calls. Move
Conduit extensions individually. In the table, `…` stands for the existing suffix.

| Previous Gateway path | Where to call it now |
| --- | --- |
| `/v1/models/{modelId}/metadata` | `/v1/conduit/models/{modelId}/metadata` for Conduit capabilities. Use `GET /v1/models/{model}` for the standard model object. |
| `/v1/chat/completions` with named metrics, reasoning or tool events | `/v1/conduit/chat/completions`. Also use this route for [provider-specific content parts](multimodal-chat.md) such as `video_url`. |
| `/v1/auth/ephemeral-key`, `/v1/rerank` | `/v1/conduit/auth/ephemeral-key`, `/v1/conduit/rerank` |
| `/v1/discovery/…`, `/v1/functions/…`, `/v1/tasks/…` | `/v1/conduit/discovery/…`, `/v1/conduit/functions/…`, `/v1/conduit/tasks/…` |
| `/v1/media/…`, `/v1/downloads/…` | `/v1/conduit/media/…`, `/v1/conduit/downloads/…` |
| `/v1/images/generations/…`, `/v1/videos/generations/…` | `/v1/conduit/images/generations/…`, `/v1/conduit/videos/generations/…` for queued jobs, status and cancellation. Follow the returned `check_status_url`. |

Remove dependencies on the old Gateway operations under `/api/provider-models`,
`/api/signalr/batching`, `/health/signalr` and `/v1/batch`. These are no longer public
Gateway endpoints. The new [`/v1/batches` API](batch-jobs.md) runs batch inference.

## Update JSON and list readers

- Use `snake_case` for Gateway JSON. For speech, replace `responseFormat` with
  `response_format` and read the successful response as audio bytes. For function
  execution, replace `functionConfigurationId` with `function_configuration_id`.
  Preserve query parameter names such as `providerType` on function discovery.
- Send numbers as numbers, including `"max_completion_tokens": 16`. Read
  [function execution](function-resources.md) status as a string such as
  `"completed"`, duration as `duration_ms` and charges under `cost`.
  Function discovery always returns an object with `functions` and `count`,
  including on cache hits. Read `parameter_schema` as a JSON object.
- If you retry `POST /v1/conduit/functions/execute` or `POST /v1/batches`,
  send an `Idempotency-Key` on the initial request and reuse it with the same
  virtual key and payload. A new key can start a second billable operation.
- For `GET /v1/models`, iterate `data` in the `{"object":"list","data":[…]}`
  response. Each entry includes `id`, `object`, `created` and `owned_by`.
- For `GET /v1/files` and `GET /v1/batches`, use cursor pagination. While
  `has_more` is true, pass the previous `last_id` as `after` on the next
  request, keeping filters and order unchanged.
- Embeddings default to float arrays for raw HTTP requests. Explicit
  `"encoding_format": "base64"` returns strings. The official clients can
  request base64 internally and decode it when the caller omits the field.

To test chat streaming, set `CONDUIT_URL` to the Gateway root, set
`CONDUIT_VIRTUAL_KEY` to a test key and replace `my-chat-alias` with a
configured model alias. The request can incur a charge.

```bash
curl -N "$CONDUIT_URL/v1/chat/completions" \
  -H "Authorization: Bearer $CONDUIT_VIRTUAL_KEY" \
  -H 'Content-Type: application/json' \
  -d '{
    "model": "my-chat-alias",
    "messages": [{"role": "user", "content": "Hello"}],
    "stream": true,
    "stream_options": {"include_usage": true}
  }'
```

Read server-sent events until `data: [DONE]`. A final usage chunk can have
empty `choices`. Usage may be absent even when the request incurred a charge.
The [stateless Responses route](openapi-maintenance.md#stateless-responses)
requires `store: false`, accepts text only and has its own terminal events.

## Handle errors and streaming limits

[PR #1904](https://github.com/nickna/Conduit/pull/1904) fixed two issues
that affect existing clients.

- [#1902](https://github.com/nickna/Conduit/issues/1902) — Remove the top-level
  `system_fingerprint` field from requests to both chat routes, even when null.
  The Gateway rejects it before dispatch for ordinary and streaming requests.
  Continue accepting provider fingerprints in responses and chunks.
- [#1901](https://github.com/nickna/Conduit/issues/1901) — For ordinary JSON
  or queued images, omit `stream` and `partial_images`. Supply a configured
  model alias since `/v1/images/generations` defaults to `dall-e-2` when
  `model` is omitted. For [streaming generation](openapi-maintenance.md#streaming-image-generation),
  use a streaming-capable provider and model, `stream: true`, one text-to-image
  result, base64 output and optionally 0–3 partial images. Require
  `image_generation.completed` even if previews arrive. Unsupported options
  return 400. If the provider accepts the work but returns JSON, the Gateway
  returns 502 with `x-should-retry: false`. Check for a charge before resubmitting.

For example, a request fingerprint produces HTTP 400 with an OpenAI error object.

```json
{
  "error": {
    "message": "system_fingerprint is a response-only field.",
    "type": "invalid_request_error",
    "param": "system_fingerprint",
    "code": "unsupported_parameter"
  }
}
```

Check HTTP status and content type before reading `error.code` or `error.param`.
Authentication and binding failures can have an empty body. IP filtering can
return a string `error` and numeric `code`. Record `x-request-id` for support and
honor `Retry-After` on 429 or 503 when present.

## Verify your client

The [official SDK tests](../../Tests/ConduitLLM.IntegrationTests/Tests/OpenAiSdkSmokeTests.cs)
run [Python](../../tools/openapi/sdk-smoke/python-smoke.py) and
[Node](../../tools/openapi/sdk-smoke/node-smoke.mjs) against a Gateway with
controlled fixtures. They check model list and retrieval, normal and streamed
chat, embeddings, JSON and streamed images, speech bytes and other operations.
Repeat the calls your application uses against the deployed beta with a test
key and configured aliases. The fixture scripts expect fixed outputs and
create and delete test files, so keep them in the test harness. For an
isolated deployment, use the [beta probes](../operations/contract-beta.md#exercise-the-deployed-contracts).
