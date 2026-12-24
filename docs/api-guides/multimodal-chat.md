# Send media in chat messages

Use the [Gateway URL and virtual key](README.md#using-the-api) to find a model
that accepts the inputs you want to send. This request lists mappings with
PDF support on the managed Gateway.

```bash
curl "$CONDUIT_URL/v1/conduit/discovery/models?capability=pdf_input" \
  -H "Authorization: Bearer $CONDUIT_VIRTUAL_KEY"
```

Use `data[].id` as the model alias. Check the same entry's `capabilities` for
`chat` and each input you need, such as `image_input`, `audio_input` or
`video_input`. The `file_input` flag means native file support. The `pdf_input`
flag also includes OpenRouter's parser fallback. Discovery lists enabled
mappings. The chat request still needs key access and a funded group.

## Send a mixed message

Put the prompt and media in one nonempty `content` array. The Gateway preserves
the order of the parts. This request compares an image with a PDF. Replace
`your-chat-alias` and both URLs with values your provider can use. Sending
the request can incur charges.

```bash
curl "$CONDUIT_URL/v1/chat/completions" \
  -H "Authorization: Bearer $CONDUIT_VIRTUAL_KEY" \
  -H "Content-Type: application/json" \
  -d '{
    "model": "your-chat-alias",
    "messages": [{
      "role": "user",
      "content": [
        {"type": "text", "text": "Does the chart match the figures in the report?"},
        {"type": "image_url", "image_url": {"url": "https://example.com/chart.png"}},
        {"type": "file", "file": {"filename": "report.pdf", "file_data": "https://example.com/report.pdf"}}
      ]
    }]
  }'
```

## Content parts

| Route | Accepted parts |
| --- | --- |
| `POST /v1/chat/completions` | `text` for any role. User messages also accept `image_url`, `file` and `input_audio` (`wav` or `mp3`). Assistant messages can include `refusal`. |
| `POST /v1/conduit/chat/completions` | Adds `video_url`, audio formats `aiff`, `aac`, `ogg`, `flac`, `m4a`, `pcm16` and `pcm24`, and provider-specific parts with a nonempty `type`. |

Both routes validate known fields. For example, `image_url.detail` accepts
`auto`, `low` or `high`. If you get HTTP 400 with `error.code` set to
`invalid_chat_content`, use `error.param` to locate the bad part. For video,
switch to the Conduit route and add a part like this to the array.

```json
{"type":"video_url","video_url":{"url":"https://example.com/demo.mp4"}}
```

The configured provider must support each part. See the
[Gateway contract](../../Services/ConduitLLM.Gateway/openapi-gateway.json) for
the full schemas and [streaming](README.md#gateway-streaming) for event formats.

## OpenRouter media limits

The [OpenRouter adapter](../../Shared/ConduitLLM.Providers/Providers/OpenRouter/OpenRouterMultimodalValidator.cs)
accepts `text` and the four media parts below. It rejects other part types,
including `refusal`. It forwards remote URLs to the provider without fetching
them. Other providers can have different limits.

| Part | What to send |
| --- | --- |
| `image_url` | Set `url` to an HTTPS URL or a base64 data URL for PNG, JPEG, WebP or GIF. |
| `video_url` | Set `url` to an HTTPS URL or a base64 data URL for MP4, MPEG, QuickTime/MOV or WebM. |
| `input_audio` | Set `format` to a lowercase format the route accepts, such as `wav`. Put raw base64 in `data`, without a data URL prefix. |
| `file` | Provide exactly one source. Use `file_data` for an HTTPS URL or a `data:application/pdf;base64,` URL, or `file_id` for an ID issued by the provider. |

Inline media can contain up to **20 MiB decoded per part** and **50 MiB decoded
per request**. The encoded JSON must also fit the server and proxy body limits.

## PDF parsing and reuse

To request a specific OpenRouter parser, include `plugins` at the top level
alongside `model` and `messages`. This example shows the field by itself.

```json
{"plugins":[{"id":"file-parser","pdf":{"engine":"cloudflare-ai"}}]}
```

Check the provider's available engines and parsing charges before choosing one.
If `choices[].message.annotations` contains a `file` annotation, keep it with
the assistant message in subsequent requests so the provider can reuse the
parsed content. A provider error can also include
`error.metadata.file_annotations`. Keep these fields, media payloads and
signed URLs out of logs.
