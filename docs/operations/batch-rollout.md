# Operate batch inference

For an alert, start with [monitoring](#monitoring) and [drain and recover](#drain-and-recover).
For a client example, see [Batch chat requests](../api-guides/batch-jobs.md).

**Batch admission defaults to off. Enabling a route permits real charges.**
Run the [release migrator](deployment/migration-deployment-strategy.md) and
upgrade every Gateway replica before admitting work. Use the same PostgreSQL
database and durable Redis across replicas so ordinary spending accounts for
batch holds. Configure Redis persistence, backups and no eviction. Restore
both stores consistently. Stop dispatch if a receipt, original account
fingerprint or token limit is missing.

## Private storage

Provision a dedicated private S3-compatible bucket for all replicas. Block anonymous access
and keep it off public media domains. The Gateway needs list, read, write and delete access.
Admin needs read access for operator downloads. Reserve the `batch-files/` prefix for
Conduit because the orphan collector removes unregistered objects there. Let the Gateway
manage retention so an independent lifecycle rule cannot expire active inputs. Configure
noncurrent version retention separately if versioning is enabled.

Set `BATCH_FILES_BUCKET` in Compose or `BatchFiles__BucketName` on both services.
A blank bucket disables uploads with HTTP 503. Reusing the media bucket is rejected.
The [batch storage client](../../Shared/ConduitLLM.Media/MediaServiceCollectionExtensions.cs)
inherits S3 media settings. Use overrides under `BatchFiles__S3__` for separate credentials
or when media uses in-memory storage. Use HTTPS for remote storage.

- Review [Compose limits and retention](../../.env.example) and
  [Gateway cleanup settings](../../Services/ConduitLLM.Gateway/Features/Batches/IBatchFileService.cs).
  Quotas apply across replicas. Result files can finish at quota and count against later
  uploads. Outstanding jobs include unsettled work.
- Allow the maximum file size plus 1 MiB of multipart overhead at the proxy. Keep buffering,
  caching and body capture off for Files. See the [nginx example](../../nginx/gateway-sse.conf).
  Provide private temporary disk for concurrent uploads, worker rewrites and staged results.
- After settlement the Gateway deletes known upstream files where supported. Delay deletion
  from local completion with `BatchWorker__ProviderRetentionHours`, or leave expiry to the
  provider with `BatchWorker__DeleteProviderFiles=false`. Provider expiry may come earlier.
  Unresolved jobs retain local evidence. A crash before saving an upload ID can leave an
  upstream file subject to provider retention.

## Routing and pricing

1. Select an enabled provider instance, credential and mapping for an active chat model.
   Verify the account's model access, token quotas and rates. Check the
   [adapter limits](../../Shared/ConduitLLM.Providers/Batches/BatchProviderCatalog.cs).
   These limits apply after rewriting. In particular, Groq accepts a smaller file than
   the Gateway upload limit and restricts eligible model IDs.
2. Enable `SupportsBatchProcessing` on the mapping's active standard chat price. Both input
   and output rates must be positive. Tiered prices are ineligible. Leave
   `BatchProcessingMultiplier` empty for the
   [provider default](../../Shared/ConduitLLM.Providers/Batches/BatchProviderRollout.cs)
   or specify a value strictly between zero and one with up to four decimal places.
   The override applies to every associated mapping. For an exact decimal round trip use
   the Admin `/v1/admin/model-costs/export/{json|csv}` and matching import endpoints.
   Browser previews can lose precision.
3. In WebAdmin, open **LLM Providers** and edit the instance. Set **New batch submissions**
   to **Enable listed models** and enter exact upstream IDs. Via the Admin API, preserve
   other provider settings when updating `batch_admission` (`inherit`, `enabled` or
   `disabled`) and `batch_models` (comma- or newline-separated IDs).
4. If a deployment entry exists, the editor can only narrow its allowlist.
   **Use deployment settings** relies on that entry alone. Without an entry, explicit
   WebAdmin opt-in and its model list suffice. For example, the following Compose override
   allows one model for provider ID 17. Restart all Gateway replicas after environment changes.

```yaml
services:
  api:
    environment:
      BatchRouting__Providers__17__Enabled: "true"
      BatchRouting__Providers__17__Models__0: "gpt-4.1-mini"
```

[Admission](../../Services/ConduitLLM.Gateway/Features/Batches/BatchRouteResolver.cs)
requires every row to fit one route's capabilities, completion window,
output limits and byte limits. Conduit applies the [chat routing policy](../routing.md), priority and circuit
health without session affinity. Cost scoring estimates uncached prompts and bounded outputs
across all choices at each candidate's batch rate. This score only ranks routes. With
`Routing.Chat.Enabled=false`, the lowest eligible mapping ID must have an available circuit.

The job keeps its original account, endpoint, model, limits and prices. There is no automatic
credential failover. **Rotate a secret in place only within the same upstream account.**
Conduit checks the credential, account group, service URL and headers on each operation,
but a secret for another account with identical settings can pass those checks. Create a
separate credential for a different account and retain the original until jobs finish.

## Verify an instance

Start with the [CI fixtures](../../.github/workflows/ci.yml) for SDK
compatibility, recovery, billing and alerts. For large uploads, check the
[capacity test](../../Tests/ConduitLLM.IntegrationTests/Tests/BatchFileCapacityTests.cs)
and [streaming rewrite tests](../../Tests/ConduitLLM.Tests/Gateway/Batches/BatchJsonlProcessorTests.cs).

### Check the route without inference

1. Use an isolated deployment, dedicated virtual key group and alias with
   exactly one enabled mapping. On managed Admin, use `X-Master-Key` for
   `GET /v1/admin/model-provider-mappings`. Read `data` across all pages
   using `pagination.totalPages` and match the alias, `isEnabled`,
   `providerId` and `providerModelId`. Confirm the instance is enabled with
   `GET /v1/admin/providers/{id}`. Keep rates and mappings fixed.
2. Use the owning virtual key to [upload one row](../api-guides/batch-jobs.md#upload-a-file)
   with `max_completion_tokens` set to 16. Save the input file ID. Upload
   validates and stores the file without submitting inference.

The [qualification helper](../../tools/batch/qualify.py) expects the mapping
list as a top-level array. Use the paged checks above with the current
[Admin contract](../../Services/ConduitLLM.Admin/openapi-admin.json).

### Submit one authorized billable job

Only proceed with approval for the charge, isolated credentials and explicit
spend, request and time limits. Use the [batch example](../api-guides/batch-jobs.md)
to submit the saved file once with the `24h` completion window and a stable
`Idempotency-Key`. Record the key, exact request and returned job ID.
After an uncertain response, reuse the same key, request and input file ID.
Never upload a replacement to retry.

Verify the instance and model with `GET /v1/admin/batches/{id}`. Confirm one
successful row, matching `custom_id`, private output download, no error file
and `Settled` status. Compare usage against the frozen input, output,
cache and reasoning rates and any applicable markup. Verify the
[confirmed charge and ledger receipt](../api-guides/batch-billing.md).
Test cancellation on a separate fixture. Keep admission closed to production
traffic until the original job and settlement are fully accounted for.

## Monitoring

[Grafana's batch rules](../../grafana/provisioning/alerting/batch-alerting-rules.yml) use
Gateway `/metrics`. Open [Batch jobs in WebAdmin](../api-guides/batch-billing.md#monitoring-in-webadmin)
and select **Only jobs needing attention**.

| Alert | First check |
| --- | --- |
| Stale snapshot | Check Gateway leadership, scraping, PostgreSQL and Redis. One Gateway samples jobs and funds every minute. Failed reads preserve the previous value and timestamp. Check freshness before trusting gauges. |
| Aging queue or overdue polls | Check worker leases, scheduled actions and provider throttling. Polling backoff can be intentional. |
| Provider failures or failed rows | Inspect failure kinds and private result files. Counters can miss events across process restarts. Use the saved manifest for exact counts. |
| High holds or unresolved settlement | Compare active volume to the exposure threshold. Check live receipts, confirmed row charges and ledger records. Never release funds on the strength of an alert alone. |

## Drain and recover

1. Set **New batch submissions** to **Stop new batches** and save. For environment-only
   control, disable the instance's batch setting across replicas. Keep the provider, original
   credential, mapping, storage, Redis and workers available.
2. Check that a fresh operation key on an isolated alias returns a route error and ordinary
   chat still works. A shared alias can still use other eligible providers. Stop admission
   on all applicable instances to drain the alias.
3. Poll an existing job. Stopping admission leaves pending work running. Check for local
   result files, one log per confirmed row, one ledger settlement and retirement of the
   remaining hold. Keep the upgraded schema while jobs or holds remain.
4. If the worker lost the upstream create response, the provider may already be running
   the job. Preserve the hold and check the original account. Avoid a second create or
   synchronous retry. Use [operator recovery](../api-guides/batch-billing.md#operator-recovery)
   to attach a verified upstream job or resolve the evidence. Reopen admission after
   reconciliation and a successful check.
