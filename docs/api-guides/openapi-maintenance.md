# Maintain the OpenAPI contracts

For authentication, requests and streaming, start with the [API guides](README.md).
Use this workflow when changing an endpoint, schema or OpenAPI dependency.
The [offline generator](../../tools/openapi/generate-openapi-offline.mjs) builds
both hosts and exports their contracts without Docker, PostgreSQL, Redis or
provider credentials.

For guide-only changes, run the [documentation checks](../../scripts/README.md#maintain-the-repository)
and compare examples with the checked-in contracts and feature handlers.

## Maintaining documentation

1. Update the mapped endpoint, its DTOs or the relevant transformer. Start
   with the [feature map](../architecture/README.md#feature-entry-points).
   [Register new JSON roots](../decisions/0004-json-source-generation-contract-inventory.md)
   in the owning source-generated context.
2. [Describe the operation](#describe-an-operation) on the delegate the
   route maps. Update the client guide and tests for the behavior you changed.
3. From the repository root, run the commands below with the SDK selected by
   [global.json](../../global.json) and Node.js 22 as used in [CI](../../.github/workflows/ci.yml).

   ```powershell
   dotnet restore Conduit.slnx
   npm ci --prefix tools/openapi
   npm --prefix tools/openapi run generate:offline
   npm --prefix tools/openapi run validate:openapi
   npm --prefix tools/openapi run verify:offline
   ./scripts/test/test-dotnet.ps1 -Filter 'Component=OpenApi'
   ```

4. Review the generated changes together. Commit the affected JSON and
   TypeScript files with their source changes. Exercise the changed endpoint
   against a local fixture or use `/scalar/v1` on a Development host.

| Host | OpenAPI 3.1.1 contract | WebAdmin wire types |
| --- | --- | --- |
| Admin | [openapi-admin.json](../../Services/ConduitLLM.Admin/openapi-admin.json) | [admin-api.ts](../../WebAdmin/src/generated/admin-api.ts) |
| Gateway | [openapi-gateway.json](../../Services/ConduitLLM.Gateway/openapi-gateway.json) | [gateway-api.ts](../../WebAdmin/src/generated/gateway-api.ts) |

## Describe an operation

Give each operation a unique stable name, summary, defined tag, explicit
security and accurate response types and statuses. Describe parameters,
including units, defaults and limits. Explain streams, side effects and
asynchronous completion where applicable.

For Minimal APIs, XML comments on a handler called inside a lambda do not
automatically describe the lambda. Add metadata at the mapping site. For
example, in an authenticated, tagged Admin group, import
`ConduitLLM.Core.OpenApi` for `WithParameterDescription`.

```csharp
group.MapGet("/{id}", (int id, WidgetEndpoints endpoints) => endpoints.Get(id))
    .WithName("Widgets_GetById")
    .WithSummary("Get a widget")
    .WithParameterDescription("id", "Identifier of the widget.")
    .Produces<WidgetDto>()
    .Produces<AdminProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json");
```

The [shared transformers](../../Shared/ConduitLLM.OpenApi/) describe middleware
failures, request IDs and bodyless responses. Keep operation-specific statuses
and successful response shapes on the endpoint.

### Admin collections and versioned resources

Declare paging on the GET route. Follow the [Admin collection patterns](../../Services/ConduitLLM.Admin/README.md#adding-or-migrating-a-collection-endpoint)
for named pages, inline pages, in-memory paging and bounded arrays. If a handler
reads paging parameters from `HttpRequest` and returns a named page, add
`.WithMetadata(AdminCollectionResponse.NamedPage)` as in
[`Model_GetAll`](../../Services/ConduitLLM.Admin/Features/Models/ModelEndpoints.cs).
Paging a database page again can silently drop rows.

Use `.WithVersionedResources()` on groups that enforce conditional writes.
Declare the concrete response type on routes with an `id` parameter.
The [resource filter](../../Services/ConduitLLM.Admin/Filters/VersionedResourceEndpointFilter.cs)
returns an `ETag` for versioned representations and enforces `If-Match` on
mutations even when the response has no body. Check the
[client update sequence](admin-contract-migration.md#update-a-resource).

## Verifying authoritative artifacts

- `validate:openapi` runs contract checks and [Redocly lint](../../redocly.yaml).
  The [lint wrapper](../../tools/openapi/lint-openapi.mjs) rejects warnings,
  errors and incomplete reports. Inspect `artifacts/openapi-lint`.
- [`verify:offline`](../../tools/openapi/verify-openapi-determinism.mjs) generates
  all four files twice in isolated directories. An unstable file differs
  between runs. A stale file differs from the checkout. Fix unstable generation
  at its source, then regenerate stale files and review the diff.
- When upgrading dependencies, keep the [Admin](../../Services/ConduitLLM.Admin/Program.Composition.cs)
  and [Gateway](../../Services/ConduitLLM.Gateway/Program.OpenApi.cs) registrations
  aligned with the [published JSON writer](../../Shared/ConduitLLM.OpenApi/PublishedOpenApiExtensions.cs).
  All use `OpenApiSpecVersion.OpenApi3_1`.

### Generating types from running hosts or saved contracts

For local experimentation, the [npm scripts](../../tools/openapi/package.json)
below overwrite WebAdmin types only. Run them from the repository root.
Use the offline workflow above for contract changes.

| Source | Command | Single-host scripts |
| --- | --- | --- |
| Checked-in JSON | `npm --prefix tools/openapi run generate:from-files` | `generate:admin:file`, `generate:gateway:file` |
| Running [development stack](../../README.md#development-environment) | `npm --prefix tools/openapi run generate` | `generate:admin`, `generate:gateway` |

Live generation reads `/openapi/v1.json` on localhost ports 5002 (Admin)
and 5000 (Gateway). Run `npm ci --prefix tools/openapi` before first use.

## Explicit compatibility exceptions

- `POST /v1/admin/media-retention-policies/{groupId}/cleanup-jobs` returns
  501. The [single Redocly exception](../../.redocly.lint-ignore.yaml) covers
  its lack of a 2xx response. Change the route, exception and tests together
  if you implement or remove it.
- The [casing allowlist](../../tools/openapi/openapi-ratchet-allowlist.json)
  preserves `cleaned_up` and `older_than_hours` in `TaskCleanupResponseDto`.
  Renaming them requires a versioned change.
- The [chat union tests](../../tools/openapi/chat-unions.test.mjs) check
  content parts and function tool choices recursively against a pinned
  baseline, including required fields and discriminator mappings. Other
  checks cover selected fields and types. Keep [provider-specific parts](multimodal-chat.md#content-parts)
  on the Conduit route.
