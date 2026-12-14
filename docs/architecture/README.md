# Gateway and Admin ownership

Start with the host that receives the request. [Admin](../../Services/ConduitLLM.Admin/Program.cs)
and [Gateway](../../Services/ConduitLLM.Gateway/Endpoints/GatewayApiEndpoints.cs) list their routes explicitly.
Keep each feature's HTTP binding, use cases and response mapping together. Host startup owns
authentication, error formats, infrastructure requirements and native feature availability.

## Follow a change

| Feature | Admin writer | Event | Gateway consumer | Next read | Regression tests |
| --- | --- | --- | --- | --- | --- |
| Virtual keys | [Key service](../../Services/ConduitLLM.Admin/Features/VirtualKeys/AdminVirtualKeyService.cs) and [shared writes](../../Shared/ConduitLLM.Core/Services/VirtualKeyServiceBase.cs) | [Key events](../../Shared/ConduitLLM.Core/Events/DomainEvents.VirtualKey.cs) | [Invalidation handler](../../Services/ConduitLLM.Gateway/EventHandlers/VirtualKeyCacheInvalidationHandler.cs) and [batch queue](../../Shared/ConduitLLM.Core/Services/BatchCacheInvalidationService.cs) | [Cached key lookup](../../Services/ConduitLLM.Gateway/Services/CachedApiVirtualKeyService.cs) | [Delivery](../../Tests/ConduitLLM.Tests/Gateway/EventHandlers/VirtualKeyCacheInvalidationHandlerTests.cs), [queue](../../Tests/ConduitLLM.Tests/Core/Services/BatchCacheInvalidationServiceTests.cs) |
| Model mappings | [Mapping service](../../Services/ConduitLLM.Admin/Features/ModelMappings/AdminModelProviderMappingService.cs) | [ModelMappingChanged](../../Shared/ConduitLLM.Core/Events/DomainEvents.ModelConfiguration.cs) | [Mapping and discovery expiration](../../Services/ConduitLLM.Gateway/Consumers/ModelMappingCacheInvalidationHandler.cs) | [Cached mappings](../../Shared/ConduitLLM.Core/Services/FusionModelProviderMappingService.cs) over [the routing reader](../../Shared/ConduitLLM.Configuration/ModelProviderMappingReader.cs) | [Both routes](../../Tests/ConduitLLM.Tests/Admin/Endpoints/ModelProviderMappingEndpointsTests.cs), [cache](../../Tests/ConduitLLM.Tests/Core/Caching/FusionMappingCacheTests.cs) |
| Model prices | [Cost service](../../Services/ConduitLLM.Admin/Features/ModelCosts/AdminModelCostService.cs) and [outbox](../../Shared/ConduitLLM.Messaging.Wolverine/ModelCostChangeOutbox.cs) | [ModelCostChanged](../../Shared/ConduitLLM.Core/Events/DomainEvents.ModelConfiguration.cs) | [Price invalidation](../../Services/ConduitLLM.Gateway/Consumers/ModelCostCacheInvalidationHandler.cs) | [Billing reader](../../Shared/ConduitLLM.Core/Services/FusionModelCostReader.cs) | [Warm Gateway](../../Tests/ConduitLLM.Tests/Admin/Services/ModelCostRepricingTests.cs), [PostgreSQL rollback](../../Tests/ConduitLLM.IntegrationTests/Tests/ModelCostOutboxTests.cs) |
| Function configuration | [Configuration endpoints](../../Services/ConduitLLM.Admin/Features/Functions/FunctionConfigurationsEndpoints.cs) | [FunctionConfigurationChanged](../../Shared/ConduitLLM.Core/Events/DomainEvents.FunctionConfiguration.cs) | [Discovery expiration on both hosts](../../Shared/ConduitLLM.Core/Consumers/FunctionConfigurationCacheInvalidationHandler.cs) | [Tool discovery](../../Shared/ConduitLLM.Core/Services/FunctionDiscoveryService.cs) and [Chat validation](../../Services/ConduitLLM.Gateway/Features/Chat/ChatEndpoints.Validation.cs) | [Access order](../../Tests/ConduitLLM.Tests/HostCompositionTests.Functions.cs), [store parity](../../Tests/ConduitLLM.IntegrationTests/Tests/FunctionExecutionConfigurationPersistenceParityTests.cs) |

