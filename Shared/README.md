# Shared libraries

Use the [service guide](../Services/README.md) to start Admin and Gateway
and the [feature map](../docs/architecture/README.md) to locate an HTTP route.
Follow the call into the libraries below. Some types keep older namespaces,
so check [which project compiles the file](../docs/architecture/README.md#which-project-compiles-it)
before adding a reference.

## Follow a request

| Work on | Start here | Check alongside it |
| --- | --- | --- |
| Client IP, request limits or health probes | [Security](ConduitLLM.Security/README.md) | Each API's middleware order and credential handling |
| Chat, context management or streaming usage | [Core](ConduitLLM.Core/README.md) | [Gateway accounting](../Services/ConduitLLM.Gateway/Usage/) |
| Routing, credentials or provider wire formats | [Providers](ConduitLLM.Providers/README.md) | [Routing and failover](../docs/routing.md) |
| Tool schemas, execution or replay | [Functions](ConduitLLM.Functions/README.md) | [Gateway function endpoints](../Services/ConduitLLM.Gateway/Features/Functions/) |
| Token estimates | [Tokenization](ConduitLLM.Tokenization/Services/TiktokenCounter.cs) | [Encoding selection](ConduitLLM.Tokenization/Services/TokenizerEncodingMap.cs) and [golden tests](../Tests/ConduitLLM.Tests/Core/Services/TiktokenCounterGoldenTests.cs) |
| Media or batch objects | [Media registration](ConduitLLM.Media/MediaServiceCollectionExtensions.cs) | [Private batch storage](../docs/operations/batch-rollout.md#private-storage) |
| Hub protocols and notifications | [SignalR](ConduitLLM.SignalR/Extensions/SignalRConfigurationExtensions.cs) | [Gateway event streams](../docs/monitoring.md#real-time-event-streams) |

## Follow a write

1. Find the operation in [Persistence.Abstractions](ConduitLLM.Persistence.Abstractions/).
   Compare the [managed EF implementation](ConduitLLM.Configuration/README.md)
   with the [typed Npgsql adapter](ConduitLLM.Persistence.Npgsql/) where the
   native profile uses one. Check [registration](ConduitLLM.Persistence.Composition/)
   and the [PostgreSQL parity requirements](../docs/architecture/persistence.md).
2. If the write publishes an event, trace [`IEventBus`](ConduitLLM.Contracts/Messaging/IEventBus.cs)
   through [Wolverine](ConduitLLM.Messaging.Wolverine/) to the
   [`IEventHandler<T>`](ConduitLLM.Contracts/Messaging/IEventHandler.cs).
   Identify which writes share a transaction with the outgoing message.
   For handler changes, [regenerate and verify both hosts](../docs/operations/wolverine-static-code-generation.md).
3. [Trace the next read](../docs/architecture/README.md#follow-a-change) with
   a populated cache. Check that Gateway sees the committed change and
   [charges the intended group](../docs/concepts.md#how-spend-works) for billable work.

## Verify a change

- Check [allowed references](../scripts/architecture/project-edges.json) and
  [transitive dependencies](../docs/operations/aot-dependency-boundaries.md#verify-a-change).
  Build with `dotnet build Conduit.slnx` from the repository root and select
  the relevant [test suites](../Tests/README.md#choose-a-suite).
- For wire changes, check the [JSON contexts](../docs/decisions/0004-json-source-generation-contract-inventory.md)
  and [OpenAPI transformers](ConduitLLM.OpenApi/). [Verify the contracts and clients](../docs/api-guides/openapi-maintenance.md#maintaining-documentation)
  together.
- [Log an exception once](../docs/decisions/0005-exception-logging-ownership.md)
  where the caller decides how to handle the failure. Keep credentials and
  raw provider payloads out of diagnostics.
- Both hosts compile [HostMonitoringExtensions.cs](Hosting/HostMonitoringExtensions.cs)
  directly. Check [host monitoring tests](../Tests/ConduitLLM.Tests/HostMonitoringTests.cs)
  and [metrics and tracing](../docs/monitoring.md#metrics-and-tracing) after edits.
