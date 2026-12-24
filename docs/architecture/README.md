# Conduit architecture and feature map

Start with the host that receives the request. For a Gateway change, trace the
selected provider through [request accounting](#follow-a-request). For an
Admin write, trace the commit, event and [next Gateway read](#follow-a-change).
See the [repository layout](../../README.md#repository-layout) and
[core concepts](../concepts.md#the-core-objects) for orientation.

For shared code, check [which project compiles it](#which-project-compiles-it),
[persistence and schema ownership](persistence.md) and
[pricing rules and duration precision](pricing-rules.md).

## Feature entry points

| Where to look | Gateway | Admin |
| --- | --- | --- |
| Route registration | [`MapGatewayApiEndpoints`](../../Services/ConduitLLM.Gateway/Endpoints/GatewayApiEndpoints.cs) | [`MapApiEndpoints`](../../Services/ConduitLLM.Admin/Program.cs) |
| HTTP handler registration | [`AddGatewayEndpointHandlers`](../../Services/ConduitLLM.Gateway/Endpoints/GatewayEndpointServiceCollectionExtensions.cs) | [`ConfigureHttpServices`](../../Services/ConduitLLM.Admin/Program.Composition.cs) |
| Runtime dependencies | [Gateway services](../../Services/ConduitLLM.Gateway/Program.RuntimeServices.cs) | [Admin services](../../Services/ConduitLLM.Admin/Program.Services.cs) |
| Feature code | [Inference and tasks](../../Services/ConduitLLM.Gateway/Features/) · [Other endpoints](../../Services/ConduitLLM.Gateway/Endpoints/) | [Configuration and operations](../../Services/ConduitLLM.Admin/Features/) · [Other endpoints](../../Services/ConduitLLM.Admin/Endpoints/) |

Keep HTTP binding, use cases and response mapping together in the owning
feature. Check the route registration before searching by namespace. For
example, [Gateway batch submission](../../Services/ConduitLLM.Gateway/Features/Batches/)
and [Admin batch management](../../Services/ConduitLLM.Admin/Endpoints/BatchManagementEndpoints.cs)
live in different parts of their hosts.

When the wire format changes, follow [OpenAPI generation](../api-guides/openapi-maintenance.md#maintaining-documentation)
and trace the [WebAdmin clients](../../WebAdmin/docs/ARCHITECTURE.md#api-boundaries).
Check the [Gateway](../operations/gateway-native-aot-feature-matrix.md) and
[Admin](../operations/native-aot-admin-feature-matrix.md) matrices for NativeAOT
canaries. The published contract includes operations that a canary may omit.

## Follow a request

### Chat and Responses

1. **Check access and spending.** [Gateway middleware](../../Services/ConduitLLM.Gateway/Program.Middleware.cs)
   authenticates the [virtual key](../../Services/ConduitLLM.Gateway/Authentication/VirtualKeyAuthenticationHandler.cs).
   Both [chat routes](../../Services/ConduitLLM.Gateway/Features/Chat/ChatEndpoints.cs)
   share content validation, balance and token filters. [Responses](../../Services/ConduitLLM.Gateway/Features/Responses/ResponseTranslation.cs)
   translates text input to chat. Both features use [spend admission](../../Services/ConduitLLM.Gateway/Billing/ChatSpendAdmission.cs)
   to estimate and reserve funds when configured. [Admission tests](../../Tests/ConduitLLM.Tests/Gateway/Endpoints/ChatSpendAdmissionTests.cs)
   cover rejection before dispatch.
2. **Identify the provider that ran the call.** [Core](../../Shared/ConduitLLM.Core/Conduit.cs)
   asks the [client factory](../../Shared/ConduitLLM.Providers/DatabaseAwareLLMClientFactory.cs)
   to resolve the alias. A provider ID identifies an instance. Several instances
   can share a provider type. The [router](../../Shared/ConduitLLM.Providers/ProviderAwareChatRouter.cs)
   records the selected mapping for billing. [Failover](../routing.md#failover-and-circuit-breaking)
   stops at the first stream chunk. See the [streaming tests](../../Tests/ConduitLLM.Tests/Providers/RoutedChatClientStreamingTests.cs).
3. **Settle the work performed.** The initial alias lookup is provisional.
   [Gateway](../../Services/ConduitLLM.Gateway/Usage/ChatProviderRouting.cs)
   associates usage with the selected route, including changes between model
   calls in an agentic loop. [Request accounting](../../Services/ConduitLLM.Gateway/Usage/RequestAccountingContext.cs)
   retains provider and tool usage even if the response fails. [Usage middleware](../../Services/ConduitLLM.Gateway/Middleware/UsageTrackingMiddleware.cs)
   finalizes tracked requests and [handles open reservations](../../Services/ConduitLLM.Gateway/Middleware/UsageTrackingMiddleware.Reservations.cs).
   Check [failover charges](../../Tests/ConduitLLM.Tests/Gateway/Endpoints/ResponsesRouteAccountingTests.cs)
   and [unresolved usage](../operations/indeterminate-streaming-usage.md) after a disconnect.

### Direct function retries

With an idempotency key, [admission](../../Services/ConduitLLM.Gateway/Features/Functions/FunctionExecutionAdmissionFilter.cs)
checks for an existing claim so a depleted balance can still allow replay.
The [endpoint](../../Services/ConduitLLM.Gateway/Features/Functions/FunctionsEndpoints.cs)
checks current grants. The [execution service](../../Shared/ConduitLLM.Functions/Services/FunctionExecutionService.Idempotency.cs)
claims the operation and verifies the request fingerprint. See the
[concurrent replay tests](../../Tests/ConduitLLM.IntegrationTests/Tests/FunctionIdempotencyPersistenceParityTests.cs).

### Media dispatch and cancellation

Both [image route prefixes](../../Services/ConduitLLM.Gateway/Features/Images/ImageEndpointsRegistration.cs)
use the same [generation handler](../../Services/ConduitLLM.Gateway/Features/Images/ImageGeneration.cs)
for synchronous and queued work. Check the [HTTP tests](../../Tests/ConduitLLM.Tests/Gateway/Endpoints/ImageEndpointsTests.cs)
when changing either response.

For queued images and videos, [submission](../../Shared/ConduitLLM.Messaging.Wolverine/MediaTaskSubmission.cs)
commits the task and outgoing command together. [Workers](../../Shared/ConduitLLM.Core/Services/Abstractions/MediaGenerationOrchestrator.cs)
record provider invocation under a lease. [Automatic recovery](../operations/durable-media-dispatch.md#automatic-recovery)
can redispatch only tasks without a provider start or completion marker.

[Cancellation](../../Services/ConduitLLM.Gateway/Features/Tasks/AsyncTaskCancellation.cs)
checks ownership. The [terminal writer](../../Shared/ConduitLLM.Messaging.Wolverine/MediaTaskTerminalWriter.cs)
commits the remote cancellation message with the state change before local
signalling. For cancellation before provider invocation, it captures reservation
attempts under the task lock and releases only those attempts after commit.
This preserves a replacement worker's claim. If completion is unknown after
invocation, [reconcile the original task](../operations/indeterminate-media-tasks.md).
See the [recovery and cancellation tests](../../Tests/ConduitLLM.IntegrationTests/Tests/MediaDurableRecoveryTests.cs).

### Batch inference

[Admission](../../Services/ConduitLLM.Gateway/Features/Batches/BatchRoutingService.cs)
pins the route and prices for the whole file. The [worker](../../Services/ConduitLLM.Gateway/Features/Batches/BatchJobProcessor.cs)
uses [PostgreSQL leases and state transitions](persistence.md#batch-transactions)
to protect submission. [Settlement](../../Services/ConduitLLM.Gateway/Features/Batches/BatchBilling.cs)
can resume independently. Check both [worker recovery](../../Tests/ConduitLLM.IntegrationTests/Tests/BatchWorkerRecoveryTests.cs)
and [billing](../../Tests/ConduitLLM.IntegrationTests/Tests/BatchBillingLifecycleTests.cs).

## Follow a change

In a regression test, read through Gateway once to populate its cache. Edit
the record through Admin, verify the commit and event delivery, then repeat
the same read. To investigate a [stale result](../operations/application-cache.md#fusioncache-freshness-and-failure-behavior),
compare [Gateway subscriptions](../../Services/ConduitLLM.Gateway/Extensions/CacheInvalidationMessagingExtensions.cs)
with [shared subscriptions](../../Shared/ConduitLLM.Messaging.Wolverine/SharedCacheInvalidationMessagingExtensions.cs).

### Virtual keys and provider credentials

- **Virtual keys.** [Admin conditional updates](../../Services/ConduitLLM.Admin/Features/VirtualKeys/AdminVirtualKeyService.Conditional.cs)
  use the [shared key service](../../Shared/ConduitLLM.Core/Services/VirtualKeyServiceBase.cs)
  to publish [key events](../../Shared/ConduitLLM.Core/Events/DomainEvents.VirtualKey.cs) after persistence.
  The [Gateway handler](../../Services/ConduitLLM.Gateway/EventHandlers/VirtualKeyCacheInvalidationHandler.cs)
  [queues invalidation](../../Shared/ConduitLLM.Core/Services/BatchCacheInvalidationService.cs)
  by key hash. Check the [managed lookup](../../Services/ConduitLLM.Gateway/Services/CachedApiVirtualKeyService.cs),
  [delivery tests](../../Tests/ConduitLLM.Tests/Gateway/EventHandlers/VirtualKeyCacheInvalidationHandlerTests.cs)
  and [queue tests](../../Tests/ConduitLLM.Tests/Core/Services/BatchCacheInvalidationServiceTests.cs).
- **Provider credentials.** The [credential writer](../../Shared/ConduitLLM.Configuration/Services/ProviderCredentialWriter.cs)
  promotes and demotes keys in a transaction. [Admin](../../Services/ConduitLLM.Admin/Features/Providers/ProviderCredentialsEndpoints.Keys.cs)
  publishes the returned event after success. The [consumer](../../Services/ConduitLLM.Gateway/EventHandlers/ProviderKeyCredentialCacheInvalidationHandler.cs)
  expires a legacy provider entry. Check the provider ID and enabled credentials
  the [client factory](../../Shared/ConduitLLM.Providers/DatabaseAwareLLMClientFactory.cs)
  actually reads. Test [primary key changes](../../Tests/ConduitLLM.Tests/Configuration/Repositories/ProviderKeyCredentialRepositoryTests.SetPrimary.cs)
  and [client selection](../../Tests/ConduitLLM.Tests/Providers/DatabaseAwareLLMClientFactoryTests.cs).

### Mappings and discovery

Both [mapping routes](../../Services/ConduitLLM.Admin/Features/ModelMappings/ModelMappingsFeature.cs)
share [merge patch binding](../../Services/ConduitLLM.Admin/Features/ModelMappings/ModelProviderMappingMergePatch.cs).
The [writer](../../Services/ConduitLLM.Admin/Features/ModelMappings/AdminModelProviderMappingService.cs)
checks the original row before saving a patch, then publishes `ModelMappingChanged`.
The [handler](../../Services/ConduitLLM.Gateway/Consumers/ModelMappingCacheInvalidationHandler.cs)
expires [routing mappings](../../Shared/ConduitLLM.Core/Services/FusionModelProviderMappingService.cs)
and discovery. Check [both PATCH paths](../../Tests/ConduitLLM.Tests/Admin/Endpoints/ModelProviderMappingEndpointsTests.cs)
and [cached reads](../../Tests/ConduitLLM.Tests/Core/Caching/FusionMappingCacheTests.cs).

[Provider sync](../../Services/ConduitLLM.Admin/Features/Providers/AdminProviderSyncService.cs)
binds approval to the provider, model and proposal. A changed proposal needs a
new approval ID. [Identifier overrides](../../Services/ConduitLLM.Admin/Features/Models/ModelIdentifierChanges.cs)
change the provider association and trigger `ModelUpdated`.

For capability changes, compare [Gateway discovery](../../Services/ConduitLLM.Gateway/Features/Discovery/DiscoveryCacheLoader.cs)
with [Admin preview](../../Services/ConduitLLM.Admin/Features/VirtualKeys/AdminVirtualKeyService.Discovery.cs).
They share the [projector](../../Shared/ConduitLLM.Persistence.Composition/Services/DiscoveryModelProjector.cs)
and [filter definitions](../../Shared/ConduitLLM.Core/Services/DiscoveryCapabilities.cs).
Run the [Gateway catalog](../../Tests/ConduitLLM.Tests/Gateway/Endpoints/DiscoveryEndpointsPricingTests.cs)
and [Admin preview](../../Tests/ConduitLLM.Tests/Admin/Services/AdminVirtualKeyServiceTests.Discovery.cs) tests.

### Model prices

With PostgreSQL transport, [Admin](../../Services/ConduitLLM.Admin/Features/ModelCosts/AdminModelCostService.cs)
commits the price, links and `ModelCostChanged` together through the
[outbox](../../Shared/ConduitLLM.Messaging.Wolverine/ModelCatalogOutbox.cs).
[Gateway](../../Services/ConduitLLM.Gateway/Consumers/ModelCostCacheInvalidationHandler.cs)
expires costs, mappings, discovery and pricing rules. Check [rollback](../../Tests/ConduitLLM.IntegrationTests/Tests/ModelCostOutboxTests.cs)
and [repricing on a warm Gateway](../../Tests/ConduitLLM.Tests/Admin/Services/ModelCostRepricingTests.cs).

A scheduled price can change without a write. The [managed reader](../../Shared/ConduitLLM.Configuration/Services/ModelCostReader.cs)
returns the active price and next transition. The [cache](../../Shared/ConduitLLM.Core/Services/FusionModelCostReader.cs)
honors this deadline even for a missing price and returns a [private copy](../decisions/0010-gateway-pricing-ownership.md)
to each caller. Use the [cache tests](../../Tests/ConduitLLM.Tests/Core/Caching/FusionPricingCacheTests.cs)
for activation and expiry, and [pricing rules](pricing-rules.md) for rate
selection, quantities and rounding.

### Function configuration

After a change, the [Admin writer](../../Services/ConduitLLM.Admin/Features/Functions/FunctionConfigurationWriter.cs)
publishes `FunctionConfigurationChanged`. The [shared handler](../../Shared/ConduitLLM.Core/Consumers/FunctionConfigurationCacheInvalidationHandler.cs)
expires [tool discovery](../../Shared/ConduitLLM.Core/Services/FunctionDiscoveryService.cs)
on both hosts. [Public function discovery](../../Services/ConduitLLM.Gateway/Features/Discovery/DiscoveryEndpoints.cs)
reads the runtime store. [Chat validation](../../Services/ConduitLLM.Gateway/Features/Chat/ChatEndpoints.Validation.cs)
checks the key's current grants before loading configurations. See the
[writer tests](../../Tests/ConduitLLM.Tests/Admin/Endpoints/FunctionConfigurationWriterTests.cs),
[host tests](../../Tests/ConduitLLM.Tests/HostCompositionTests.Functions.cs) and
[store parity example](persistence.md#example-from-gateway-functions).

## Shared host setup

[Admin](../../Services/ConduitLLM.Admin/Program.Messaging.cs) and
[Gateway](../../Services/ConduitLLM.Gateway/Program.Messaging.cs) register
listeners and handlers. Use [`IEventBus` and `IEventHandler<T>`](../../Shared/ConduitLLM.Contracts/Messaging/)
and [regenerate both hosts](../operations/wolverine-static-code-generation.md)
when subscriptions change. [Composition tests](../../Tests/ConduitLLM.Tests/HostCompositionTests.Messaging.cs)
compare registrations, bridges and generated handlers.

For startup failures, check [schema and messaging readiness](persistence.md#schema-changes-and-readiness)
and [Gateway Redis checks](../../Services/ConduitLLM.Gateway/Program.Monitoring.cs).
The [shared readiness predicate](../../Shared/ConduitLLM.Core/Diagnostics/ReadinessChecks.cs)
includes untagged checks and those tagged `ready` for both HTTP probes and
heartbeats. See the [readiness tests](../../Tests/ConduitLLM.Tests/HostCompositionTests.Readiness.cs).

## Which project compiles it?

Some types retain earlier namespaces. Check the project file and
[allowed references](../../scripts/architecture/project-edges.json) before
adding a dependency. Follow the [dependency checks](../operations/aot-dependency-boundaries.md#verify-a-change)
and [test guide](../../Tests/README.md#choose-a-suite) for verification.

| Source or namespace | Compiling project |
| --- | --- |
| [`ConduitLLM.Configuration.Messaging` interfaces](../../Shared/ConduitLLM.Contracts/Messaging/) and [`ConduitLLM.Configuration.Events` credential events](../../Shared/ConduitLLM.Contracts/Events/ProviderKeyCredentialEvents.cs) | [Contracts](../../Shared/ConduitLLM.Contracts/ConduitLLM.Contracts.csproj) |
| [Mapping and price events](../../Shared/ConduitLLM.Core/Events/DomainEvents.ModelConfiguration.cs) | [Core](../../Shared/ConduitLLM.Core/ConduitLLM.Core.csproj) |
| [Wolverine startup](../../Shared/ConduitLLM.Messaging.Wolverine/WolverineStartupExtensions.cs) in `ConduitLLM.Configuration.Messaging.Wolverine` | [Messaging.Wolverine](../../Shared/ConduitLLM.Messaging.Wolverine/) |
| [`ConduitLLM.Core.OpenApi` extensions](../../Shared/ConduitLLM.OpenApi/ApiDocumentationExtensions.cs) | [OpenApi](../../Shared/ConduitLLM.OpenApi/) |
| [Mapping DTO conversions](../../Shared/ConduitLLM.Persistence.Abstractions/Configuration/Extensions/ProviderMappingExtensions.cs) and repository contracts | [Persistence.Abstractions](../../Shared/ConduitLLM.Persistence.Abstractions/) |
| [`DiscoveryModelProjector`](../../Shared/ConduitLLM.Persistence.Composition/Services/DiscoveryModelProjector.cs) in `ConduitLLM.Core.Services` | [Persistence.Composition](../../Shared/ConduitLLM.Persistence.Composition/) |
| [`S3MediaStorageService`](../../Shared/ConduitLLM.Media/Services/S3MediaStorageService.Core.cs) in `ConduitLLM.Core.Services` | [Media](../../Shared/ConduitLLM.Media/) |
| [Shared batch SQL](persistence.md#batch-transactions) | Persistence.Npgsql and Configuration |
| [Host monitoring extensions](../../Shared/Hosting/HostMonitoringExtensions.cs) | Linked into [Admin](../../Services/ConduitLLM.Admin/ConduitLLM.Admin.csproj) and [Gateway](../../Services/ConduitLLM.Gateway/ConduitLLM.Gateway.csproj) |