Gateway wires its [cache subscriptions](../../Services/ConduitLLM.Gateway/Extensions/CacheInvalidationMessagingExtensions.cs)
alongside [subscriptions shared with Admin](../../Shared/ConduitLLM.Messaging.Wolverine/SharedCacheInvalidationMessagingExtensions.cs).
See [cache operations](../operations/application-cache.md) for delivery and expiration behavior.

## Follow a request

| Request | Where the decision lives | Regression tests |
| --- | --- | --- |
| Admin pricing simulation and Gateway settlement | [Rule inputs and compatibility](pricing-rules.md) describes how [Core](../../Shared/ConduitLLM.Core/Services/PricingRuleInputs.cs) derives condition keys from requested or delivered usage. | [Template, preview and charge parity](../../Tests/ConduitLLM.Tests/Admin/Endpoints/PricingRuleParityTests.cs) |
| Scheduled billing price | [Managed selection](../../Shared/ConduitLLM.Configuration/Services/ModelCostReader.cs) returns the current price and the next transition. [Cache reads](../../Shared/ConduitLLM.Core/Services/FusionModelCostReader.cs) honor that deadline even for a missing price. Admin catalog listings retain inactive rows. | [Price transitions](../../Tests/ConduitLLM.Tests/Admin/Services/ModelCostRepricingTests.cs), [cache behavior](../../Tests/ConduitLLM.Tests/Core/Caching/FusionPricingCacheTests.cs) |
| Discovery by capability | [Gateway discovery](../../Services/ConduitLLM.Gateway/Features/Discovery/) and [Admin preview](../../Services/ConduitLLM.Admin/Features/VirtualKeys/AdminVirtualKeyService.Discovery.cs) use the [projector](../../Shared/ConduitLLM.Persistence.Composition/Services/DiscoveryModelProjector.cs). [Capabilities](../../Shared/ConduitLLM.Core/Services/DiscoveryCapabilities.cs) defines public filter names, aliases and matching rules. | [Gateway catalog](../../Tests/ConduitLLM.Tests/Gateway/Endpoints/DiscoveryEndpointsPricingTests.cs), [Admin preview](../../Tests/ConduitLLM.Tests/Admin/Services/AdminVirtualKeyServiceTests.Discovery.cs) |
| Direct function execution | [Admission](../../Services/ConduitLLM.Gateway/Features/Functions/FunctionExecutionAdmissionFilter.cs) looks up a retry once. [The endpoint](../../Services/ConduitLLM.Gateway/Features/Functions/FunctionsEndpoints.cs) checks current access before replay. [The execution service](../../Shared/ConduitLLM.Functions/Services/FunctionExecutionService.Idempotency.cs) owns claims and fingerprint checks. | [Replay and contention](../../Tests/ConduitLLM.IntegrationTests/Tests/FunctionIdempotencyPersistenceParityTests.cs) |
| Admin notification and execution history | [Notifications](../../Services/ConduitLLM.Admin/Features/Notifications/) and [Functions](../../Services/ConduitLLM.Admin/Features/Functions/) request one page and a count. The repositories apply a stable sort before paging. | [HTTP responses](../../Tests/ConduitLLM.Tests/Admin/Endpoints/AdminHistoryEndpointTests.cs), [repository paging](../../Tests/ConduitLLM.Tests/Configuration/Repositories/AdminPaginationRepositoryTests.cs) |

## Feature entry points

Each host lists its routes and registrations explicitly. Existing namespaces remain stable
when a file moves into a feature folder. Shared accounting stays in Gateway's
[Billing](../../Services/ConduitLLM.Gateway/Billing/) and [Usage](../../Services/ConduitLLM.Gateway/Usage/) folders.

