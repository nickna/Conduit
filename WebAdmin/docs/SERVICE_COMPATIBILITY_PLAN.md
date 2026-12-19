# WebAdmin compatibility plan for Admin and Gateway

## Implementation and verification

The five work areas below are implemented. The review and line numbers describe the original
checkout at `311edb160`. Use the linked files for the current implementation.

| Area | Operator-visible result |
| --- | --- |
| Request safety | Unprotected writes are sent once. Each browser Admin request gets its own credential. A proxy 404, invalid key or failed balance check cannot trigger replacement funding. |
| Keys and functions | Use **Virtual Keys → Edit WebAdmin key** to change access. Chat and Test Function use Gateway discovery. Copy newly created operator keys before closing the dialog. |
| Collections and prices | Paged reads validate completeness for exports, selectors and local searches. Pricing follows provider identifiers. Ambiguous CSV aliases and partial sync decisions are reported. |
| Video | Cancellation checks the existing task. Unknown outcomes retain the task ID. Retry stays disabled because the status response cannot establish eligibility or confirm that a worker resumed the job. |
| Chat and errors | Streaming follows the model and switch. The UI handles JSON, enhanced SSE, access changes, rate limits and Admin problem details. |

The production build, type check, API boundary checks and all 609 WebAdmin tests passed.
ESLint reported 45 warnings and no errors. Admin and Gateway built, six focused CORS tests
passed, and two offline generations matched the committed OpenAPI and TypeScript files.
The local development server served a protected page and issued the configured test key.
Both Compose profiles were checked with `docker compose config`.

For the packaged browser check, install the locked dependencies under `WebAdmin` and
`tools/ci`, install the corresponding Playwright Chromium browser, then run the following
from the repository root in a checkout without a running development server.

```sh
npm --prefix WebAdmin run build
node WebAdmin/scripts/smoke-batch-standalone.mjs --browser
```

The standalone check passed in headless Edge with a locally signed session and synthetic
Admin and Gateway responses. It covers denied requests, paged search, grant and revoke,
one CSV import, video cancellation and a reload. The live multi-container rollback rehearsal,
external Clerk sign-in, real providers and a deployed HTTPS proxy remain unverified.
Cold-start coordination is local to a single WebAdmin process. See
[Virtual Key Management](VIRTUAL-KEY-MANAGEMENT.md) for multi-replica startup.

## Original review

**Recommendation at `311edb160` (15 December 2026)** — Keep WebAdmin's local clients and generated types. Correct the way the clients handle requests and the way the UI interprets responses.

| Priority | Work | Why it comes here |
| --- | --- | --- |
| First | Prevent duplicate submissions and unintended key creation. Issue one Admin credential per browser request. | These defects can repeat billable work, replace a configured key or break the second request in a workflow. |
| Next | Fix function access, key forms, collection reads, price selection and video tracking. | Paging depends on fresh credentials. Key grants depend on a stable parent key. Video recovery depends on safe retries. |
| Alongside each fix | Adopt the correct error format, discovery filters and request fields. Add the matching regression tests. | Operators need to distinguish access denial, incomplete data and service failures. |

