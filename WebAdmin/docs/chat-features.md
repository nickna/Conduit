# Chat in WebAdmin

[ChatInterface](../src/app/chat/components/ChatInterface.tsx) selects a model
from Gateway discovery and exposes its parameters and capabilities. To set
up a model, follow [configure your first chat route](../../docs/configuration.md#configure-your-first-chat-route).

## Follow a message

1. [Chat input](../src/app/chat/components/ChatInput.tsx) collects the
   prompt and attachments. [ChatStreamingLogic](../src/app/chat/components/ChatStreamingLogic.ts)
   uses the active session's parameters and history setting and checks
   whether the selected model supports streaming.
2. The [chat adapter](../src/lib/client/gatewayChatStreamingAdapter.ts)
   builds the request, including [multimodal content](../../docs/api-guides/multimodal-chat.md).
   It sends JSON or requests server-sent events from
   `/v1/conduit/chat/completions` through the [Gateway client](GATEWAY_API_BOUNDARY.md).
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
grants. The token counter estimates image attachments in drafts and history
until the provider reports usage.

## Functions

Choose granted functions under **Chat Settings → Functions**. The selected
model must support function calling. The
[discovery hook](../src/hooks/useDiscoveredFunctions.ts) uses the WebAdmin
virtual key's [function grants](VIRTUAL-KEY-MANAGEMENT.md#function-access).
See [agentic workflows](../../docs/api-guides/agentic-workflows.md) for
execution modes, progress events and costs.

When changing chat, test the [UI](../src/app/chat/components/ChatInterface.test.tsx),
[send and retry flow](../src/app/chat/components/ChatFlow.test.tsx),
[attachments](../src/app/chat/components/AttachmentUpload.test.tsx),
[adapter](../src/lib/client/__tests__/gatewayChatStreamingAdapter.test.ts)
and [parser](../src/lib/gateway-api/__tests__/streaming.test.ts) as applicable.