| Host | Feature folders | Where to start |
| --- | --- | --- |
| Gateway | [Chat](../../Services/ConduitLLM.Gateway/Features/Chat/), [Responses](../../Services/ConduitLLM.Gateway/Features/Responses/), [Images](../../Services/ConduitLLM.Gateway/Features/Images/), [Functions](../../Services/ConduitLLM.Gateway/Features/Functions/), [Batches](../../Services/ConduitLLM.Gateway/Features/Batches/), [Discovery](../../Services/ConduitLLM.Gateway/Features/Discovery/), [Videos](../../Services/ConduitLLM.Gateway/Features/Videos/), [Audio](../../Services/ConduitLLM.Gateway/Features/Audio/), [Tasks](../../Services/ConduitLLM.Gateway/Features/Tasks/), [Spend notifications](../../Services/ConduitLLM.Gateway/Features/SpendNotifications/) | [HTTP handlers](../../Services/ConduitLLM.Gateway/Endpoints/GatewayEndpointServiceCollectionExtensions.cs) and [runtime services](../../Services/ConduitLLM.Gateway/Program.RuntimeServices.cs) |
| Admin | [Virtual keys](../../Services/ConduitLLM.Admin/Features/VirtualKeys/), [Model mappings](../../Services/ConduitLLM.Admin/Features/ModelMappings/), [Model costs](../../Services/ConduitLLM.Admin/Features/ModelCosts/), [Providers](../../Services/ConduitLLM.Admin/Features/Providers/), [Media lifecycle](../../Services/ConduitLLM.Admin/Features/MediaLifecycle/), [Models](../../Services/ConduitLLM.Admin/Features/Models/), [Functions](../../Services/ConduitLLM.Admin/Features/Functions/), [IP filters](../../Services/ConduitLLM.Admin/Features/IpFilters/), [Notifications](../../Services/ConduitLLM.Admin/Features/Notifications/), [Analytics](../../Services/ConduitLLM.Admin/Features/Analytics/) | [HTTP handlers](../../Services/ConduitLLM.Admin/Program.Composition.cs) and [runtime services](../../Services/ConduitLLM.Admin/Program.Services.cs) |

- **Admin model mappings** — [ModelMappingsFeature](../../Services/ConduitLLM.Admin/Features/ModelMappings/ModelMappingsFeature.cs)
  registers standalone routes and attaches model-scoped routes to the existing [models group](../../Services/ConduitLLM.Admin/Features/Models/ModelEndpoints.cs).
  Both use the same [typed PATCH binding](../../Services/ConduitLLM.Admin/Features/ModelMappings/ModelProviderMappingMergePatch.cs).
  [Provider sync](../../Services/ConduitLLM.Admin/Features/Providers/AdminProviderSyncService.cs)
  also uses the conditional mapping writer. The approval ID belongs to one provider, model and proposal.
  A changed proposal gets a new ID. [Identifier overrides](../../Services/ConduitLLM.Admin/Features/Models/ModelIdentifierChanges.cs)
  apply to the provider association and publish a model change for discovery and routing caches.
- **Provider credentials** — Admin and the provider service use the [credential writer](../../Shared/ConduitLLM.Configuration/Services/ProviderCredentialWriter.cs).
  The store promotes and demotes keys in a transaction. The caller sends the returned event after success.
- **Task cancellation** — [AsyncTaskCancellation](../../Services/ConduitLLM.Gateway/Features/Tasks/AsyncTaskCancellation.cs)
  verifies ownership and asks the task service to commit the transition before signalling workers.
  The [terminal writer](../../Shared/ConduitLLM.Messaging.Wolverine/MediaTaskTerminalWriter.cs) commits the
  remote cancellation message in the same transaction as the task state. Workers check persisted state
  before interrupting a job. A lost lease also stops the specific execution on its next heartbeat.
  An unresolved provider call stays [indeterminate](../operations/indeterminate-media-tasks.md).
  [Retention settings](../../Shared/ConduitLLM.Core/Options/AsyncTaskRetentionOptions.cs) apply to
  scheduled cleanup in Gateway and manual cleanup in Admin.
- **Media spending** — [Workers](../../Shared/ConduitLLM.Core/Services/Abstractions/MediaGenerationOrchestrator.cs)
  share one [spending reservation](../../Shared/ConduitLLM.Configuration/Services/BatchSpendUpdateService.cs)
  per task. Each worker releases only its own claim. If a task fails or stops before provider invocation,
  the terminal writer captures the current claims under the task lock and releases them after commit.
  A later retry keeps its own claim. A committed debit clears the reservation.
