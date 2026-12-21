# WebAdmin access and credentials

For shared access, follow [WebAdmin sign-in](../../docs/configuration.md#webadmin-sign-in)
and check the [deployment settings](../README.md#environment-variables).
The development overlay bypasses Clerk and can return the backend master key
to the browser. Keep it on an isolated host. Adding Clerk keys alone leaves
that bypass active.

## Which credential belongs where?

| Operation | Identity or credential | Where to check |
| --- | --- | --- |
| Sign in to WebAdmin | Clerk session with `metadata.siteadmin` set to boolean `true` | [Request proxy](../src/proxy.ts) and [operator check](../src/lib/server/site-admin-auth.ts) |
| Server request to Admin | `CONDUIT_API_TO_API_BACKEND_AUTH_KEY` | [Server client](../src/lib/server/api-client-config.ts) |
| Direct browser request to Admin in production | Fresh single-use key in `X-Master-Key` for each request, including pagination | [Admin client](ADMIN_API_BOUNDARY.md) |
| Direct browser request to Gateway | Short-lived bearer token. The persistent WebAdmin virtual key stays on the server. | [Virtual key management](VIRTUAL-KEY-MANAGEMENT.md) |
| Batch operation | The server verifies the operator and sends the operator ID and deployment credentials to Admin. | [Batch proxy](../src/lib/server/batch-proxy.ts) |

Grant only the models and [functions](VIRTUAL-KEY-MANAGEMENT.md#function-access)
that the WebAdmin key needs. Check [rate limits](../../docs/operations/rate-limiting.md)
and the key group's balance before enabling billable operations.

## Verify a change

- Test signed-out, non-admin and administrator access with Clerk enabled.
  Credential and batch handlers should return 401 for a missing session and
  403 for a signed-in user without the claim. The public health route tests
  liveness only.
- Keep production secrets server-side. Treat short-lived browser credentials
  as sensitive. Never include keys, request bodies or authorization headers
  in logs, screenshots, test snapshots or error reports.
- Follow the [route standard](API_ROUTE_STANDARD.md) for authentication and
  validation. Test sensitive responses with the [runtime schemas](../src/lib/api-transport/critical-response-validation.ts)
  and review [error sanitization](../src/lib/utils/error-reporting.ts) before
  adding diagnostic fields.
- Use the [monitoring guide](../../docs/monitoring.md#security-monitoring)
  to investigate access failures. If a credential is exposed, restrict access,
  identify the affected credential and rotate or revoke it. Review usage
  before restoring access. Preserve billing and audit records.
