# ConduitLLM.Providers

This library implements [ILLMClient](../ConduitLLM.Core/Interfaces/ILLMClient.cs)
for the upstream model APIs. Gateway and Admin register the factory through
[AddProviderServices](../ConduitLLM.Persistence.Composition/Extensions/ProviderServiceCollectionExtensions.cs).
WebAdmin calls the HTTP APIs through its [local clients](../../WebAdmin/docs/ARCHITECTURE.md).

## Selecting a client

Configure providers, credentials and model mappings through WebAdmin or the
Admin API. Use **Provider.Id** for lookups and relationships. Several configured
providers can use the same [ProviderType](../ConduitLLM.Persistence.Abstractions/Entities/ProviderType.cs),
which selects the adapter. The display name can change.

[DatabaseAwareLLMClientFactory](DatabaseAwareLLMClientFactory.cs) implements
[ILLMClientFactory](../ConduitLLM.Core/Interfaces/ILLMClientFactory.cs).

- `GetClientForChatAsync` uses [ChatRouteSelection](ChatRouteSelection.cs)
  and [scoring and failover](ProviderAwareChatRouter.cs) for chat requests.
  Preserve the [streaming rule](../../docs/routing.md#failover-and-circuit-breaking)
  that failover stops after the first response chunk.
- `GetClientAsync` resolves a single alias mapping. When a caller has already
  resolved the mapping, `GetClientByProviderIdAsync(providerId, providerModelId, ct)`
  accepts the upstream model ID directly.
- [Credential failover](ProviderKeyFailoverLLMClient.cs) stays within one
  provider. Preserve account-group isolation and check the
  [key disable and recovery rules](../../docs/operations/provider-key-auto-disable.md)
  when changing error classification.

## Adding an adapter

1. Implement the supported operations under [Providers](Providers/). Follow a
   similar adapter and use [BaseLLMClient](BaseLLMClient.cs) for shared behavior.
   Register concrete wire types in the [serialization contexts](Serialization/)
   using the [JSON contract rules](../../docs/decisions/0004-json-source-generation-contract-inventory.md).
2. Register construction in [ClientCreatorRegistry](Configuration/ClientCreatorRegistry.cs)
   and describe configuration fields in [ProviderConfigurationRegistry](Configuration/ProviderConfigurationRegistry.cs).
   Add the type to `ProviderTypeCatalog.ConfigurableTypes` only when its adapter works.
3. Keep database access behind [persistence contracts](../../docs/architecture/persistence.md).
   Add [provider tests](../../Tests/ConduitLLM.Tests/Providers/) for client creation,
   request and response conversion, cancellation, streaming and failures as applicable.
   For public API changes, [regenerate and verify the contracts](../../docs/api-guides/openapi-maintenance.md#maintaining-documentation).

## Native chat batches

Workers can resolve [`IBatchProviderClientFactory`](../ConduitLLM.Core/Interfaces/IBatchProviderClient.cs) and call [`CreateForJobAsync(job, ct)`](Batches/BatchProviderClientFactory.cs) for a persisted job. The client supports upload, submission, polling, cancellation, result downloads and file deletion. See [batch rollout](../../docs/operations/batch-rollout.md) for routing and quotas and [batch billing](../../docs/api-guides/batch-billing.md) for settlement.

Only the providers in [`BatchProviderCatalog`](Batches/BatchProviderCatalog.cs) qualify. Each selected upstream model also needs explicit batch eligibility. Groq has an additional model allowlist. Validate the rewritten file against the selected capabilities before upload. All three adapters accept up to 50,000 rows, default to `24h` and use `/v1/chat/completions` inside the file and create request.

| Provider | Default API root path | File limit | Completion window | Scheduling considerations |
| --- | --- | --- | --- | --- |
| [OpenAI](https://developers.openai.com/api/docs/guides/batch) | `/v1` | 200 MB | `24h` | Up to 2,000 batches per hour, with queued token limits per model |
| [Groq](https://console.groq.com/docs/batch) | `/openai/v1` | 100 MB | Whole hours or days from `24h` through `7d` | Check account and model quotas |
| [DeepInfra](https://docs.deepinfra.com/batch/introduction) | `/v1/openai` | 200 MB | `24h` | Up to 100 concurrent batches per user |

MB uses decimal bytes. Groq's [API reference](https://console.groq.com/docs/api-reference) gives a lower limit than its 200 MB batch guide, so the adapter uses the lower value. Account limits may be tighter.

### Worker responsibilities

- At admission, `BatchProviderClientFactory.Bind(provider, credential)` returns the provider, credential and group references plus a SHA-256 fingerprint of the effective API root and account headers. A credential URL takes precedence over the provider root. Save these values on the job. Jobs without a fingerprint require reconciliation.
- Job clients reload the pinned credential for every operation and reject changes to the account binding. Rotate keys only within the same upstream account. The fingerprint excludes the secret, so operators must verify account ownership when replacing a key, especially when the provider infers ownership solely from that key.
- Submit once after claiming the job. The batch HTTP client disables redirects and has no automatic retry policy. An `AmbiguousSubmission` can mean the provider accepted a billable job. Reconcile it before any further submission. A definite rejection carries the HTTP status and available diagnostics. Honor `RetryAfter` when scheduling another eligible operation.
- Supply cancellation deadlines for streaming downloads. The caller owns input and destination streams. Job clients restore the original model alias in parsed results and downloaded JSONL. Both paths cap each input row at 16 MiB. The low-level admission client can download unmodified provider bytes.
- Use `IRecoverableBatchResults.ReadAvailableResultsAsync` during terminal ingestion to report malformed lines for reconciliation and continue reading valid rows. Transport failures still interrupt the download. Keep provider files private. The Gateway matches results to the manifest, checks replay digests and sanitizes error diagnostics before publishing local files.
- Inspect both output and error files, including after cancellation or expiry. Unknown upstream states remain nonterminal. Missing usage stays unresolved and estimates remain separate from provider-reported charges. Treat provider diagnostics and response bodies as private data.
