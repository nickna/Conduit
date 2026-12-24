# ConduitLLM.Core

[Conduit](Conduit.cs) implements [IConduit](Interfaces/IConduit.cs) and
coordinates model calls. Core also contains request and usage models, pricing,
caches and [domain events](Events/). See the [shared library guide](../README.md)
for persistence, messaging and dependencies.

## Follow a chat request

1. [Gateway Chat](../../Services/ConduitLLM.Gateway/Features/Chat/ChatEndpoints.cs)
   checks access to requested function configurations and uses global
   defaults for omitted agentic settings. For [direct .NET calls](../../Tests/ConduitLLM.Tests/Core/ConduitAgenticDefaultsTests.cs)
   with configured functions, Core defaults to agentic mode with a limit
   of five iterations.
2. After optional [context management](Services/ContextManager.cs), Conduit
   asks [ILLMClientFactory](Interfaces/ILLMClientFactory.cs) for a chat client.
   The [provider factory](../ConduitLLM.Providers/README.md#select-a-client)
   resolves the model alias and credentials for [routing and failover](../../docs/routing.md).
3. For configured functions, [discovery](Services/FunctionDiscoveryService.cs)
   builds the available tools. In [agentic mode](../../docs/api-guides/agentic-workflows.md),
   [AgenticOrchestrationService](Services/AgenticOrchestrationService.cs)
   delegates tool execution to [Functions](../ConduitLLM.Functions/README.md).
   Preserve cancellation and the virtual key identity across iterations.
4. Gateway owns the [HTTP stream](../../docs/api-guides/README.md#gateway-streaming),
   [usage tracking](../../Services/ConduitLLM.Gateway/Usage/) and
   [billing](../../Services/ConduitLLM.Gateway/Billing/). Check
   [pricing rules](../../docs/architecture/pricing-rules.md) when changing
   how request or usage values reach settlement.

## Preserve routing when trimming context

With automatic context management enabled, `ApplyContextManagementAsync`
prefers `MaxInputTokens` on the provider type association, then the base
model's limit. Without either limit, it passes the request through.

If trimming creates a new [ChatCompletionRequest](Models/ChatCompletionRequest.cs),
use `CopyRuntimeStateTo` to preserve routing affinity, prompt caching intent
and accounting callbacks. Keep server state off the wire. Copy routing
results back to the original request even on failure, cancellation or early
stream disposal. [Gateway's routing tests](../../Tests/ConduitLLM.Tests/Gateway/Endpoints/ChatContextRoutingTests.cs)
check which mapping reaches billing and logs.

## Account for each provider call

- An agentic turn can switch mappings between calls. `SelectedMappingId`
  shows only the latest selection. Without function configurations,
  `ProviderCallMappings` stays null. With them, Core records an invocation
  only if `SelectedMappingId` has a value when the response arrives or a
  stream chunk is read. It keeps the first mapping recorded for that stream.
  A failure before the first response or chunk leaves no entry. A custom
  client factory that never sets the ID also leaves no entry, even on success.
- [Gateway accounting](../../Services/ConduitLLM.Gateway/Usage/RequestAccountingContext.cs)
  tracks the invocation through `ProviderInvocationStarting` and records the
  route through `ProviderRouteSelected` before each attempt. This preserves
  the route even if the call is interrupted before a response arrives.
  Pending tool calls at the iteration limit can trigger one more model call.
  Include its usage.
- Within one stream, [`Usage.WithStreamingUpdate`](Models/Usage.cs) merges
  snapshots. A provider can revise an earlier count to zero. Sum usage
  across calls and avoid counting repeated snapshots twice.
- Use `Usage.CopyForBilling()` when adding [pricing inputs](Services/PricingRuleInputs.cs)
  to preserve the original provider usage and server-only fields. Keep
  [price objects private to each caller](../../docs/decisions/0010-gateway-pricing-ownership.md).
- [Gateway's observers](../../Services/ConduitLLM.Gateway/Features/Chat/ChatEndpoints.Streaming.cs)
  receive usage before Core yields each chunk. A finish reason can precede
  another usage report. Mark the invocation complete only after normal
  stream exhaustion and disposal. For interrupted calls, preserve observed
  usage and follow [streaming reconciliation](../../docs/operations/indeterminate-streaming-usage.md).

Run the [usage](../../Tests/ConduitLLM.Tests/Core/ConduitAgenticUsageTests.cs)
and routing tests from the repository root.

```powershell
dotnet test Tests/ConduitLLM.Tests --filter 'FullyQualifiedName~ConduitAgenticUsageTests|FullyQualifiedName~ChatContextRoutingTests'
```
