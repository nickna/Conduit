# API contracts and documentation

Conduit publishes two OpenAPI 3.1.1 contracts:

| API | Authoritative contract | Authentication |
| --- | --- | --- |
| Admin | [openapi-admin.json](../../Services/ConduitLLM.Admin/openapi-admin.json) | `X-Master-Key` for management or a dedicated bearer credential for [wallet funding](funding.md) |
| Gateway | [openapi-gateway.json](../../Services/ConduitLLM.Gateway/openapi-gateway.json) | `Authorization: Bearer <virtual-key>` |

Use the Gateway's `/v1` base URL with OpenAI SDKs. Conduit extensions live under
`/v1/conduit` and management resources under `/v1/admin`. The contracts above
define the available routes and generate WebAdmin's TypeScript clients.
In development, open `/scalar/v1` on either service or load `/openapi/v1.json`.
When using a local contract, set the deployment base URL explicitly.

## Using the API

Replace the deployment URLs and credentials below with your own. List configured model aliases before making a billable request. The model listing includes enabled mappings; access to a model is checked when you make a billable request.

```bash
curl 'http://localhost:5000/v1/models' \
  -H 'Authorization: Bearer YOUR_VIRTUAL_KEY'

curl 'http://localhost:5000/v1/chat/completions' \
  -H 'Authorization: Bearer YOUR_VIRTUAL_KEY' \
  -H 'Content-Type: application/json' \
  -d '{"model":"YOUR_MODEL_ALIAS","messages":[{"role":"user","content":"Hello"}]}'

curl 'http://localhost:5002/v1/admin/virtual-keys' \
  -H 'X-Master-Key: YOUR_MASTER_KEY'
```

### Gateway streaming

Set `stream` to `true` and consume `text/event-stream`. Choose a route that
matches the events your client understands.

| Route | What the client receives |
| --- | --- |
| `/v1/chat/completions` | OpenAI chat chunks followed by `data: [DONE]`. With `stream_options.include_usage=true`, provider-reported usage appears in a final chunk with empty `choices` when available. |
| `/v1/conduit/chat/completions` | Additional named `metrics`, `metrics-final`, `reasoning`, `tool-executing` and `tool-result` events. See WebAdmin's [event types](../../WebAdmin/src/lib/gateway-api/types.ts) and [streaming adapter](../../WebAdmin/src/lib/client/gatewayChatStreamingAdapter.ts). Use the standard route for OpenAI chat SDKs. |
| `/v1/responses` | Named events with increasing `sequence_number`. Read `response.output_text.delta` and check the terminal event, including `response.completed` or `response.incomplete`. There is no chat `[DONE]` sentinel. |
| `/v1/images/generations` | Zero or more `image_generation.partial_image` events followed by `image_generation.completed`. Each carries a base64 image in `b64_json`. Only the completed image is stored and counted as an image. |

Both chat routes use the same virtual-key checks, rate limits and billing.
A stream without a usage chunk can still incur a charge.
See [multimodal inputs](multimodal-chat.md) for content differences.
Both chat routes reject a top-level `system_fingerprint` request field with HTTP 400. A provider
can still include this field in chat responses and chunks.

### Streaming image generation