- **Gateway images** — [ImageEndpointsRegistration](../../Services/ConduitLLM.Gateway/Features/Images/ImageEndpointsRegistration.cs)
  owns both route prefixes. [Generation](../../Services/ConduitLLM.Gateway/Features/Images/ImageGeneration.cs)
  invokes a provider or submits [ImageGenerationRequested](../../Shared/ConduitLLM.Core/Events/DomainEvents.ImageGeneration.cs)
  to the [worker](../../Shared/ConduitLLM.Core/Services/ImageGenerationOrchestrator.cs).
  [ImageMappings](../../Services/ConduitLLM.Gateway/Features/Images/ImageMappings.cs) builds usage and task responses.
  See [HTTP tests](../../Tests/ConduitLLM.Tests/Gateway/Endpoints/ImageEndpointsTests.cs).
- **Function persistence** — [Gateway registration](../../Services/ConduitLLM.Gateway/Features/Functions/FunctionServicesExtensions.cs)
  uses EF for managed requests. [Native registration](../../Services/ConduitLLM.Gateway/Extensions/NativeRuntimePersistenceExtensions.cs)
  selects Npgsql for the same operations. [ADR 0009](../decisions/0009-staged-native-persistence-refactor.md)
  lists parity requirements and supported workloads.

## Shared host setup

[Admin](../../Services/ConduitLLM.Admin/Program.Messaging.cs) and
[Gateway](../../Services/ConduitLLM.Gateway/Program.Messaging.cs) select their listeners and handlers.
[Wolverine startup](../../Shared/ConduitLLM.Messaging.Wolverine/WolverineStartupExtensions.cs)
configures the shared transport, subscriptions, serializer and messaging readiness check.
[Migration readiness](../../Shared/ConduitLLM.Configuration/Data/MigrationExtensions.cs)
and messaging share a [readiness predicate](../../Shared/ConduitLLM.Core/Diagnostics/ReadinessChecks.cs)
with the heartbeat publishers. [Host composition tests](../../Tests/ConduitLLM.Tests/HostCompositionTests.Messaging.cs)
check both transports against the generated handlers.

## Which project compiles it?

| Source or namespace | Compiling project |
| --- | --- |
| `ConduitLLM.Core.OpenApi` | [ConduitLLM.OpenApi](../../Shared/ConduitLLM.OpenApi/ConduitLLM.OpenApi.csproj) |
| Wolverine transport, readiness, topology and shared subscriptions, including `ConduitLLM.Configuration.Messaging.Wolverine` | [ConduitLLM.Messaging.Wolverine](../../Shared/ConduitLLM.Messaging.Wolverine/ConduitLLM.Messaging.Wolverine.csproj) |
| [Messaging backend selection](../../Shared/ConduitLLM.Contracts/Messaging/MessagingBackend.cs) and transport-neutral contracts | [ConduitLLM.Contracts](../../Shared/ConduitLLM.Contracts/ConduitLLM.Contracts.csproj) |
| [Mapping DTO conversions](../../Shared/ConduitLLM.Persistence.Abstractions/Configuration/Extensions/ProviderMappingExtensions.cs), mapping repository interfaces and function entities | [ConduitLLM.Persistence.Abstractions](../../Shared/ConduitLLM.Persistence.Abstractions/ConduitLLM.Persistence.Abstractions.csproj) |
| [Discovery projection](../../Shared/ConduitLLM.Persistence.Composition/Services/DiscoveryModelProjector.cs) and managed persistence registration | [ConduitLLM.Persistence.Composition](../../Shared/ConduitLLM.Persistence.Composition/) |
| [S3 media storage](../../Shared/ConduitLLM.Media/Services/S3MediaStorageService.Core.cs) | [ConduitLLM.Media](../../Shared/ConduitLLM.Media/) |
| [Batch operations, rows, admission and billing](../../Shared/ConduitLLM.Persistence.Npgsql/Batches/) | Shared compilation in [Persistence.Npgsql](../../Shared/ConduitLLM.Persistence.Npgsql/) and [Configuration](../../Shared/ConduitLLM.Configuration/ConduitLLM.Configuration.csproj) keeps fencing consistent across the two stores. |
| [Tracing helper](../../Shared/Hosting/HostMonitoringExtensions.cs) | Linked internally into [Admin](../../Services/ConduitLLM.Admin/ConduitLLM.Admin.csproj) and [Gateway](../../Services/ConduitLLM.Gateway/ConduitLLM.Gateway.csproj). Gateway owns [Redis readiness](../../Services/ConduitLLM.Gateway/Program.Monitoring.cs) and [additional instrumentation](../../Services/ConduitLLM.Gateway/Extensions/ObservabilityExtensions.cs). |
