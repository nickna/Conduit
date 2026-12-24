# ConduitLLM.Providers

Provider adapters implement [ILLMClient](../ConduitLLM.Core/Interfaces/ILLMClient.cs)
for upstream model APIs. [Gateway](../../Services/ConduitLLM.Gateway/Program.CoreServices.cs)
and [Admin](../../Services/ConduitLLM.Admin/Program.Services.cs) register the
[scoped client factories](../ConduitLLM.Persistence.Composition/Extensions/ProviderServiceCollectionExtensions.cs)
and [named HTTP clients](Extensions/HttpClientExtensions.cs).

## Select a client

Use `Provider.Id` to identify a configured instance. Several instances can
share a [ProviderType](../ConduitLLM.Persistence.Abstractions/Entities/ProviderType.cs),
which selects the adapter. A mapping connects the public alias to the instance
and its upstream `ProviderModelId`.

Choose a [factory method](DatabaseAwareLLMClientFactory.cs) by input.

| Input | Method | What it does |
| --- | --- | --- |
| [Chat request](../ConduitLLM.Core/Conduit.cs) | `GetClientForChatAsync(request, ct)` | Ranks eligible mappings and applies session affinity when available. |
| Alias | `GetClientAsync(alias, ct)` | Passes one mapping's model ID and provider options to the adapter. |
| Resolved mapping | `GetClientByProviderIdAsync(providerId, providerModelId, ct)` | Uses the upstream model ID directly, as in the [image worker](../ConduitLLM.Core/Services/ImageGenerationOrchestrator.cs). The shorter overload uses a placeholder. |

### Trace a failed request

- **Mapping selection.** [ChatRouteSelection](ChatRouteSelection.cs) requires
  an enabled mapping, provider and model association. With routing disabled,
  it selects the lowest configured mapping ID. Otherwise, check
  [scoring, circuits and affinity](../../docs/routing.md).
