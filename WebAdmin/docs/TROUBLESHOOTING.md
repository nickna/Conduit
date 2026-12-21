# Troubleshooting WebAdmin

Use browser developer tools to inspect request paths, statuses and timing.
Keep credentials, auth headers, keys, request bodies and user content out
of logs and issue reports.

## Sign-in and credentials

- **Signed out or 401** — Check that the Clerk session is active. For
  **access denied or 403**, verify the session includes the administrator's
  `metadata.siteadmin: true` claim. Use the [sign-in guide](../../docs/configuration.md#webadmin-sign-in)
  for the required Clerk settings. Keep the development bypass private.
- **Admin requests fail after the first call** — Check the
  [Admin client](ADMIN_API_BOUNDARY.md). Every production browser request
  needs a new credential, even when several requests run inside one callback.
- **No Gateway key** — Check the [WebAdmin virtual key](VIRTUAL-KEY-MANAGEMENT.md)
  and group balance. A disabled or expired key, insufficient balance or a
  failed lookup calls for investigating that condition. Preserve the stored
  key and its grants. Provision only on confirmed absence.
- **Chat tools missing** — Check the model's function-calling capability and
  the [function grants](VIRTUAL-KEY-MANAGEMENT.md#function-access) on the
  parent key. Discovery only returns functions that key can use.

## Network and API requests

1. From the repository root, run `./scripts/dev.ps1 -Status`. Check
   [readiness](../../docs/monitoring.md#health-endpoints) for both APIs and
   use `./scripts/dev.ps1 -Logs -LogService webadmin` for the UI.
2. For CORS or connection failures, compare the [browser-facing URLs](../README.md#environment-variables)
   with the addresses the browser can reach. Keep Compose-internal addresses
   for the server. Check that both APIs allow the WebAdmin origin and the
   reverse proxy preserves the response headers.
3. For 429 responses, inspect `Retry-After` and the relevant
   [rate limit](../../docs/operations/rate-limiting.md). Avoid stacking
   automatic retries in hooks and clients. Follow the [Gateway retry rules](GATEWAY_API_BOUNDARY.md)
   for writes. For a lost video status response, keep the original task ID
   and [check its outcome](websocket-integration.md) before taking action.
4. For slow tables, check duplicate fetches, page sizes and the
   [pagination contract](ADMIN_API_BOUNDARY.md) before changing cache settings.

## Local changes and type errors

- If edits are missing, check Compose Watch and the build logs. Use
  `./scripts/dev.ps1 -WebAdmin` to rebuild the UI and resume watching.
  See the [development script guide](../../scripts/README.md).
- For type errors, check the [local API boundaries](ARCHITECTURE.md#api-boundaries).
  For an API change, [regenerate and verify the contracts](../../docs/api-guides/openapi-maintenance.md#maintaining-documentation).
  Keep generated files in sync with both services.
- Use the [host checks](../README.md#checks) to isolate lint, type,
  dependency and test failures. Keep the committed lockfile when reinstalling
  dependencies. For override changes follow the [lockfile procedure](../../docs/operations/npm-lockfile-overrides.md).
  Run production builds outside the development container.

If an issue persists, record the affected page, browser version, request
status and a minimal reproduction with sanitized data.
