# Conduit WebAdmin Architecture

## Overview

WebAdmin owns focused TypeScript boundaries for the ConduitLLM Admin and Gateway APIs. Application
code uses repository-local clients backed by generated OpenAPI types.

```mermaid
flowchart LR
    Browser[WebAdmin browser] --> AdminClient[Local Admin API boundary]
    Browser --> GatewayClient[Local Gateway API boundary]
    AdminClient -->|X-Master-Key\nephemeral master key| Admin[Admin API]
    GatewayClient -->|Bearer\nephemeral virtual key| Gateway[Gateway API]
    Browser --> WebAdminServer[Next.js credential and batch routes]
    WebAdminServer --> Admin
    WebAdminServer --> Gateway
    Contract[Committed OpenAPI contracts] --> Generated[Generated wire types]
    Generated --> AdminClient
    Generated --> GatewayClient
```

## API boundaries

- `src/lib/admin-api` contains the local Admin client and service models.
- `src/lib/gateway-api` contains the focused Gateway client used by chat, discovery, functions,
  image generation, video generation, and media uploads.
- `src/lib/conduit-common` contains the shared HTTP, validation, formatting, and error primitives
  required by those local clients.
- `src/generated/admin-api.ts` and `src/generated/gateway-api.ts` are generated from the committed
  OpenAPI JSON contracts. They describe wire shapes; UI-facing models may adapt those shapes.

## Authentication flow

In production, direct browser calls to Admin request a fresh, single-use master key through
`/api/auth/ephemeral-master-key`. The local Admin client sends it in `X-Master-Key` and disables
retries because a retried request would need a new key.
The [batch proxy](../src/lib/server/batch-proxy.ts) checks the operator and calls Admin
from the server. Keep the [development bypass](../../docs/configuration.md#webadmin-sign-in)
private because it can return the backend master key to the browser.

Gateway operations request a short-lived ephemeral virtual key through `/api/auth/ephemeral-key`.
The server obtains the WebAdmin virtual key from the Admin API and asks the Gateway to mint the
ephemeral key. Browser Gateway requests send that opaque key as `Authorization: Bearer ...`.

## Streaming and long-running work

Chat completions use the local SSE parser. Video generation starts an asynchronous Gateway task,
uses [SignalR for progress](websocket-integration.md) when available, and polls the authenticated
status endpoint to determine the outcome. Media uploads use the browser's upload progress events.

## Contract workflow

Follow [offline generation](../../docs/api-guides/openapi-maintenance.md#maintaining-documentation)
to regenerate both service contracts and WebAdmin wire types together.
Run `npm --prefix WebAdmin run check:api-boundary` from the repository root.
CI repeats generation, validates both contracts and rejects drift.

## Docker development

The WebAdmin image installs only `WebAdmin/package.json` and its lockfile. Compose Watch syncs the
WebAdmin tree and rebuilds only for WebAdmin manifest, lockfile, or Dockerfile changes; the retired
SDK workspace is no longer part of the development loop.
