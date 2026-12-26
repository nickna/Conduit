# Conduit API guides

Use the **Gateway** to run a model and **Admin** to configure who can use it,
where requests go and what they cost. Each service publishes its own OpenAPI
3.1.1 contract. Resolve its paths against the service origin.

| Service and contract | Local origin | Request header | JSON fields |
| --- | --- | --- | --- |
| [Gateway](../../Services/ConduitLLM.Gateway/openapi-gateway.json) | `http://localhost:5000` | `Authorization: Bearer <virtual-key>` | `snake_case` |
| [Admin](../../Services/ConduitLLM.Admin/openapi-admin.json) | `http://localhost:5002` | `X-Master-Key: <master-key>` | `camelCase` |

Keep the master key on a trusted server for management calls. The five
[wallet funding operations](funding.md) require a separate bearer credential
instead. That credential grants no other Admin access.
Use HTTPS outside local development. In Development, open `/scalar/v1` on
either host or fetch `/openapi/v1.json`.

For an OpenAI SDK, set the base URL to the Gateway origin plus `/v1` and use
your virtual key as the API key. Conduit extensions live under `/v1/conduit`.

| Task | Start here |
| --- | --- |
| Send a first request | [List aliases and chat](#using-the-api) · [Stream output](#gateway-streaming) · [Use Responses](#stateless-responses) |
| Work with media or embeddings | [Send media in chat](multimodal-chat.md) · [Stream images](#streaming-image-generation) · [Queue jobs, process audio or read embeddings](#media-and-embeddings) |
| Call a tool | [Let a model request functions](agentic-workflows.md) · [Execute a function directly](function-resources.md) |
| Process many requests | [Submit a batch and download results](batch-jobs.md) · [Review charges and reconcile jobs](batch-billing.md) |
| Manage a deployment | [Import models and pricing](model-catalog.md) · [Page through Admin results](admin-contract-migration.md#read-every-page) · [Update a resource](admin-contract-migration.md#update-a-resource) |
| Troubleshoot a request | [Interpret errors and decide when to retry](#access-and-errors) · [Inspect webhook delivery](../operations/webhook-delivery.md) |
| Upgrade a client to 3.0 | [Gateway changes](gateway-contract-migration.md) · [Admin changes](admin-contract-migration.md) |
| Change an endpoint | [Regenerate and verify OpenAPI and WebAdmin types](openapi-maintenance.md) |

## Using the API

Start with a [configured chat route](../configuration.md#configure-your-first-chat-route)
and a virtual key for a funded group. Load `CONDUIT_VIRTUAL_KEY` into your
environment from your secret store. In Bash, set `CONDUIT_URL` to your trusted
Gateway root without a trailing slash or `/v1`. This example uses local Compose.

```bash
export CONDUIT_URL=http://localhost:5000
curl "$CONDUIT_URL/v1/models" \
  -H "Authorization: Bearer $CONDUIT_VIRTUAL_KEY"
```

Pick a chat alias from `data[].id`. The list shows enabled mappings. Gateway
checks the key's access and available balance when you request inference.
To narrow the catalog by capability, use
`GET /v1/conduit/discovery/models?capability=chat`.

Replace `your-chat-alias` below. **Sending this request can incur a charge.**

```bash
curl "$CONDUIT_URL/v1/chat/completions" \
  -H "Authorization: Bearer $CONDUIT_VIRTUAL_KEY" \
  -H 'Content-Type: application/json' \
  -d '{
    "model": "your-chat-alias",
    "messages": [{"role": "user", "content": "Hello"}]
  }'
```

Read a text reply from `choices[0].message.content`. Both chat routes reject
a top-level `system_fingerprint` in requests, even when null. Providers can
include it in replies. For models that support moderation, send `moderation`
with a `model` and optional `policy`. Each `input` or `output` rule in the
policy takes a `mode` of `score` or `block`.

## Gateway streaming

Add `"stream": true` to the JSON body or `stream=true` to a transcription
form. Use `curl -N` to see events as they arrive. Parse `text/event-stream`
by event, including any error after HTTP 200. The route determines how the
stream ends.

| POST path | What to read | End of stream |
| --- | --- | --- |
| `/v1/chat/completions` | Chat chunks. With `"stream_options": {"include_usage": true}` a final usage chunk can have empty `choices`. | `data: [DONE]` |
| `/v1/conduit/chat/completions` | Chat chunks plus named `metrics`, `reasoning` and [`tool-executing`](agentic-workflows.md#watch-progress-and-diagnose-failures) events when applicable. | `metrics-final` then `data: [DONE]` |
| `/v1/responses` | Named events with increasing `sequence_number`. Append text from `response.output_text.delta`. | `response.completed`, `response.incomplete` or `response.failed` |
| `/v1/images/generations` | Zero or more `image_generation.partial_image` previews. | `image_generation.completed` |
| `/v1/audio/transcriptions` | `transcript.text.delta` on a streaming model. | `transcript.text.done` |

A disconnect or missing usage chunk can still leave a charge. If the stream
ends early, keep the request ID and [check usage](../operations/indeterminate-streaming-usage.md)
before submitting more work. See [streaming in production](../monitoring.md#streaming-in-production)
for proxy and buffering checks.

## Stateless Responses

Send `POST /v1/responses` with `store` explicitly set to `false`. Supply the
conversation again on every call. The Gateway translates `instructions` to a
developer message and routes the input through chat.

```json
{"model":"your-chat-alias","input":"What causes a solar eclipse?","store":false}
```

`input` accepts a string or a nonempty list of messages with a `role` and
string `content`. Read a text reply from `output[0].content[0].text`. The
[translator](../../Services/ConduitLLM.Gateway/Features/Responses/ResponseTranslation.cs)
rejects stored conversations, `previous_response_id`, tools, non-text content
and unknown fields with HTTP 400. Use chat for [mixed input](multimodal-chat.md)
or [tool calls](agentic-workflows.md).

## Streaming image generation

Use a streaming image alias on a compatible OpenAI, Azure OpenAI or generic
OpenAI-compatible endpoint. Send this body to `POST /v1/images/generations`.

```json
{"model":"your-image-alias","prompt":"A lighthouse at sunrise","stream":true,"partial_images":2}
```

Streaming supports a single text-to-image result. Omit `n` or set it to `1`.
Omit `response_format` or use `b64_json`. Request 0–3 previews with
`partial_images`. The final image can arrive before all previews. Read
`b64_json` from the completed event. Only that image is stored and counted.

Unsupported streaming returns 400 with `error.param` set to `stream` before
dispatch. If the provider accepts the work but returns a regular response,
Gateway can return 502 with `x-should-retry: false`. Check the original
charge and provider configuration before trying again.

## Media and embeddings

- **Queued generation** uses `POST /v1/conduit/images/generations/async` or
  `POST /v1/conduit/videos/generations/async`. For queued images or regular
  JSON images, omit `stream` and `partial_images`. Poll `check_status_url`
  with the submitting virtual key. Image URLs are absolute and video paths
  resolve against the Gateway origin. Both include the deployment path base.
  Verify the origin before sending credentials and keep the task ID for
  [recovery](../operations/indeterminate-media-tasks.md).
- **Media uploads** use `POST /v1/conduit/media/upload` with a `multipart/form-data`
  body, a `file` part and optional `media_type`. Treat the returned URL as
  sensitive. `GET` and `HEAD` on `/v1/conduit/media/{storageKey}` allow reads
  without a virtual key, subject to IP and rate limits. [Batch files](batch-jobs.md)
  have separate authenticated routes.
- **Transcription** uses `POST /v1/audio/transcriptions` with multipart
  `file` and `model` fields. The request limit is 25 MiB. A `whisper-1`
  mapping ignores `stream=true` and returns a buffered response.
- **Speech** uses `POST /v1/audio/speech`. Send `voice` as a voice ID string
  or a supported custom voice reference such as `{"id":"voice_1234"}`.
  Read the response as audio bytes in the selected `response_format`.
- **Embeddings** from `POST /v1/embeddings` return numeric arrays when raw HTTP
  requests omit `encoding_format` or use `float`. Explicit `base64` returns
  strings. The Python and Node SDKs can request base64 internally and decode
  it to numbers when the caller omits the field.

## Access and errors

Check the status and `Content-Type` before decoding. Capture `x-request-id`
for support. HEAD responses have no body. Authentication, authorization and
parameter binding can also fail with an empty body.

| Failure | How to handle it |
| --- | --- |
| Gateway operation or rate limit on either host | Read the nested `error` object, including `message`, `code` and `param` when present. |
| Admin operation | Parse `application/problem+json` for `title`, `status`, `detail` and optional `code`, `traceId` or field-level `errors`. |
| Admin authentication or IP filtering on either host | Allow `application/json` with a string `error` and numeric `code`. |
| 402 on inference | Check the group's [available balance](../concepts.md#how-spend-works), including pending charges and holds. |
| 403 on inference | Check the key's permissions and the IP policy. |
| 404 for a model | Verify the alias and that its mapping is enabled. |
| 429 or 503 | Honor `Retry-After` if present. On 429, check [rate limits](../operations/rate-limiting.md) and any `X-RateLimit-*` headers. On 503, check [provider health](../monitoring.md#provider-health). |

Before retrying a timeout, determine whether work started. [Direct functions](function-resources.md#retrying-an-execution)
and [batches](batch-jobs.md#submit-once) support replay with the original
virtual key, `Idempotency-Key` and request. Repeating a chat can run tools
and incur charges again.
