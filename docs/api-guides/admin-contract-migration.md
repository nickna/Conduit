# Migrate an Admin API client

The [contract reset](https://github.com/nickna/Conduit/issues/1155) breaks
existing management clients. Update the client and WebAdmin with the Admin
service. Generate bindings from the matching
[Admin OpenAPI document](../../Services/ConduitLLM.Admin/openapi-admin.json)
and set the server URL to the Admin origin. The paths already include
`/v1/admin`. Keep sending the Admin credential in `X-Master-Key`.

## Change routes and payloads

Check the method and full path for each operation. Some resources moved or
changed names beyond the new prefix.

| Previous request | Replacement |
| --- | --- |
| `GET /api/Model` | `GET /v1/admin/models` |
| `PUT /api/VirtualKeys/{id}` | `PATCH /v1/admin/virtual-keys/{id}` |
| `GET /api/VirtualKeyGroups` | `GET /v1/admin/virtual-key-groups` |
| `PUT /api/IpFilter/{id}` | `PATCH /v1/admin/ip-filters/{id}` |
| `POST /api/ProviderCredentials/test/{id}` | `POST /v1/admin/providers/{id}/test` |
| `POST /api/FunctionConfigurations` | `POST /v1/admin/function-configurations` |
| `GET /api/admin/Media/stats` | `GET /v1/admin/media-assets/stats` |
| `POST /api/Model/bundled-catalog/import` | [Preview then apply](model-catalog.md) with `POST /v1/admin/model-catalogs/preview` and `POST /v1/admin/model-catalogs/apply` |

Keep Prometheus scrapes on [`/metrics`](openapi-maintenance.md#access-and-errors).
Admin JSON uses camelCase. Use the enum strings from the schema, such as
`"openAI"` for a provider type or `"synchronous"` for an execution mode.
Task cleanup retains `cleaned_up` and `older_than_hours`.

Send the operation's request fields only. For example, virtual keys accept
`"allowedModels": ["chat", "embed"]` and `"metadata": {"team": "reports"}`.
Replace CSV lists and JSON-encoded strings with these arrays and objects.
[Function configurations](function-resources.md) take `parameterSchema`
and `providerSettings` as objects.

Review each key that needs function access. The
[entitlement migration](../../Shared/ConduitLLM.Configuration/Migrations/20261207000000_AddVirtualKeyFunctionEntitlements.cs)
adds a nullable column without granting access to existing keys.
Set `functionConfigurationIds` to the complete array of approved numeric
IDs. An empty allowlist grants no functions.

## Read every page

For `GET /v1/admin/virtual-keys?page=1&pageSize=25`, read the rows from
`data`. An empty result looks like this.

```json
{"data":[],"pagination":{"page":1,"pageSize":25,"totalItems":0,"totalPages":0}}
```

Start at page 1. Keep the filters and returned `pageSize` fixed and increment
`page` while it is below `totalPages`. Virtual keys and models default to 50
rows and cap the page size at 100. Both `/v1/admin/models` and
`/v1/admin/models/paged` use this envelope. Check individual schemas before
applying a shared decoder. For example, `GET /v1/admin/provider-errors/recent`
returns an array bounded by `limit`, and `GET /v1/admin/batches` returns
`items`, `page`, `pageSize` and `totalCount`.

## Update a resource

Use `PATCH` with `Content-Type: application/merge-patch+json` for partial
updates. Put the ID in the path. Send a JSON object containing just the
changes. Omitted members keep their values, objects merge recursively and
arrays and scalars replace the previous value. For example,
`{"expiresAt":null,"metadata":{"obsolete":null}}` clears a virtual key's
expiration and removes one metadata member. Unknown top-level fields and
clearing required values fail validation. A successful PATCH returns HTTP
200 with the updated representation. Keep PUT where specified, such as
`PUT /v1/admin/ip-filters/settings`, which returns 204 with no body.

Virtual keys, virtual key groups and IP filters support conditional writes.

1. GET the individual resource and save the complete `ETag` header, including
   the quotes. A list response cannot supply this validator.
2. Send it as `If-Match` on PATCH and DELETE. Group balance adjustments and
   refunds also require it. Use `Idempotency-Key` on refunds to identify
   retries of the same operation.
3. Save the returned ETag after an update. HTTP 428 means the condition was
   missing. On 412, refetch and reconcile the latest state with the intended
   change before retrying. `If-Match: *` accepts any current version.

## Parse failures by status and content type

Admin endpoint errors use RFC 9457 `application/problem+json`. Read
`title`, `status` and `detail` plus `code`, `traceId` and field-level
`errors` when present. Authentication and IP middleware can return
`application/json` with a string `error` and numeric `code`. Rate limiting
can return a nested `error` object. Handle empty bodies, honor `Retry-After`
when present and record `x-request-id` for support.

## Check the beta with a disposable key

In WebAdmin, open **Virtual Keys**, find a disabled disposable key in an
isolated test group, edit its name to `contract-soak-1903` and reload to
verify the change. Use a fixture with empty metadata. WebAdmin's
[virtual key client](../../WebAdmin/src/lib/admin-api/services/FetchVirtualKeyService.ts)
uses `If-Match: *` on updates. Check stale writes separately over HTTP.

Set `ADMIN_ORIGIN` to the trusted beta Admin origin, `ADMIN_KEY` to its
master key and `FIXTURE_ID` to the numeric ID of the disposable key.
From the repository root, run
[`node tools/openapi/sdk-smoke/admin-beta.mjs`](../../tools/openapi/sdk-smoke/admin-beta.mjs)
with Node 22 or later. Use HTTPS or a loopback address. Expect 200, 200,
428, 200, 412 and 200 in order. Keep the request IDs for the soak report.
The check adds and removes a `contractProbe` metadata field. If interrupted,
inspect the fixture before reuse.
