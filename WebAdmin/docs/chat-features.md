# Chat in WebAdmin

Open `/chat` to try a model with the [WebAdmin virtual key](VIRTUAL-KEY-MANAGEMENT.md).
Chat requests can incur model and tool charges. [Model discovery](../src/app/chat/hooks/useDiscoveryModels.ts)
asks Gateway for models with the `chat` capability.

- **Could not load chat models** means discovery failed. Retry the lookup
  and check [Gateway access](GATEWAY_API_BOUNDARY.md).
- **No models available** means discovery returned an empty list. Check
  [model mappings](../../docs/configuration.md#configure-your-first-chat-route)
  and the key's allowed models.

Use **Expand Controls** to leave compact mode. **Chat Settings** contains
the system prompt, output limits, response format and streaming switch.
[Model Parameters](../src/app/chat/components/ChatInterface.tsx) appears when
the selected model publishes additional controls.

## Attachments and history

[Chat input](../src/app/chat/components/ChatInput.tsx) sends on Enter. Use
Shift+Enter for a new line. **Send with history** is on by default, so
subsequent requests include prior turns and their attachments, even after
switching models. Turn history off to send only the current turn and the
configured system prompt. **Clear chat history** removes the visible conversation.

The [attachment picker](../src/app/chat/components/AttachmentUpload.tsx) follows
model capabilities. **Attach** limits each image or audio file to 10 MiB
and each PDF or video to 20 MiB. **URL** accepts public HTTPS links for
images, PDFs and video. Audio uses a local file. For PDFs, review **PDF parser**
before sending. Mistral OCR can add per-page charges. Gateway and providers
also enforce [multimodal input limits](../../docs/api-guides/multimodal-chat.md).

## Follow a message

1. [ChatStreamingLogic](../src/app/chat/components/ChatStreamingLogic.ts)
   combines session settings, model parameters and selected functions.
   If discovery reports `chat_stream: false`, the streaming switch is disabled.
2. The [chat adapter](../src/lib/client/gatewayChatStreamingAdapter.ts)
   sends `POST /v1/conduit/chat/completions` through the [Gateway client](GATEWAY_API_BOUNDARY.md).
   With **Streaming** off, it reads one JSON response. With streaming on,
   it consumes server-sent events.
3. The [stream parser](../src/lib/gateway-api/streaming.ts) handles chunks
   and named events. Preserve reasoning, tool progress, errors and final
   metrics. A `tool_calls` finish reason can occur midstream. See the
   [Gateway stream contract](../../docs/api-guides/openapi-maintenance.md#gateway-streaming).

## Stop and retry

You can prepare the next message and its attachments during generation. Enter
keeps the draft until the active request ends. **Stop** aborts the browser's
request. Work already performed can still incur charges.

After a rate limit response, **Retry** sends the failed prompt and attachments
once, using only the earlier turns if history is enabled. The answer replaces
the error in the conversation. A retry uses the current model and function
grants. If a draft contains attachments the model cannot accept, remove
them or select another model. If earlier turns contain incompatible files,
turn off **Send with history** or select a compatible model.

**PDF parser** applies to every PDF in the outgoing request, including
history. Mistral OCR incurs per-page charges. The setting resets to **Auto**
after sending. Auto omits the explicit parser plugin.

**Show request preview** displays the request structure with prompts,
file data and URLs redacted. The context estimate uses the current system
prompt, included history and draft. It estimates text and images only.
Each response displays its own reported usage separately.

## Functions

Open **Chat Settings → Functions** on a model with `function_calling` enabled.
[Function discovery](../src/hooks/useDiscoveredFunctions.ts) lists enabled
configurations granted to the WebAdmin key. If discovery fails, ordinary
chat remains available. A `function_not_allowed` response clears the selection
and refreshes discovery. Check the [key's function grants](VIRTUAL-KEY-MANAGEMENT.md#function-access)
before selecting functions again.

The adapter sends the selected `function_configuration_ids`. When the
request omits `enable_agentic_mode`, [Gateway](../../Services/ConduitLLM.Gateway/Features/Chat/ChatEndpoints.cs)
uses [`Agentic.DefaultEnabled`](../../Shared/ConduitLLM.Configuration/Services/GlobalSettingsCacheService.cs).
It defaults to true, so Gateway can run tools and call the model again.
With execution disabled, WebAdmin displays returned tool calls. For
application-controlled execution, see [agentic workflows](../../docs/api-guides/agentic-workflows.md).

## Incomplete responses

The adapter uses `metrics-final` for usage and timing. If the stream ends
without those metrics, the UI can show text without token counts. An in-stream
error goes to the error card. Observe `Retry-After` for a 429. **Retry** sends
a new request. If the provider may have run, [check usage](../../docs/operations/indeterminate-streaming-usage.md)
before repeating the work.

When changing chat, test [model and function selection](../src/app/chat/components/ChatInterface.test.tsx),
[send and retry flow](../src/app/chat/components/ChatFlow.test.tsx),
[attachments](../src/app/chat/components/AttachmentUpload.test.tsx),
[JSON and streaming responses](../src/lib/client/__tests__/gatewayChatStreamingAdapter.test.ts)
and [SSE parsing](../src/lib/gateway-api/__tests__/streaming.test.ts).
