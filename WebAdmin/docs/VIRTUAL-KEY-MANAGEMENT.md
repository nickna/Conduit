# Virtual keys in WebAdmin

Create a separate key for each application. WebAdmin itself uses a shared
**parent virtual key** for browser calls to Gateway. Its group pays for work
from Chat, Test Function and media generation. Key and balance management
use [separate Admin credentials](SECURITY-CONSIDERATIONS.md#which-credential-belongs-where).

## Create an application key

1. In **Virtual Keys → Create Virtual Key**, name the key and select the
   [group that will pay](../../docs/concepts.md#how-spend-works).
2. Under **Show Advanced Settings → Allowed Models**, replace **All Models**
   with the intended aliases. Choose [rate limits](../../docs/operations/rate-limiting.md)
   and [function grants](#function-access) separately.
3. Select **Create Key** and use **Copy key** to save the secret securely
   before selecting **Done**. The [saved key view](../src/components/virtualkeys/ViewVirtualKeyModal.tsx)
   shows only the prefix. Use the ID to distinguish similar keys.

When editing a key or group, clearing a rate limit removes it on save.
[Untouched limits](../src/components/virtualkeys/VirtualKeyAccess.test.tsx)
keep their current values.

## First use

Opening [Chat](../src/app/chat/hooks/useDiscoveryModels.ts) requests model
discovery. If the browser needs a token, it calls
[`POST /api/auth/ephemeral-key`](../src/app/api/auth/ephemeral-key/route.ts).

1. The [server](../src/lib/admin-api/services/FetchSystemService.ts) reads
   `WebAdmin_VirtualKey` through Admin and validates the configured key.
   Only an Admin `404` with code `not_found` for the setting starts provisioning.
2. During provisioning, WebAdmin reuses the group with external ID
   `webadmin-internal`. If a complete lookup finds none, it creates a group
   with **1,000 USD in internal credit**. It creates the parent key and stores
   its plaintext value in the protected global setting. Treat the setting
   and database backups as secrets.
3. The server uses the parent to obtain a short-lived Gateway token. The
   [browser client](../src/lib/client/ephemeralKeyClient.ts) caches it in
   memory and refreshes on demand when 30 seconds or less remain.

Concurrent provisioning requests share one lookup within a server process.
For a new deployment with multiple replicas, initialize one replica first.
Check the group and key before routing traffic to the others.

## Model access

In **Virtual Keys**, choose the model access level when creating or editing a key.

- **All models** includes future aliases. WebAdmin omits `allowedModels` on creation.
  Switching an existing key to this setting sends `allowedModels: null`.
- **Selected models only** requires at least one alias. Saving replaces the list.
  Existing prefix rules such as `gpt-*` and aliases that are no longer mapped
  stay visible so you can review them before removal.

Some older keys have a literal `*` in the saved list. This value does not grant
access to ordinary aliases in Gateway's model checks, including batch admission.
Review each affected key before changing it. For restricted access, remove `*`
and select the intended aliases. For unrestricted access, select **All models**
and save. Editing another field leaves the existing grants unchanged.

The metadata editor shows the complete JSON object. Removing a property deletes
that property on save, including nested properties. Clearing the editor removes
all displayed metadata fields.

## Function access

New keys start with no function access. To enable tools for WebAdmin, grant
the configurations to the parent key. Browser tokens inherit those grants.

1. Select **Virtual Keys → Edit WebAdmin key**. The [lookup](../src/components/virtualkeys/WebAdminKeyAccess.tsx)
   uses `GET /api/auth/ephemeral-key` to resolve the verified parent ID without
   creating a key or issuing a token. If the setting is absent, follow
   [first use](#first-use), then reopen the editor.
2. Under [Allowed functions](../src/components/virtualkeys/FunctionGrants.tsx),
   select the enabled configurations by ID. Remove obsolete grants, including
   disabled or unavailable entries. Choose **Save Changes**. If the catalog
   fails to load, retry the lookup. Existing grants are preserved.
3. Check discovery in [Chat](chat-features.md) with a model that supports
   function calling. [Test Function](../src/components/functions/TestFunctionModal.tsx)
   also needs the configuration's parameter schema. Running a test can cost
   money or trigger side effects. [Reconcile uncertain executions](../../docs/api-guides/function-resources.md#retrying-an-execution)
   before retrying.

On `PATCH /v1/admin/virtual-keys/{id}`, `{"functionConfigurationIds":[12,34]}`
replaces all grants with configurations 12 and 34. An empty array or `null` revokes all.
Omitting the field preserves the list. The [WebAdmin adapter](../src/lib/admin-api/services/FetchVirtualKeyService.ts)
uses `If-Match: *`, so a concurrent edit can overwrite an earlier selection.
For version-sensitive changes, use the [current ETag and JSON Merge Patch](../../docs/api-guides/admin-contract-migration.md#update-a-resource).

## When key issuance fails

[Validation failures](../src/lib/admin-api/services/FetchSystemService.test.ts)
leave the parent in place. Check the response from `/api/auth/ephemeral-key`.

| Status | What to check |
| --- | --- |
| 401 or 403 | [Session and administrator claim](SECURITY-CONSIDERATIONS.md#check-access). |
| 402 | Inspect the existing group's balance and pending spend. |
| 409 | Check for a malformed setting or a missing, disabled or expired parent. |
| Bare 404 or 503 | Verify the server's Admin URL and service health. A proxy error cannot establish that a setting is missing. |

After an interrupted setup, check the saved key and group before creating
anything manually. To recover a [video status read](websocket-integration.md),
keep the original task ID. The [Gateway client](../src/lib/client/browserGatewayClient.ts)
can refresh a rejected token once for that read.
