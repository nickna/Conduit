# Gateway and Admin ownership

Start with the host that receives the request. [Admin](../../Services/ConduitLLM.Admin/Program.cs)
and [Gateway](../../Services/ConduitLLM.Gateway/Endpoints/GatewayApiEndpoints.cs) list their routes explicitly.
Keep each feature's HTTP binding, use cases and response mapping together. Host startup owns
authentication, error formats, infrastructure requirements and native feature availability.

## Follow a change

| Feature | Admin writer | Event | Gateway consumer | Next read | Regression tests |
| --- | --- | --- | --- | --- | --- |
| Model mappings | [Mapping service](../../Services/ConduitLLM.Admin/Features/ModelMappings/AdminModelProviderMappingService.cs) | [ModelMappingChanged](../../Shared/ConduitLLM.Core/Events/DomainEvents.ModelConfiguration.cs) | [Mapping and discovery expiration](../../Services/ConduitLLM.Gateway/Consumers/ModelMappingCacheInvalidationHandler.cs) | [Cached mappings](../../Shared/ConduitLLM.Core/Services/FusionModelProviderMappingService.cs) over [the routing reader](../../Shared/ConduitLLM.Configuration/ModelProviderMappingReader.cs) | [Both routes](../../Tests/ConduitLLM.Tests/Admin/Endpoints/ModelProviderMappingEndpointsTests.cs), [cache](../../Tests/ConduitLLM.Tests/Core/Caching/FusionMappingCacheTests.cs) |
| Model prices | [Cost service](../../Services/ConduitLLM.Admin/Services/AdminModelCostService.cs) and [outbox](../../Shared/ConduitLLM.Messaging.Wolverine/ModelCostChangeOutbox.cs) | [ModelCostChanged](../../Shared/ConduitLLM.Core/Events/DomainEvents.ModelConfiguration.cs) | [Price invalidation](../../Services/ConduitLLM.Gateway/Consumers/ModelCostCacheInvalidationHandler.cs) | [Billing reader](../../Shared/ConduitLLM.Core/Services/FusionModelCostReader.cs) | [Warm Gateway](../../Tests/ConduitLLM.Tests/Admin/Services/ModelCostRepricingTests.cs), [PostgreSQL rollback](../../Tests/ConduitLLM.IntegrationTests/Tests/ModelCostOutboxTests.cs) |
| Function configuration | [Configuration endpoints](../../Services/ConduitLLM.Admin/Endpoints/FunctionConfigurationsEndpoints.cs) | [FunctionConfigurationChanged](../../Shared/ConduitLLM.Core/Events/DomainEvents.FunctionConfiguration.cs) | [Discovery expiration on both hosts](../../Shared/ConduitLLM.Core/Consumers/FunctionConfigurationCacheInvalidationHandler.cs) | [Tool discovery](../../Shared/ConduitLLM.Core/Services/FunctionDiscoveryService.cs) and [Chat validation](../../Services/ConduitLLM.Gateway/Endpoints/ChatEndpoints.Validation.cs) | [Access order](../../Tests/ConduitLLM.Tests/HostCompositionTests.Functions.cs), [store parity](../../Tests/ConduitLLM.IntegrationTests/Tests/FunctionExecutionConfigurationPersistenceParityTests.cs) |

Gateway wires its [cache subscriptions](../../Services/ConduitLLM.Gateway/Extensions/CacheInvalidationMessagingExtensions.cs)
alongside [subscriptions shared with Admin](../../Shared/ConduitLLM.Messaging.Wolverine/SharedCacheInvalidationMessagingExtensions.cs).
See [cache operations](../operations/application-cache.md) for delivery and expiration behavior.

## Feature entry points

- **Admin model mappings** — [ModelMappingsFeature](../../Services/ConduitLLM.Admin/Features/ModelMappings/ModelMappingsFeature.cs)
  registers standalone routes and attaches model-scoped routes to the existing [models group](../../Services/ConduitLLM.Admin/Endpoints/ModelEndpoints.cs).
  Both use the same [typed PATCH binding](../../Services/ConduitLLM.Admin/Features/ModelMappings/ModelProviderMappingMergePatch.cs).
- **Gateway images** — [ImageEndpointsRegistration](../../Services/ConduitLLM.Gateway/Features/Images/ImageEndpointsRegistration.cs)
  owns both route prefixes. [Generation](../../Services/ConduitLLM.Gateway/Features/Images/ImageGeneration.cs)
  invokes a provider or submits [ImageGenerationRequested](../../Shared/ConduitLLM.Core/Events/DomainEvents.ImageGeneration.cs)
  to the [worker](../../Shared/ConduitLLM.Core/Services/ImageGenerationOrchestrator.cs).
  [ImageMappings](../../Services/ConduitLLM.Gateway/Features/Images/ImageMappings.cs) builds usage and task responses.
  See [HTTP tests](../../Tests/ConduitLLM.Tests/Gateway/Endpoints/ImageEndpointsTests.cs).
- **Function persistence** — [Gateway registration](../../Services/ConduitLLM.Gateway/Extensions/FunctionServicesExtensions.cs)
  uses EF for managed requests. [Native registration](../../Services/ConduitLLM.Gateway/Extensions/NativeRuntimePersistenceExtensions.cs)
  selects Npgsql for the same operations. [ADR 0009](../decisions/0009-staged-native-persistence-refactor.md)
  lists parity requirements and supported workloads.

## Which project compiles it?

| Source or namespace | Compiling project |
| --- | --- |
| `ConduitLLM.Core.OpenApi` | [ConduitLLM.OpenApi](../../Shared/ConduitLLM.OpenApi/ConduitLLM.OpenApi.csproj) |
| Wolverine transport, readiness, topology and shared subscriptions, including `ConduitLLM.Configuration.Messaging.Wolverine` | [ConduitLLM.Messaging.Wolverine](../../Shared/ConduitLLM.Messaging.Wolverine/ConduitLLM.Messaging.Wolverine.csproj) |
| [Messaging backend selection](../../Shared/ConduitLLM.Configuration/Messaging/MessagingBackend.cs) and transport-neutral contracts | [ConduitLLM.Contracts](../../Shared/ConduitLLM.Contracts/ConduitLLM.Contracts.csproj) |
| [Mapping DTO conversions](../../Shared/ConduitLLM.Configuration/Extensions/ProviderMappingExtensions.cs), mapping repository interfaces and function entities | [ConduitLLM.Persistence.Abstractions](../../Shared/ConduitLLM.Persistence.Abstractions/ConduitLLM.Persistence.Abstractions.csproj) |
| [Readiness and tracing helpers](../../Shared/Hosting/HostMonitoringExtensions.cs) | Linked internally into [Admin](../../Services/ConduitLLM.Admin/ConduitLLM.Admin.csproj) and [Gateway](../../Services/ConduitLLM.Gateway/ConduitLLM.Gateway.csproj). Gateway owns [Redis readiness](../../Services/ConduitLLM.Gateway/Program.Monitoring.cs) and [additional instrumentation](../../Services/ConduitLLM.Gateway/Extensions/ObservabilityExtensions.cs). |