[Evidence](#evidence) · [Request safety](#1-protect-writes-and-credentials) · [Functions and keys](#2-align-function-access-and-key-editing) · [Collections and pricing](#3-make-collections-and-pricing-reliable) · [Video](#4-follow-the-gateway-video-task) · [Errors and discovery](#5-align-errors-discovery-and-request-fields) · [Release checks](#release-checks)

## Evidence

Reviewed `fa13556c8..311edb160`, covering the function entitlement migration, shared discovery, Admin paging and conditional writes, Gateway task ownership and cancellation, and remote model catalog. Some client defects predate those changes. The priorities below reflect their current effects.

- All 185 distinct literal method/path pairs in the Admin services and four more in the batch routes matched [Admin OpenAPI](../../Services/ConduitLLM.Admin/openapi-admin.json). All ten [Gateway route constants](../src/lib/api-transport/contract-routes.ts) and their methods matched [Gateway OpenAPI](../../Services/ConduitLLM.Gateway/openapi-gateway.json), which was unchanged over this range. WebAdmin already uses catalog manifest, preview and apply, and the enhanced chat SSE route.
- TypeScript and both API boundary checks passed. Jest passed 526 tests in 75 suites. ESLint reported 46 warnings and no errors. These checks did not exercise the failures below.
- Reproductions used the real WebAdmin TypeScript clients with in-memory HTTP responses, simulated credentials and mocked video notifications. No live Admin, Gateway, Clerk, Docker or paid provider run was performed. The deployment check below is based on source inspection.

## 1. Protect writes and credentials

### Prevent automatic resubmission of billable work

One simulated network failure persisted across **four image POST attempts** for a single action. Persistent 503 responses also replayed video creation and unkeyed function tests. The [contract executor](../src/lib/conduit-common/client/ContractApiClient.ts#L219) applies the [same retry decision](../src/lib/conduit-common/client/BaseApiClient.ts#L148) to every method. A lost response can leave the first operation running.

- Make retries operation-aware. Bound retries for transient read failures, honor cancellation immediately and avoid stacking React Query and transport retries. Send one request for unprotected writes, including server-side provisioning. Never resubmit generation to recover a lost status read.
- For [function execution](../../Services/ConduitLLM.Gateway/Features/Functions/FunctionsEndpoints.cs#L34), allow replay only with an unchanged body and the same `Idempotency-Key` for the same action. Show a 409 as a conflict or pending outcome and retain any available execution reference.
- **Acceptance** — Simulate a dropped response after acceptance, 503 and abort. Count at most one unprotected submission, including for an unkeyed function test. Confirm transient GET recovery and distinct idempotency keys for distinct keyed actions.

### Preserve the configured WebAdmin key on operational failures

[Bootstrap](../src/lib/admin-api/services/FetchSystemService.ts#L104) treats failed reads and negative validation as absence. With a stored key and a simulated `Budget depleted` result, it issued another key in the same empty group and overwrote `WebAdmin_VirtualKey`. [Admin validation](../../Services/ConduitLLM.Admin/Features/VirtualKeys/AdminVirtualKeyService.Validation.cs#L49) can also report disabled, expired or unavailable keys this way.

- Provision only after a confirmed missing [setting](../../Services/ConduitLLM.Admin/Endpoints/GlobalSettingsEndpoints.cs#L89) and a successful group lookup. Distinguish funding, disabled access and service errors. Require explicit repair for an invalid stored key. Preserve existing grants and group identity. Resolve the parent once per [issuance](../src/app/api/auth/ephemeral-key/route.ts#L20) and keep its value server-side.
- **Acceptance** — No create, funding or settings write on negative validation, failed lookup or timeout. Concurrent first use provisions once, reuses a pre-existing internal group and never grants functions implicitly.

### Obtain a fresh browser Admin credential for each request

[Admin consumes each ephemeral master key](../../Services/ConduitLLM.Admin/Security/MasterKeyAuthenticationHandler.cs#L89) once. [withAdminClient](../src/lib/client/adminClient.ts#L64) binds one credential to the entire callback. A mock issuer that rejected reuse returned 401 on the second [settings page](../src/lib/admin-api/services/FetchSettingsService.ts#L35) and on the [pricing CSV import](../src/app/model-costs/hooks/useModelCostsApi.ts#L100) after mapping lookup. Local development's permanent key masks this.

- Move browser credential acquisition to each outgoing Admin request, including nested service calls, while keeping zero retries and the existing site-admin check. Keep server credentials and the Gateway's expiring Bearer token separate.
- **Acceptance** — Reject reused tokens in tests. Fetch multiple settings, IP filter and request-log group pages, run parallel reads, then import valid CSV rows. Each request has its own credential and the import POST occurs exactly once.

## 2. Align function access and key editing

[Chat](../src/app/chat/components/ChatInterface.tsx#L78) offers all enabled Admin configurations. The WebAdmin parent key starts with no function grants. [Gateway discovery](../../Services/ConduitLLM.Gateway/Features/Discovery/DiscoveryEndpoints.cs#L297) filters by that key, hides inaccessible schemas with 404 and [rejects unauthorized chat requests](../../Services/ConduitLLM.Gateway/Features/Chat/ChatEndpoints.Validation.cs#L27) with 403.

- Add a typed `GET /v1/conduit/discovery/functions` adapter for `functions[]`. Use it for chat and [Test Function](../src/components/functions/TestFunctionModal.tsx#L95). Keep the full Admin catalog for management. Require model support for chat tools, clear revoked selections and explain denied tests. Leave ordinary chat usable with no grants.
- Add explicit grant selection and visibility to [key forms](../src/components/virtualkeys/), including a way to identify and configure the internal parent by ID. Follow [allowlist semantics](VIRTUAL-KEY-MANAGEMENT.md#function-access). Omit untouched fields, send selected IDs to replace and `[]` to revoke all. Send `null` for deliberately cleared nullable limits on [keys](../src/components/virtualkeys/EditVirtualKeyModal.tsx#L90) and [groups](../src/components/virtualkeys/EditVirtualKeyGroupModal.tsx#L66). Today `undefined` silently preserves the limit.
- Fix the existing [create dialog](../src/components/virtualkeys/CreateVirtualKeyModal.tsx#L147) that discards the [only plaintext copy](../../Shared/ConduitLLM.Persistence.Abstractions/Configuration/DTOs/VirtualKey/CreateVirtualKeyResponseDto.cs#L7). Offer one-time copy for operator-created keys only. Clear on close and exclude from caches, exports, logs and notifications.
- **Acceptance** — Test empty, granted, disabled and revoked configurations through discovery, chat and direct tests. Verify unchanged grants survive unrelated edits, cleared limits stay cleared after reloading, and details show only the key prefix after creation.

## 3. Make collections and pricing reliable

Implement after per-request credentials. [Admin paging](../../Services/ConduitLLM.Admin/Endpoints/AdminPageRequest.cs#L16) generally [defaults to 50 and caps at 100](../../Shared/ConduitLLM.Persistence.Abstractions/Configuration/DTOs/PagedResult.cs#L56). Requesting 1,000 still returns one page. `Number.MAX_SAFE_INTEGER` falls back to the default on the virtual key route.

| Affected workflow | Correction and acceptance |
| --- | --- |
| [Keys and exports](../src/app/virtualkeys/page.tsx#L60), groups, provider selection, [request logs](../src/app/request-logs/page.tsx#L79), functions and mapping lists | Preserve `data` and `pagination` in adapters. Use server paging on tables. For full exports, local filters and selectors, follow returned page counts with bounded, cancellable requests. Fail visibly on incomplete reads. Verify 101+ records, last-page matches and accurate totals. Never export an unresolved group balance as zero. |
| [Mapping edit](../src/app/model-mappings/edit/%5Bid%5D/page.tsx#L89) | The editor scans the first models page and requests providers per row. Find the association across pages via `identifiers[].id`, then load providers for that model only. PATCH changed fields only. Verify an association after row 50 and a [legacy mapping](../../Services/ConduitLLM.Admin/Features/ModelMappings/AdminModelProviderMappingService.cs#L252) disabled with exactly `{"isEnabled":false}`. |
| [Price preview](../src/components/models/ModelCostPreviewModal.tsx#L285), [edit](../src/components/models/ModelsTable.tsx#L179) and CSV | Both dialogs search one cost page by display name. The [catalog importer](../../Services/ConduitLLM.Admin/Features/Models/CatalogImportPlan.cs#L220) links prices to provider identifiers. Fetch the price by [identifier.modelCostId](../../Services/ConduitLLM.Admin/Features/Models/ModelDtoMappings.cs#L97). Show provider choices for multiple prices. Block creation on lookup failure. Resolve CSV aliases across mapping pages and flag ambiguous matches. Test different display names, shared aliases, unpriced identifiers and a linked cost beyond row 100. |
| [Provider sync](../src/lib/admin-api/services/FetchProviderSyncService.ts#L18) | Retain drift and run totals, respect [route-specific limits](../../Services/ConduitLLM.Admin/Features/Providers/ProviderSyncEndpoints.cs#L29) and reset paging on filter changes. Handle `success:false`, stale decisions and partial bulk results even with HTTP 200. Test 201 drift items, 26 runs and competing reviews. Only successful decisions should get success notifications. |

Keep the existing paged Models list and fixed provider settings array. [Admin accepts wildcard If-Match](../../Shared/ConduitLLM.Persistence.Abstractions/Configuration/Utilities/ResourcePrecondition.cs#L31). Strong ETags for key, group and IP edits are a separate concurrency improvement. Verify cross-origin header visibility before requiring them and surface 412/428 without overwriting edits.

## 4. Follow the Gateway video task

The [status mapper](../src/app/types/media.ts#L35) rendered `started`, `processing` and `indeterminate` as idle. [Polling](../src/lib/gateway-api/client.ts#L345) reported cancellation as failure and waited until timeout on an unknown provider outcome. [Retry](../src/app/videos/hooks/useEnhancedVideoGeneration.ts#L213) starts a new generation while the old row is marked pending.

- Use one state transition handler per task for polling, SignalR and cancellation. Keep queued and processing tasks active. After DELETE 204 or 409, reconcile with the [owned task status](../../Services/ConduitLLM.Gateway/Features/Videos/VideosEndpoints.cs#L243). Preserve cancellation and show [indeterminate outcomes](../../Shared/ConduitLLM.Core/Services/HybridAsyncTaskService.Operations.cs#L266) with the task ID and no retry. Stop timers and subscriptions once and ignore late events.
- Refresh an expired credential once for reads or reconnects under the same parent. Surface persistent denial and 404 promptly. Use the [task retry endpoint](../../Services/ConduitLLM.Gateway/Features/Videos/VideosEndpoints.cs#L272) only for eligible failed tasks and verify actual worker progress before enabling it.
- **Acceptance** — Use fake timers with the real polling loop. Cover expiry, offline SignalR, cancellation racing completion, ambiguous provider outcomes, terminal errors and two simultaneous tasks. Verify one final outcome per task and no extra generation POST.

## 5. Align errors, discovery and request fields

- [Admin errors](../src/lib/admin-api/client/FetchBaseApiClient.ts#L106) lost the detail and trace ID on a simulated [catalog 409](../../Services/ConduitLLM.Admin/Features/Models/ModelCatalogEndpoints.cs#L56). Parse `application/problem+json`, retain the original status including 502/503, code and field errors, and safely handle empty or malformed responses. Keep the existing fresh-preview flow.
- [Chat error conversion](../src/lib/client/gatewayChatStreamingAdapter.ts#L354) expects `status` while the client supplies `statusCode`. Preserve the original error and distinguish HTTP 403/429, in-stream errors and empty discovery. Test retry guidance when headers are visible. The [Streaming switch](../src/app/chat/components/ChatSettings.tsx#L264) currently [always sends a stream](../src/lib/client/gatewayChatStreamingAdapter.ts#L97). Honor the switch with the correct parser for JSON or SSE and respect model capabilities. Preserve enhanced reasoning, tool and final metrics events.
- Populate [preview filters](../src/app/virtualkeys/discovery-preview/page.tsx#L44) from `GET /v1/conduit/discovery/capabilities` or a tested subset of the [shared filters](../../Shared/ConduitLLM.Core/Services/DiscoveryCapabilities.cs#L17). Remove `json_mode` and `realtime_audio` from query options because they always return an empty list. Update the [capability test](../src/lib/gateway-api/model-capabilities.test.ts#L4) to check parity, including supported aliases.
- Send [multipart media_type](../../Services/ConduitLLM.Gateway/Endpoints/MediaEndpoints.cs#L21). The [upload client](../src/lib/gateway-api/client.ts#L434) emitted `mediaType` in the probe. Assert both fetch and XHR with an extensionless file and explicit type. Send ephemeral key metadata as `source_ip`, `user_agent` and `request_id` per the Gateway schema.

## Release checks

1. Add each failing fixture before its fix. Re-run WebAdmin type checking, lint, `check:api-boundary` and Jest. Keep generated files under the [offline verification workflow](../../docs/api-guides/openapi-maintenance.md#verifying-authoritative-artifacts).
2. Extend the [authenticated browser smoke test](../../scripts/ci/managed-qualification/webadmin-session.mjs#L230) with a second page, one CSV import, grant/revoke and a mock-provider video cancellation. Check signed-out and non-admin denial, request counts, task IDs and persisted results.
3. Verify the [Compose quick start](../../README.md#run-with-docker-compose) separately. [Base Compose](../../docker-compose.yml#L245) selects the [standalone runner](../Dockerfile#L47), whose Next.js entry sets production mode. [Local access](../src/lib/server/site-admin-auth.ts#L3) requires development mode. Use the [dev target](../../docker-compose.dev.yml#L69) for private local setup and keep production sign-in strict. Test a protected page and key issuance in each profile. Liveness alone bypasses authentication.
4. For a remote browser, pass the [external API URLs](../../.env.example#L53) through Compose instead of hardcoding localhost. Verify the intended HTTPS origin against [Gateway CORS](../../Services/ConduitLLM.Gateway/Program.Security.cs#L17) and Admin CORS, including headers needed by the UI. Keep private service addresses for server calls.