Choose a model with image generation and streaming enabled on an OpenAI, Azure OpenAI
or generic OpenAI-compatible provider that supports [image streaming](https://developers.openai.com/api/docs/guides/image-generation/#streaming).
Use the model's alias in the request.

```bash
curl -N http://localhost:5000/v1/images/generations \
  -H 'Authorization: Bearer YOUR_VIRTUAL_KEY' \
  -H 'Content-Type: application/json' \
  -d '{"model":"YOUR_IMAGE_ALIAS","prompt":"A lighthouse at sunrise","stream":true,"partial_images":2}'
```

The Gateway streams one text-to-image result per request. Omit `n` or use `1`, and omit
`response_format` or use `b64_json`. Set `partial_images` to 0–3 for the desired number of
previews. The final image may arrive early. Treat an error event or a connection closed
without a completed image as a failure.

If the configured model or provider lacks streaming support, the Gateway returns HTTP 400
with `error.param` set to `stream` before dispatch. For a regular JSON response or a queued
image job, omit both `stream` and `partial_images`.

If a provider accepts a streaming request but returns a regular response, the Gateway
returns HTTP 502 with `x-should-retry: false`. Check the provider configuration before
resubmitting, since the first request may already have incurred a charge.

### Stateless Responses

`POST /v1/responses` translates text input into routed chat messages.
Set `store` explicitly to `false` and send the context again on each request.

```json
{"model":"YOUR_MODEL_ALIAS","input":"What causes a solar eclipse?","store":false}
```

Input can be a string or a list of text messages. Instructions become a
developer message. The Gateway rejects stored conversations, tool requests,
non-text input and unknown fields with HTTP 400. See the
[request translator](../../Services/ConduitLLM.Gateway/Features/Responses/ResponseTranslation.cs)
and the rationale in [ADR 0001](https://github.com/nickna/Conduit/blob/6ca3387d949b1f0c4f9233ff5f77819f65d54b3a/docs/decisions/0001-stateless-responses-api.md).

### Admin updates and paging

For a versioned resource, read its `ETag` and send it in `If-Match` when
updating or deleting it. Send partial changes with `PATCH` and
`Content-Type: application/merge-patch+json`. Omitted members keep their
values, nested objects merge, and arrays and scalars replace existing
values. Use `null` to clear a nullable member. Unknown fields and attempts
to clear required members fail validation.

Both `GET /v1/admin/models` and `GET /v1/admin/models/paged` return
`data` and `pagination`. Page numbering starts at 1. The default page size
is 50 and the maximum is 100. The `/paged` route rejects non-integer
page parameters with HTTP 400. The original list uses defaults.

### Media and embeddings

File imports and media uploads use `multipart/form-data` with a required
`file` part. Media uploads also accept an optional `media_type`.

For asynchronous image and video generation, poll the returned `check_status_url`.
Image links are absolute. Video links are relative to the Gateway origin. Both
include the application path base, so clients can follow the link as returned.
Required balance and provider/model capabilities are separate from authentication.

Embedding responses preserve the provider's requested encoding: `encoding_format: "float"`
returns a numeric array, and `encoding_format: "base64"` returns a base64 string. Omitting
the field in a raw HTTP request defaults to `float`. The official Python and Node SDKs
can request base64 internally when their caller omits the field, then decode the response
into numeric vectors. Explicit base64 requests retain strings. Both response forms are
described by the Gateway contract, consistent with the
[OpenAI embedding response](https://developers.openai.com/api/reference/resources/embeddings/methods/create).
The pinned SDK smoke tests exercise omitted, float, and base64 encodings against the
Gateway; provider HTTP and source-generated serialization tests cover the transport boundary.

Chat `moderation` accepts an object with a required `model` and optional nullable
`policy`. Its optional nullable `input` and `output` policies each require a `mode`
of `score` or `block`; omitting moderation or sending null retains the provider's
default behavior. Speech `voice` accepts a voice ID string or a custom voice
reference such as `{ "id": "voice_1234" }`. The Gateway forwards these typed shapes
to compatible providers; availability depends on the selected provider and model.

### Access and errors

Admin security middleware validates each route's credential. The five wallet operations use `FundingService` with a [dedicated service credential](../../Services/ConduitLLM.Admin/README.md#wallet-service-requests). All other published Admin operations require `MasterKey`, including endpoints marked `AllowAnonymous`. Gateway media GET/HEAD routes permit anonymous retrieval by storage key, but IP bans, filtering, and rate limits can still deny access.

Admin endpoint and exception errors use `application/problem+json` with `AdminProblemDetails`. Security middleware uses `application/json` with a string `error` and numeric `code` for authentication/IP failures. Rate-limit errors use the OpenAI-compatible object `error` envelope. Gateway endpoint errors also use that envelope; IP security failures can use the simple string envelope, and authentication/authorization or parameter binding can return an empty body. Check status and Content-Type before parsing errors. HTTP HEAD responses have no body, including failures.

Use `x-request-id` to correlate failures with server logs. On 429, honor `Retry-After` when present; the documented `X-RateLimit-*` headers describe the applicable window and scope. A 503 can also include `Retry-After`. Headers are optional because they depend on the component that rejected the request.

For a model alias, HTTP 404 can indicate either an unknown model or disabled
mappings. Check the catalog and access configuration. HTTP 503 can indicate
a configured route with no healthy credentials or an open circuit. Check
[provider health](../monitoring.md#provider-health) before retrying.
Gateway handlers leave exception translation to the
[shared mapper](../../Shared/ConduitLLM.Core/Exceptions/ExceptionToResponseMapper.cs).

Admin `GET /metrics` serves a Prometheus/OpenMetrics scrape through middleware.
Private-network scrapers may use the dedicated `X-Conduit-Metrics-Key` header
when `AdminApi:MetricsKey` is configured with at least 32 characters. Compose
sets this from `CONDUIT_ADMIN_METRICS_KEY` and mounts the value as a file for
Prometheus. The Admin master key remains valid for scrapes and is required for
the separate legacy JSON handler at `/metrics/`.

## Maintaining documentation

Change endpoint metadata, DTO documentation or OpenAPI transformers, then
regenerate the JSON and TypeScript together. The .NET registrations and
offline exporters both select `OpenApiSpecVersion.OpenApi3_1`. Keep them
aligned when changing packages. CI rejects drift in either generated artifact.

Every published operation needs a stable unique name, a useful summary, a defined tag, explicit security, and accurate success/failure schemas. Supply descriptions for path/query/header parameters, including units and defaults. Add longer descriptions where streaming, asynchronous completion, side effects, or limitations need explanation.

For Minimal APIs, document the mapped delegate. XML comments on a handler called by a lambda are not automatically copied to that delegate:

```csharp
group.MapGet("/{id}", (int id, WidgetEndpoints endpoints) => endpoints.Get(id))
    .WithName("Widgets_GetById")
    .WithSummary("Get a widget")
    .WithParameterDescription("id", "Identifier of the widget.")
    .Produces<WidgetDto>()
    .Produces<AdminProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
```

The shared transformers live in [Shared/ConduitLLM.OpenApi](../../Shared/ConduitLLM.OpenApi/). Import `ConduitLLM.Core.OpenApi` for `WithParameterDescription`. The shared transformer transfers metadata without reflection or loading XML files at runtime. Shared transformers document middleware failures, request IDs, and bodyless responses. Endpoint definitions own operation-specific statuses and successful response shapes.

Declare Admin collection behavior on the GET route. The logging filter leaves the response unchanged.

| Handler behavior | Route declaration |
| --- | --- |
| Returns a named database page | Bind `page` and `pageSize` and use `.Produces<PagedResult<T>>()`. For manual reads from `HttpRequest`, add `.WithMetadata(AdminCollectionResponse.NamedPage)` as in `Model_GetAll`. |
| Returns an already paged result with an inline schema | Use `.ProducesAdminPage<T>()`. |
| Returns a collection that still needs paging | Use `.ProducesInMemoryPage<T>()` to slice once and document the envelope. |
| Returns a bounded array | Declare the array type and add `.WithMetadata(AdminCollectionResponse.FixedArray)`. Document any `limit` parameter separately. |

Use `.WithVersionedResources()` on groups that enforce conditional mutations.
For routes with an `id` parameter, declare the concrete success response type.
Representations implementing `IVersionedRepresentation` advertise an `ETag`.
The resource filter enforces `If-Match` on writes even when the response has no body.

```bash
dotnet restore Conduit.slnx
cd tools/openapi
npm ci
npm run generate:offline
npm run validate:openapi
npm run verify:offline
```

Generation requires the SDK selected by [global.json](../../global.json) and
Node.js/npm. The offline workflow runs without Docker, PostgreSQL, Redis
or provider services.

### Generating types from running hosts or saved contracts

The live aliases generate only WebAdmin TypeScript types from existing development hosts. They do not regenerate the authoritative JSON contracts or replace offline verification:

```bash
npm --prefix tools/openapi run generate          # Admin :5002 and Gateway :5000
npm --prefix tools/openapi run generate:admin    # http://localhost:5002/openapi/v1.json
npm --prefix tools/openapi run generate:gateway  # http://localhost:5000/openapi/v1.json
```

Start both hosts in `Development` with their runtime infrastructure, schema, and credentials configured before using `generate`. See the [local development setup](../../README.md) and [Gateway runtime guide](../../Services/ConduitLLM.Gateway/README.md). For an existing contract file, use `generate:from-files`, `generate:admin:file`, or `generate:gateway:file`. These file aliases also leave the authoritative contracts unchanged. Use the offline workflow above when preparing endpoint or schema changes for a PR.

### Verifying authoritative artifacts

`verify:offline` generates both contracts and WebAdmin types twice in isolated directories, checks byte stability, and compares them with committed files. CI runs this verification and rejects drift. Run the focused .NET contract tests from the repository root:

```bash
dotnet test Tests/ConduitLLM.Tests/ConduitLLM.Tests.csproj --filter Component=OpenApi
```

Redocly uses `recommended-strict`, plus contact, parameter-description, tag-definition, and example-validation checks. The wrapper rejects errors, incomplete reports, and **every warning**, even when the CLI exits successfully. There is no warning-debt baseline to rewrite. Saved reports are in `artifacts/openapi-lint`.

## Explicit compatibility exceptions

The manual media-retention cleanup route always returns 501. Its single `operation-2xx-response` lint exception preserves that honest contract. Tests freeze the exact ignored rule/location; do not advertise a fictional successful result. Implementing or removing the stub requires updating its contract, exception, and tests together.

Task cleanup responses retain the established `cleaned_up` and `older_than_hours` names. These are the only semantic casing exceptions. Their removal requires a versioned compatibility decision. Referenced binary upload schemas are valid and do not need media-type exceptions. OpenAI conformance checks remain independently enforced.

The pinned baseline compares the supported chat content-part and function tool-choice unions
recursively, including required members, JSON types, enum restrictions, and image URI format.
Mutation tests guard against arbitrary-object fallbacks and lost discriminator mappings. Other
conformance checks cover a bounded set of fields and types; they do not establish full recursive
equivalence with the entire upstream specification. Provider video, additional audio formats,
and unknown content types are described separately on `/v1/conduit/chat/completions`.
