# Virtual Key Management

## Overview

WebAdmin uses short-lived ephemeral virtual keys for direct browser-to-Gateway requests. The
long-lived WebAdmin virtual key stays behind the Next.js server boundary.

## Flow

1. Browser code calls `getBrowserGatewayClient()`.
2. `ephemeralKeyClient` requests `/api/auth/ephemeral-key` when no unexpired key is cached.
3. The server retrieves or provisions the WebAdmin virtual key through the local Admin API boundary.
4. The server asks the Gateway to mint a short-lived key for that virtual key.
5. The browser's local Gateway client sends the ephemeral key as an opaque Bearer token.

The browser cache refreshes a key 30 seconds before expiration. Clearing the browser client also
clears the ephemeral-key cache. Video status reads can refresh a rejected credential once.

Only a confirmed missing Admin setting triggers first-use provisioning. A disabled or expired
key, an empty balance or a service error leaves the saved key unchanged. Check the key status
and group balance before retrying. WebAdmin shares concurrent provisioning within one server
process. When starting several replicas for the first time, initialize one before adding others.

## Usage

Components and hooks should use the WebAdmin-owned Gateway boundary:

```typescript
import { getBrowserGatewayClient } from '@/lib/client/browserGatewayClient';

const client = await getBrowserGatewayClient();
const models = await client.discovery.getModels();
```

Do not import a published Gateway/Common package or read the SDK workspace from WebAdmin code.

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

New and existing virtual keys start with an empty function allowlist after the entitlement
migration. Assign the required configuration IDs to keys used for function discovery, direct
execution, or agentic tool calls. Browser keys inherit access from their parent virtual key.

Open **Virtual Keys → Edit WebAdmin key** to grant or revoke access for Chat and Test Function.
This reads the configured key ID without creating a key. If it has never been configured, open
Chat once to initialize it. Chat also requires a model with function calling enabled.

When creating an operator-managed key, copy the plaintext before closing the dialog.
Subsequent views display only the prefix. Clearing a rate limit removes it on save.

To grant access, set `functionConfigurationIds` on key creation or send a JSON Merge Patch to
`/v1/admin/virtual-keys/{id}` with the key's current ETag in `If-Match`. For example,
`{"functionConfigurationIds":[12,34]}` replaces the allowlist with those two configurations.
An empty array or `null` clears the list. Omitting the field preserves it.

## Security properties

- The persistent WebAdmin virtual key is handled server-side.
- In production, the browser uses short-lived Gateway tokens and one-use Admin credentials.
- Gateway authentication uses `Authorization: Bearer <opaque-key>`.
- The [development bypass](../../docs/configuration.md#webadmin-sign-in) returns the backend master
  key to the browser and must only be used on an isolated host.
- Browser-visible credentials should still be treated as sensitive and never logged.

See [Gateway API Boundary](./GATEWAY_API_BOUNDARY.md) and
[Admin API Boundary](./ADMIN_API_BOUNDARY.md) for maintenance rules.
