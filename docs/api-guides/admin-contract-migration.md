# Migrate an Admin client to Conduit 3.0

Upgrade management clients and WebAdmin with the Admin service. Generate
bindings from the release's [Admin contract](../../Services/ConduitLLM.Admin/openapi-admin.json)
and set the server URL to the Admin origin. Send `X-Master-Key` on every
`/v1/admin` request, including key validation. Keep the credential on a
trusted server. See [API access and errors](README.md#access-and-errors) for
handling endpoint, security and rate-limit failures.

## Change routes and payloads

Check the method and full path for each operation. Several resources changed
names as well as prefixes.

| Previous request | Replacement |
| --- | --- |
| `GET /api/Model` | `GET /v1/admin/models` |
| `PUT /api/VirtualKeys/{id}` | `PATCH /v1/admin/virtual-keys/{id}` |
| `GET /api/VirtualKeyGroups` | `GET /v1/admin/virtual-key-groups` |
| `PUT /api/IpFilter/{id}` | `PATCH /v1/admin/ip-filters/{id}` |
| `POST /api/ProviderCredentials/test/{id}` | `POST /v1/admin/providers/{id}/test` |
| `POST /api/FunctionConfigurations` | `POST /v1/admin/function-configurations` |
| `GET /api/admin/Media/stats` | `GET /v1/admin/media-assets/stats` |
| `POST /api/Model/bundled-catalog/import` | [Preview and apply](model-catalog.md#admin-api) through `POST /v1/admin/model-catalogs/preview` and `POST /v1/admin/model-catalogs/apply`. |

Keep Prometheus scrapes on [`/metrics`](../monitoring.md#metrics-and-tracing).
Use camelCase fields and the enum strings from the schema, such as `"openAI"`
and `"synchronous"`. Task cleanup retains `cleaned_up` and `older_than_hours`.

Replace CSV lists and JSON-encoded strings with arrays and objects. For
example, virtual keys take `"allowedModels": ["chat", "embed"]` and
`"metadata": {"team": "reports"}`. Function configurations take
`parameterSchema` and `providerSettings` as objects.

Review keys that need [function access](agentic-workflows.md#grant-access).
The [entitlement migration](../../Shared/ConduitLLM.Configuration/Migrations/20261207000000_AddVirtualKeyFunctionEntitlements.cs)
grants existing keys no functions. On PATCH, omit an allowlist to keep its
current value or send the complete replacement array.

| Field | Values | Effect of `[]` |
| --- | --- | --- |
| `allowedModels` | Model aliases | [Removes model restrictions](../../Shared/ConduitLLM.Persistence.Abstractions/Configuration/Utilities/VirtualKeyUtilities.cs) |
| `functionConfigurationIds` | Positive configuration IDs | [Revokes all function access](../../Shared/ConduitLLM.Persistence.Abstractions/Models/VirtualKeyFunctionAccess.cs) |

## Read every page

Load `ADMIN_KEY` from your secret store and set `ADMIN_ORIGIN` to the trusted
Admin origin without a trailing slash. This Bash request reads the first page.

```bash
curl "$ADMIN_ORIGIN/v1/admin/virtual-keys?page=1&pageSize=25" \
  -H "X-Master-Key: $ADMIN_KEY"
```

An empty result has this shape.

```json
{"data":[],"pagination":{"page":1,"pageSize":25,"totalItems":0,"totalPages":0}}
```

Read `data` and increment `page` while `pagination.page` is below
`pagination.totalPages`. Keep filters and the returned `pageSize` fixed.
For virtual keys and models, the default page size is 50 items and the maximum is 100.
`GET /v1/admin/models` falls back to defaults for malformed page numbers.
`GET /v1/admin/models/paged` rejects non-integers with 400.

Check the schema before sharing a decoder. `GET /v1/admin/provider-errors/recent`
returns an array bounded by `limit`. `GET /v1/admin/batches` uses `items`,
`page`, `pageSize` and `totalCount`.

## Update a resource

Use `PATCH` with `Content-Type: application/merge-patch+json` and put the ID
in the path. Omitted fields keep their values, nested objects merge and
arrays and scalars replace their previous values. This example clears a
virtual key's expiration and removes one metadata entry.

```json
{"expiresAt":null,"metadata":{"obsolete":null}}
```

Unknown top-level fields and attempts to clear required values fail
validation. PATCH returns 200 with the updated representation. Keep PUT
where specified, such as `PUT /v1/admin/ip-filters/settings` (204, no body).

**Virtual keys, virtual key groups and IP filters require conditional writes.**

1. GET the individual resource. Save its complete `ETag` header, including
   quotes. Lists cannot supply this validator.
2. Send that value as `If-Match` on PATCH and DELETE. Group balance
   adjustments and refunds require it too. [Refunds](../../Services/ConduitLLM.Admin/Features/VirtualKeys/VirtualKeyGroupsEndpoints.cs)
   also require the original transaction ID and a nonblank `Idempotency-Key`
   of at most 100 characters. Preserve that key for the same refund.
3. Save the new ETag after a change. A missing condition returns 428.
   On 412, refetch and reconcile the latest state before retrying. Using
   `If-Match: *` allows any existing version and loses stale-write protection.

## Review IP filter rules

For global and per-key rules, send `filterType` as exactly `"whitelist"` or
`"blacklist"` on POST and when changing the type with PATCH. Other spellings,
including `"Blacklist"`, return HTTP 400. Omit the field on PATCH to keep
the existing type.

Older installations may contain unsupported types. Admin and Gateway skip
those rules during evaluation, and WebAdmin can fail to display the list.
Use this read-only PostgreSQL query to identify affected rules without
exporting addresses or descriptions.

```sql
SELECT "Id", "VirtualKeyId", "IsEnabled"
FROM "IpFilters"
WHERE "FilterType" IS NULL OR "FilterType" NOT IN ('whitelist', 'blacklist')
ORDER BY "Id";
```

Review each result with the policy owner before changing it. Correcting an
enabled rule can immediately block traffic. The first active whitelist rule
restricts all other addresses in its scope. Use the [conditional write
steps](#update-a-resource) on `/v1/admin/ip-filters/{id}` and
[verify the change on each Gateway](../operations/application-cache.md#gateway-ip-filter-changes).

If a rule list or individual lookup returns HTTP 500, check the Admin logs
before making policy changes. An empty list returns 200 with an empty
`data` array. An absent rule ID returns 404.

## Check the beta with a disposable key

In WebAdmin, open **Virtual Keys**. Choose a disabled disposable key with
empty metadata in an isolated test group. Rename it to `contract-soak-1903`
and reload to verify the change. The [WebAdmin client](../../WebAdmin/src/lib/admin-api/services/FetchVirtualKeyService.ts)
uses `If-Match: *`, so check stale writes separately over HTTP.

Set `ADMIN_ORIGIN` to the trusted beta origin (HTTPS or loopback),
`ADMIN_KEY` to its master key and `FIXTURE_ID` to the numeric ID of the
disposable key. Run [the probe](../../tools/openapi/sdk-smoke/admin-beta.mjs)
from the repository root with Node.js 22.

```sh
node tools/openapi/sdk-smoke/admin-beta.mjs
```

Expect 200, 200, 428, 200, 412 and 200 in order. Keep the request IDs for
[beta validation](../operations/contract-beta.md#exercise-the-deployed-contracts).
The probe adds and removes a `contractProbe` metadata field. If interrupted,
inspect the fixture before reuse.
