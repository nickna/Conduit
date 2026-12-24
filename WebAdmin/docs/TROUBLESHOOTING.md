# Troubleshoot WebAdmin

Find the **first failed request** in the browser's Network panel. Record the
page, request method, path without query parameters, status, time and request
or task ID. Keep credentials, request bodies, prompts and private files out
of logs, screenshots and issue reports.

## Identify the failing service

| Symptom | First check |
| --- | --- |
| The page redirects or the browser receives HTML instead of JSON | Check the [sign-in and access rules](SECURITY-CONSIDERATIONS.md#check-access). A valid Clerk session still needs the administrator claim. |
| `/api/auth/ephemeral-master-key` fails | Check WebAdmin's connection to Admin and the shared backend key. Each direct production Admin request needs a [new credential](ADMIN_API_BOUNDARY.md), even when loading the next page. |
| `/api/auth/ephemeral-key` fails | Check the [existing WebAdmin key and group](VIRTUAL-KEY-MANAGEMENT.md#when-key-issuance-fails) before provisioning anything. |
| Issuance succeeds but a call to Admin or Gateway fails | Compare the browser's destination with the [external URLs](../README.md#environment-variables). Check HTTPS, allowed origins and [proxy headers](../../docs/configuration.md#webadmin-sign-in). |
| Only batch pages or downloads fail | Inspect the [same-origin proxy](API_ROUTE_STANDARD.md#existing-handlers) and server connection to Admin. For an expired file, check [batch retention](../../docs/operations/batch-rollout.md). |

The production [server client](../src/lib/server/api-client-config.ts) rejects
loopback service URLs. Use backend addresses reachable from WebAdmin for
the `*_BASE_URL` settings. Compose service names usually resolve only inside
the Docker network.

## Investigate an operation

- **Empty selector or incomplete export.** Check [pagination](ADMIN_API_BOUNDARY.md#paged-results-and-exports)
  and the result of each read. For a missing model or tool, check [chat discovery](chat-features.md)
  and [function grants](VIRTUAL-KEY-MANAGEMENT.md#function-access).
- **Unexpected provider.** Compare the alias and provider mapping ID in
  [Request Logs](admin/routing/README.md#check-which-route-ran). Check the
  mapping's enabled state, price and the current policy.
- **429 or interrupted work.** Check `Retry-After` and the [rate limits](../../docs/operations/rate-limiting.md).
  Reconcile a [partial chat response](chat-features.md#incomplete-responses),
  [video task](websocket-integration.md#recover-a-video-task) or
  [bulk import](BULK_MAPPING_FEATURE.md#resolve-a-partial-import) before
  submitting again. See [retry behavior](GATEWAY_API_BOUNDARY.md#retries-and-uncertain-outcomes).

## Check a local stack

Run these commands in PowerShell 7 from the repository root. Stop following
the logs with Ctrl+C.

```powershell
./scripts/dev.ps1 -Status
./scripts/dev.ps1 -Logs -LogService webadmin
```

WebAdmin's `/api/health` only checks the UI process. Verify
[readiness on both APIs](../../docs/monitoring.md#health-endpoints) as well.
If edits are missing, check Compose Watch. Use
[`./scripts/dev.ps1 -WebAdmin`](../../scripts/README.md) to rebuild the UI,
start its dependencies and resume watching.

For type or dependency failures, use the [host checks](../README.md#checks).
After a contract change, [regenerate and verify both APIs](ARCHITECTURE.md#contract-workflow).
Keep the lockfile when reinstalling dependencies. Follow the
[override procedure](../../docs/operations/npm-lockfile-overrides.md)
for dependency changes.
