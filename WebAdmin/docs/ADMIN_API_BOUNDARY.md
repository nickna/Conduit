# Admin API boundary

Use [withAdminClient](../src/lib/client/adminClient.ts) in browser code to
manage configuration, access and billing. This example loads one page of
model mappings with the metadata needed to render pagination controls.

```ts
import { withAdminClient } from '@/lib/client/adminClient';

export function loadMappingPage(page: number, signal: AbortSignal) {
  return withAdminClient(client =>
    client.modelMappings.listPage({ page, pageSize: 50 }, { signal })
  );
}
```

The production browser client calls `POST /api/auth/ephemeral-master-key`
for the Admin URL and a single-use credential. Each outgoing request needs
its own `X-Master-Key`, even for [parallel calls and later pages](../src/lib/client/__tests__/adminClient.test.ts)
inside one callback. The client disables transport retries. Keep the
[development bypass](../../docs/configuration.md#webadmin-sign-in) private.

Use a [server route](API_ROUTE_STANDARD.md) for deployment credentials,
operator attribution or private batch files. The [server Admin client](../src/lib/server/api-client-config.ts)
can retry transient read failures. A lost write response requires checking
the original operation before submitting again.

## Paged results and exports

For a table, use the returned `data` and `pagination`. A large `pageSize`
can still yield a single page of a larger collection.

For a complete selector, export or local search, use the service's full-list
method. For example, [modelMappings.list](../src/lib/admin-api/services/FetchModelMappingsService.ts)
calls [readAllPages](../src/lib/admin-api/client/pagination.ts) sequentially.
Pass the abort signal to both the helper and each read. Surface failures
when the page number, size or totals change unexpectedly, the result is
incomplete or the operation would need more than 1,000 pages.

[CSV pricing imports](../src/app/model-costs/hooks/useModelCostsApi.ts)
need all mappings to detect ambiguous or missing aliases. The
[pricing dialog](../src/components/models/ModelPricingDialog.tsx) looks up
the selected identifier's `modelCostId`. Matching on display name can pick
another provider's price.

## Changing a service

1. If the [Admin contract](../../Services/ConduitLLM.Admin/openapi-admin.json)
   changes, [regenerate the contracts and clients](../../docs/api-guides/openapi-maintenance.md#maintaining-documentation)
   together. Use [generated types](../src/generated/admin-api.ts) for wire
   data and keep any conversion to UI models in the owning [service](../src/lib/admin-api/services/).
2. Use [executeContractRead or executeContractOperation](../src/lib/admin-api/client/FetchBaseApiClient.ts)
   with the literal `openapi-fetch` operation, generated path and query parameters,
   headers and request options. The shared executor handles cancellation,
   timeouts, callbacks and errors. [Analytics exports](../src/lib/admin-api/services/FetchAnalyticsService.ts)
   use the same executor with `parseAs: 'arrayBuffer'`.
3. Send only changed fields in merge patches. Preserve the endpoint's
   [preconditions](../../docs/api-guides/admin-contract-migration.md#update-a-resource).
   For example, omitting a [function grant list](VIRTUAL-KEY-MANAGEMENT.md#function-access)
   preserves grants. Sending `[]` revokes them all.
4. Keep [Zod checks](../src/lib/api-transport/critical-response-validation.ts)
   for credential issuance, virtual key validation and balance adjustments.
   Preserve HTTP status, problem details and trace IDs on failures. The
   [error tests](../src/lib/api-transport/operation-safety.test.ts) distinguish
   a generic 404 from a confirmed missing setting.
5. Add [contract tests](../src/lib/admin-api/__tests__/) for the request and
   response, including later pages and aborts where relevant. Run the
   [WebAdmin checks](../README.md#checks). The [boundary check](../scripts/check-api-boundary.mjs)
   rejects external SDK imports, direct `fetch` in Admin services and
   selected forms of access to internal client methods.
