# Migrate a Gateway client to Conduit 3.0

Keep the OpenAI SDK base URL ending in `/v1` and your virtual key as the
bearer token. Regenerate custom clients from the [Gateway contract](../../Services/ConduitLLM.Gateway/openapi-gateway.json)
for the deployed release. Update proxy allowlists and streaming parsers along
with the client. For a new integration, start with the [API guides](README.md).

## Update routes

Keep `/v1/models`, `/v1/chat/completions`, `/v1/embeddings`, `/v1/images/generations`,
`/v1/audio/speech` and `/v1/audio/transcriptions` for standard SDK requests.
Move Conduit extensions individually. In the table, `…` stands for the existing suffix.

| Previous Gateway path or usage | Replacement |
| --- | --- |
| `/v1/models/{modelId}/metadata` | `/v1/conduit/models/{modelId}/metadata` for capabilities. Use `GET /v1/models/{model}` for the standard model object. |
| `/v1/chat/completions` with named metrics, reasoning or tool progress | `/v1/conduit/chat/completions`. Also use this for [provider-specific content](multimodal-chat.md#content-parts) such as `video_url`. |
| `/v1/auth/ephemeral-key`, `/v1/rerank` | `/v1/conduit/auth/ephemeral-key`, `/v1/conduit/rerank` |
| `/v1/discovery/…`, `/v1/functions/…`, `/v1/tasks/…` | `/v1/conduit/discovery/…`, `/v1/conduit/functions/…`, `/v1/conduit/tasks/…` |
| `/v1/media/…`, `/v1/downloads/…` | `/v1/conduit/media/…`, `/v1/conduit/downloads/…` |
| `/v1/images/generations/…`, `/v1/videos/generations/…` | `/v1/conduit/images/generations/…`, `/v1/conduit/videos/generations/…` for [queued work](README.md#media-and-embeddings), status and cancellation. |

Remove calls to `/api/provider-models`, `/api/signalr/batching`, `/health/signalr`
and `/v1/batch`. These routes are no longer public Gateway operations. For
[batch inference](batch-jobs.md), upload JSONL to `/v1/files` before creating
a job at `/v1/batches`.

## Update JSON and list readers

- Send Gateway JSON in `snake_case`. Use numbers for numeric fields, for
  example `"max_completion_tokens": 16`. Preserve query parameter spelling
  such as `providerType` on function discovery.
- For speech, replace `responseFormat` with `response_format`. Read the
  response as bytes. For [embeddings](README.md#media-and-embeddings), match
  the decoder to the requested encoding.
- For [functions](function-resources.md), replace `functionConfigurationId` with
  `function_configuration_id`. Read discovery results from `functions` and
  `count`, including on cache hits. Expect a JSON object in `parameter_schema`,
  a string execution `status`, duration in `duration_ms` and charges under `cost`.
- Read `GET /v1/models` from `data`. Each model has `id`, `object`, `created`
  and `owned_by`. For `GET /v1/files` and `GET /v1/batches`, pass `last_id`
  as `after` while `has_more` is true. Keep filters and order fixed.

## Handle errors and streaming limits

1. Remove `system_fingerprint` from both chat request bodies, including
   null values. A rejected request returns 400 with `error.code` set to
   `unsupported_parameter` and `error.param` set to `system_fingerprint`.
   Keep reading fingerprints in responses and chunks.
2. [Match the stream parser to the route](README.md#gateway-streaming).
   Chat can send an empty `choices` array with usage. [Stateless Responses](README.md#stateless-responses)
   requires `"store": false` and ends with a named response event.
3. Supply an explicit image alias. Omitting `model` defaults to `dall-e-2`.
   Send `partial_images` only for [streaming generation](README.md#streaming-image-generation).
   Respect `x-should-retry: false` if a provider accepts work without streaming.
4. [Check the error format](README.md#access-and-errors) before decoding.
   For direct functions or batches, include `Idempotency-Key` on the first
   request and preserve it for retries. Disable automatic retries for any
   operation that could repeat a charge or side effect without protection.

## Verify your client

Exercise the operations your client uses. The [SDK tests](../../Tests/ConduitLLM.IntegrationTests/Tests/OpenAiSdkSmokeTests.cs)
run [Python](../../tools/openapi/sdk-smoke/python-smoke.py) and
[Node](../../tools/openapi/sdk-smoke/node-smoke.mjs) against controlled
fixtures. Those scripts expect fixed outputs and create and delete test files.
For an isolated deployment, use the [beta probes](../operations/contract-beta.md#exercise-the-deployed-contracts).
