# WebAdmin architecture

WebAdmin is a Next.js App Router application. The [request proxy](../src/proxy.ts)
checks access to protected pages. The [root layout](../src/app/layout.tsx)
sets up authentication, React Query, Mantine and error handling. Start with
the [sidebar](../src/components/layout/Sidebar.tsx) to find a page under
[`src/app`](../src/app/).

## API boundaries

Choose the request path by the work it performs. In production, the browser
obtains credentials from WebAdmin and makes most API calls directly.

```mermaid
flowchart LR
    B["Browser"] -->|Session| W["Next.js routes"]
    W -->|Service credentials| A["Admin"]
    W -->|WebAdmin virtual key| G["Gateway"]
    B -->|Single-use master key| A
    B -->|Short-lived token| G
```

| Task | Start here |
| --- | --- |
| Manage providers, mappings, access or balances | [Admin client](ADMIN_API_BOUNDARY.md) and [Admin services](../src/lib/admin-api/services/) |
| Discover tools, run chat or generate media | [Gateway client](GATEWAY_API_BOUNDARY.md) and [Gateway operations](../src/lib/gateway-api/client.ts) |
| Issue a credential, attribute a batch action to an operator or serve a private file | [Next.js routes](API_ROUTE_STANDARD.md) and [server helpers](../src/lib/server/) |

The [credential guide](SECURITY-CONSIDERATIONS.md#which-credential-belongs-where)
explains the two browser credentials and the separate server credentials.
Keep the [local authentication bypass](../../docs/configuration.md#webadmin-sign-in)
private. It can return the backend master key to the browser.

## Trace a change

- **Model mappings.** Start at [Model Mappings](../src/app/model-mappings/page.tsx).
  **Edit** opens the [edit page](../src/app/model-mappings/edit/%5Bid%5D/page.tsx).
  It [computes a patch](../src/app/model-mappings/edit/mappingEdit.ts) and calls
  [useUpdateModelMapping](../src/hooks/useModelMappingsApi.ts). The hook sends
  the patch through the [Admin client](../src/lib/admin-api/services/FetchModelMappingsService.ts)
  and invalidates the list on success. The page returns to the table, which
  refetches the mappings. Check [cache propagation](../../docs/operations/application-cache.md#mapping-and-price-changes)
  and [request logs](admin/routing/README.md#check-which-route-ran) separately
  to see what Gateway used.
- **Inference.** Follow a [chat submission](chat-features.md) from the form
  to the Gateway client. Chat can return JSON or a stream. A [video task](websocket-integration.md)
  outlives its submission request. Keep the task ID across progress updates
  and read failures.
- **Batches.** The browser calls the [batch proxy](../src/lib/server/batch-proxy.ts).
  The server checks the operator, sends the verified identity to Admin and
  streams private downloads. Check the [proxy tests](../src/lib/server/batch-proxy.test.ts)
  when changing authorization or file handling.

The [query defaults](../src/lib/providers/QueryProvider.tsx) allow a failed
query to retry once and set mutation retries to zero. Check overrides in
the feature hook as well as the client. A retry at either layer can repeat
a charge or a write. See [operation safety](GATEWAY_API_BOUNDARY.md#retries-and-uncertain-outcomes).

## Contract workflow

The [generated types](../src/generated/) describe the HTTP payloads. Keep
UI conversions in the owning adapter. When an endpoint or DTO changes,
[regenerate and verify](../../docs/api-guides/openapi-maintenance.md#maintaining-documentation)
both contracts and clients together. Run the [host checks](../README.md#checks)
and exercise the affected screen.

## Check the packaged application

The [WebAdmin CI job](../../.github/workflows/ci.yml) builds the standalone
server and checks production authorization, batch pages, file handling and
cancellation with local fixtures. Use the same Node version in a separate
build environment and run these commands from the repository root.

```powershell
npm ci --prefix WebAdmin
npm --prefix WebAdmin run build
node WebAdmin/scripts/smoke-batch-standalone.mjs
```

For the [browser workflows](../../scripts/ci/managed-qualification/webadmin-workflows.mjs),
use the same build, install the locked Playwright dependency and run the
[smoke test](../scripts/smoke-batch-standalone.mjs) in browser mode.

```powershell
npm ci --prefix tools/ci
node tools/ci/node_modules/playwright/cli.js install chromium
node WebAdmin/scripts/smoke-batch-standalone.mjs --browser
```

The browser check covers paged key search, granting and revoking access,
a pricing CSV import and video cancellation. It uses synthetic responses
and a locally signed session. Check Clerk and browser access to both API
origins separately on a deployed instance.
