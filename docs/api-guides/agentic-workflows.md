# Run configured functions in chat

Use **agentic mode** when the Gateway can safely execute a model's tool calls
and feed the results back to the model. Use **manual mode** when your application
must approve an action, validate arguments or control the order of execution.
This example gives a chat model access to a single Exa search configuration.

## Grant access

Choose a chat model alias that supports tool calling and an existing
[key group](../concepts.md#the-core-objects) with sufficient balance. In the
[Admin API](../../Services/ConduitLLM.Admin/openapi-admin.json), check
`GET /v1/admin/function-configurations` for an enabled search configuration.
If needed, add a credential with `POST /v1/admin/function-credentials`.
Keep credentials out of prompts, tool descriptions and logs.

Replace group ID `3`, function configuration ID `7` and `your-chat-alias` in
these examples with values from your deployment. Send both request bodies
as `application/json`.

From a trusted server, send `POST /v1/admin/virtual-keys` with
`X-Master-Key: <master-key>`. The new virtual key lets the agent use only the
listed model and function. An empty or omitted function list grants no function access.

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
for Gateway calls. Verify access with `GET /v1/conduit/discovery/functions`
before making a billable chat request.

## Run a search

Send `POST /v1/conduit/chat/completions` to the Gateway.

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

The Gateway builds the tool list from the requested integer IDs, replacing
any supplied `tools`. The model may answer directly. If it requests a search,
the Gateway executes it and sends the result back for the next model turn.
Check `choices[0].message` for the answer and `agentic_metrics.function_calls`
for execution IDs, success and cost. The Gateway omits `total_llm_cost` and
`total_cost` when it cannot resolve pricing.

The [chat request model](../../Shared/ConduitLLM.Core/Models/ChatCompletionRequest.cs)
and [end-to-end search fixture](../../Tests/ConduitLLM.GatewayNativeAotTests/NativeFunctionExecutionProbe.Agentic.cs)
show the Conduit extensions. The [Gateway OpenAPI schema](../../Services/ConduitLLM.Gateway/openapi-gateway.json)
omits these fields. Use a raw JSON request if your client drops them.

## Control execution and cost

- For manual handling, set `enable_agentic_mode` to `false`. Inspect the returned
  `tool_calls` before executing anything. Validate permissions and arguments,
  then include the assistant message and a `tool` message for each call with
  its matching `tool_call_id` in the next request. Report a denial for any
  rejected action.
- In automatic mode, [the orchestrator](../../Shared/ConduitLLM.Core/Services/AgenticOrchestrationService.cs)
  can run several calls in parallel. It runs them sequentially when arguments
  reference another call's ID. Use separate turns when one call needs data
  from another. Treat external results as untrusted input.
- Check `GET /v1/admin/global-settings` for deployment overrides. The
  [defaults](../../Services/ConduitLLM.Admin/Services/GlobalSettingDefinitionRegistry.cs)
  are `Agentic.DefaultEnabled=true`, `Agentic.MinIterations=1` and
  `Agentic.MaxIterations=5`. The request limit must fall between the configured
  minimum and maximum. Omitting it selects the maximum.
- One iteration can execute several functions. At the limit, the Gateway can
  make an additional model call to finish the answer. Budget for both model
  and function charges against the key group's balance.

## Watch progress and diagnose failures

Set `stream` to `true` on the Conduit route for named `tool-executing` and
`tool-result` events. The [standard chat stream](openapi-maintenance.md#gateway-streaming)
uses OpenAI chunks without those events. On [Native AOT](../operations/gateway-native-aot-feature-matrix.md),
agentic chat support covers non-streaming configured Exa search.

| Symptom | What to check |
| --- | --- |
| `403 function_not_allowed` | Confirm the virtual key has access to every requested configuration ID. |
| `400` for configuration IDs or iterations | Check that each ID exists, is enabled and uses an integer. Check the configured iteration range. |
| Repeated calls or no useful result | Review the prompt, function descriptions and `agentic_metrics.function_calls`. Use manual mode to inspect the proposed arguments. |
| Timeout or uncertain outcome | Record `x-request-id`. If you have a `function_execution_id`, use the same virtual key to check `GET /v1/conduit/functions/executions/{executionId}` before retrying. |

Replaying a chat can repeat side effects and charges. For **direct** function
calls, `POST /v1/conduit/functions/execute` supports `Idempotency-Key`. Reuse
the same key and payload for a retry. See [execution recovery](function-resources.md#retrying-an-execution)
for in-progress and uncertain outcomes.
