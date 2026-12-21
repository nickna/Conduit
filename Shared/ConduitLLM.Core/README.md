# ConduitLLM.Core

Core orchestrates model calls and shares request models, pricing logic, cache
services and event handlers between Gateway and Admin. Start with the
[feature map](../../docs/architecture/README.md) to find the host that owns a
route and the tests that cover it.

## Follow a chat request

1. [Gateway Chat](../../Services/ConduitLLM.Gateway/Features/Chat/) validates
   the request and checks access to any requested function configurations.
   The caller supplies a model alias configured through WebAdmin or Admin.
2. [Conduit](Conduit.cs) implements [IConduit](Interfaces/IConduit.cs).
   It applies [context management](Services/ContextManager.cs) when enabled
   and asks [ILLMClientFactory](Interfaces/ILLMClientFactory.cs) for a chat
   client. [Providers](../ConduitLLM.Providers/README.md) resolves mappings
   and credentials and handles [routing and failover](../../docs/routing.md).
3. For configured functions, [discovery](Services/FunctionDiscoveryService.cs)
   builds the available tools. In [agentic mode](../../docs/api-guides/agentic-workflows.md),
   [AgenticOrchestrationService](Services/AgenticOrchestrationService.cs)
   delegates tool execution to [Functions](../ConduitLLM.Functions/README.md).
   Preserve cancellation and the virtual key identity across iterations.
4. Gateway owns the [HTTP stream](../../docs/api-guides/openapi-maintenance.md#gateway-streaming),
   [usage tracking](../../Services/ConduitLLM.Gateway/Usage/) and
   [billing](../../Services/ConduitLLM.Gateway/Billing/). Check
   [pricing rules](../../docs/architecture/pricing-rules.md) when changing
   how request or usage values reach settlement.

## Changing shared behavior

- Keep provider-specific wire formats in the adapter. For new JSON types,
  register the concrete types in the [owning serialization context](../../docs/decisions/0004-json-source-generation-contract-inventory.md)
  and test the producer and consumer. Regenerate contracts for HTTP changes.
- Request [named persistence operations](../../docs/architecture/persistence.md)
  through Persistence.Abstractions. Keep EF Core, database drivers and
  transport-specific dependencies outside [Core](ConduitLLM.Core.csproj).
- Publish events through [IEventBus](../ConduitLLM.Contracts/Messaging/IEventBus.cs)
  and implement [IEventHandler](../ConduitLLM.Contracts/Messaging/IEventHandler.cs)
  for consumers. The hosts use Wolverine with PostgreSQL. For handler or policy
  changes, [regenerate and verify both hosts](../../docs/operations/wolverine-static-code-generation.md).
  Check [cache invalidation](../../docs/operations/application-cache.md) on a warm reader.
- [Log exceptions once](../../docs/decisions/0005-exception-logging-ownership.md)
  where the outcome is decided. Preserve the original exception when propagating it.

Use the [Core tests](../../Tests/ConduitLLM.Tests/Core/) for focused coverage.
For changes that cross component boundaries, follow the
[contributor guide](../../AGENTS.md) and [CI checks](../../docs/operations/ci-validation.md).
