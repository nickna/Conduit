# Run configured functions in chat

In **agentic mode**, Gateway executes the model's tool calls and sends the
results back to the model. Choose [manual mode](#approve-calls-in-your-application)
if your application must approve actions or validate arguments first.
If you already know which function to run, [call it directly](function-resources.md).

## Grant access

This example grants access to one Exa search configuration. Replace
`your-chat-alias` with a model alias that supports tools, `3` with the ID
of a funded [key group](../concepts.md#the-core-objects) and `7` with the ID
of an enabled search from `GET /v1/admin/function-configurations`.
Check that the provider has an enabled credential. Add one through
`POST /v1/admin/function-credentials` if needed.

From a trusted server, send `POST /v1/admin/virtual-keys` to
[Admin](README.md) with `X-Master-Key: <master-key>` and
`Content-Type: application/json`. Omitting `functionConfigurationIds` or sending
an empty list grants the new key no function access.

```json
{
  "keyName": "research-assistant",
  "virtualKeyGroupId": 3,
  "allowedModels": ["your-chat-alias"],
  "functionConfigurationIds": [7],
  "rateLimitRpm": 30
}
```

Store the returned `virtualKey` securely. Use `Authorization: Bearer <virtual-key>`
for Gateway calls. Verify that `GET /v1/conduit/discovery/functions` lists
the search before making a billable chat request. Keep credentials out of
prompts, tool descriptions and logs.

## Run a search

Send `POST /v1/conduit/chat/completions` to Gateway as JSON. The
[Gateway contract](../../Services/ConduitLLM.Gateway/openapi-gateway.json)
omits three [chat extensions](../../Shared/ConduitLLM.Core/Models/ChatCompletionRequest.cs).
Use raw JSON if your client drops `function_configuration_ids`,
`enable_agentic_mode` or `max_agentic_iterations`.

```json
{
  "model": "your-chat-alias",
  "messages": [
    {
      "role": "user",
      "content": "Search for the PostgreSQL release notes and summarize the latest release with a source link."
    }
  ],
  "function_configuration_ids": [7],
  "enable_agentic_mode": true,
  "max_agentic_iterations": 2,
  "stream": false
}
```

Gateway replaces any supplied `tools` with tools from the requested configuration
IDs. The model may answer directly. Both chat routes accept `tool_choice` as
`"none"`, `"auto"`, `"required"` or a named function such as
`{"type":"function","function":{"name":"my_search"}}`. Use the tool name
exposed to the model. Malformed choices return `400`.

Read `choices[0].message` for the answer. Check `agentic_metrics.function_calls`
for each call's `success`, `cost` and, when available, `function_execution_id`.
A failed search can still lead to an assistant reply. The
[search fixture](../../Tests/ConduitLLM.GatewayNativeAotTests/NativeFunctionExecutionProbe.Agentic.cs)
shows one search followed by a final reply.

## Approve calls in your application

1. Set `enable_agentic_mode` to `false` on **every turn**. Inspect
   `choices[0].message.tool_calls` for proposed actions.
2. Check each function name against your allowlist. Parse `function.arguments`
   as JSON and validate permissions and inputs before executing an approved call.
3. Append the assistant message to `messages`, then one `tool` message per call.
   Set `tool_call_id` to that call's `id` and `content` to its result or a denial.
   Send the updated conversation and repeat if the model requests more calls.

## Control execution and cost

Check `GET /v1/admin/global-settings` for overrides. The
[defaults](../../Services/ConduitLLM.Admin/Services/GlobalSettingDefinitionRegistry.cs)
are `Agentic.DefaultEnabled=true`, `Agentic.MinIterations=1` and
`Agentic.MaxIterations=5`. Set `max_agentic_iterations` within this range.
Omitting it selects the configured maximum.

One iteration can run several functions in parallel. The
[orchestrator](../../Shared/ConduitLLM.Core/Services/AgenticOrchestrationService.cs)
runs calls sequentially if arguments reference another call's ID. Use separate
turns when one call needs another's output. Treat results as untrusted input.
At the limit, Gateway can make an extra model call to finish the answer.
Budget for both model and function charges. Unresolved pricing can leave
`total_llm_cost` or `total_cost` absent from `agentic_metrics`.

## Watch progress and diagnose failures

Set `stream` to `true` on the [Conduit chat route](README.md#gateway-streaming).
Match `tool-executing` events by `tool_call_id`. The same event carries
`status` values `started`, `completed` and `failed`. The standard route omits
these events. [NativeAOT canaries](../operations/gateway-native-aot-feature-matrix.md)
support non-streaming agentic Exa search only.

| Symptom | What to check |
| --- | --- |
| `403 function_not_allowed` | Confirm the virtual key has access to every requested configuration ID. |
| `400` for configuration IDs or iterations | Use integer IDs for enabled configurations and check the iteration range. |
| Timeout or disconnect | Record `x-request-id`. Use any `function_execution_id` to [inspect the execution](function-resources.md#inspect-an-execution) with the same virtual key. |

Replaying chat can repeat side effects and charges. The
[direct execution retry protocol](function-resources.md#retrying-an-execution)
does not cover chat.