- **Credential failover.** [ProviderKeyFailoverLLMClient](ProviderKeyFailoverLLMClient.cs)
  can try another enabled key on the same provider. An explicit API key
  disables this fallback. Preserve [account group isolation](../../docs/routing.md#failover-and-circuit-breaking)
  and check [key disable and recovery](../../docs/operations/provider-key-auto-disable.md)
  when changing error classification.
- **Route failover.** On a transient failure, [RoutedChatClient](ProviderAwareChatRouter.cs)
  can try the next mapping. It updates `SelectedMappingId` and invokes
  `ProviderRouteSelected` before each attempt so [Gateway accounting](../../Services/ConduitLLM.Gateway/Usage/RequestAccountingContext.cs)
  can follow the selected route.

**Stop failover after the first stream chunk.** Preserve this rule for both
[keys](../../Tests/ConduitLLM.Tests/Providers/ProviderKeyFailoverLLMClientTests.cs)
and [routes](../../Tests/ConduitLLM.Tests/Providers/RoutedChatClientStreamingTests.cs).
For media, stop key failover once the provider has accepted the operation.
[Reconcile uncertain outcomes](../../docs/operations/indeterminate-media-tasks.md)
before another submission.

## Add an adapter

1. Implement its operations under [Providers](Providers/). Use
   [BaseLLMClient](BaseLLMClient.cs) for common behavior and register wire
   types in the [serialization contexts](Serialization/) under the
   [JSON contract rules](../../docs/decisions/0004-json-source-generation-contract-inventory.md).
2. Define the [adapter defaults](../ConduitLLM.Persistence.Abstractions/Configuration/Providers/ProviderAdapterDefaultsRegistry.cs),
   [settings and secret fields](Configuration/ProviderConfigurationRegistry.cs)
   and [client construction](Configuration/ClientCreatorRegistry.cs). Keep
   existing `ProviderType` numbers stable. Expose a working adapter through
   `ProviderTypeCatalog.ConfigurableTypes`.
3. Match the case of the adapter's client name in [ProviderHttpClientNames](Http/ProviderHttpClientNames.cs).
   An unregistered name silently bypasses the configured retry policy.
4. Add [adapter tests](../../Tests/ConduitLLM.Tests/Providers/) with a fake HTTP
   handler for request and response conversion, cancellation and failures.
   If the public API changes, [regenerate and verify contracts](../../docs/api-guides/openapi-maintenance.md#maintaining-documentation).

Run the defaults and HTTP registration tests from the repository root.

```powershell
dotnet test Tests/ConduitLLM.Tests --filter 'FullyQualifiedName~ProviderDefaultsRegistryTests|FullyQualifiedName~ProviderHttpClientRegistrationTests'
```

The [registration tests](../../Tests/ConduitLLM.Tests/Providers/Http/ProviderHttpClientRegistrationTests.cs)
check policy handlers for `ProviderHttpClientNames.RegisteredTypes`. Only the
cases listed in `ClientCreatedViaRegistry_RequestsTheRegisteredClientName`
also check the name the adapter requests.

To check every adapter, create a client for each entry in
`ProviderTypeCatalog.ConfigurableTypes` with its required settings. Follow
the test's example to run a chat request with a fake handler and capture the
name passed to `IHttpClientFactory.CreateClient` on the mock factory. Compare
it exactly with `ProviderHttpClientNames.Chat(type)`.

[OpenAICompatibleGenericClient](OpenAICompatibleGenericClient.cs) currently
requests `openai-compatibleLLMClient`. The registered name is
`OpenAICompatibleLLMClient`, so this adapter misses the configured retry policy.

## Native chat batches

[Gateway admission](../../Services/ConduitLLM.Gateway/Features/Batches/BatchRouteResolver.cs)
selects one route for the whole file. [BatchProviderCatalog](Batches/BatchProviderCatalog.cs)
defines eligible adapters, model restrictions, file limits and completion
windows. Check the [rollout and pricing rules](../../docs/operations/batch-rollout.md#routing-and-pricing)
before changing eligibility.

- **Pin the account.** [BatchProviderClientFactory.Bind](Batches/BatchProviderClientFactory.cs)
  captures provider, credential and account group IDs plus a fingerprint of the
  [effective API root and account headers](Batches/BatchProviderEndpoint.cs).
  A credential URL overrides the provider URL. The fingerprint excludes the
  secret, so verify the upstream account when rotating a key. Workers use
  `CreateForJobAsync(job, ct)` to recheck the binding on every operation.
- **Submit once.** The [batch transport](Extensions/HttpClientExtensions.cs)
  disables redirects and omits automatic retries. A lost create response can
  mean the provider accepted a billable job. [Reconcile an ambiguous submission](../../docs/api-guides/batch-billing.md#operator-recovery)
  before attempting another create.
- **Poll the original job.** The [worker](../../Services/ConduitLLM.Gateway/Features/Batches/BatchJobProcessor.cs)
  moves repeated unknown statuses to `NeedsReconciliation`. Honor `RetryAfter`
  when [scheduling another attempt](../../Services/ConduitLLM.Gateway/Features/Batches/BatchJobProcessor.Finalization.cs).
- **Recover results.** The [caller](../ConduitLLM.Core/Interfaces/IBatchProviderClient.cs)
  owns the streams and cancellation deadline. Job clients restore the original
  alias in both parsed and downloaded results. The [parser](Batches/BatchResponseParser.cs)
  limits each input row to 16 MiB. [Gateway ingestion](../../Services/ConduitLLM.Gateway/Features/Batches/BatchResultIngestor.cs)
  uses `ReadAvailableResultsAsync` on both output and error files. It flags
  malformed lines while retaining valid rows. Transport failures interrupt
  the read. Keep both files private and [reconcile missing usage](../../docs/api-guides/batch-billing.md).

Use the [batch tests](../../Tests/ConduitLLM.Tests/Providers/Batches/) to verify
account binding, single submission and parsing without contacting a provider.
