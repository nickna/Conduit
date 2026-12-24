# WebAdmin access and credentials

**Keep the development stack private.** With `NODE_ENV=development` and
`CLERK_AUTH_ENABLED=false` the [local bypass](../src/lib/server/site-admin-auth.ts)
gives anyone who can reach WebAdmin administrator access. The Admin credential
route returns the backend master key itself. Supplying Clerk keys alone leaves
the bypass active. For shared deployments, follow [WebAdmin sign-in](../../docs/configuration.md#webadmin-sign-in).

## Check access

With Clerk enabled, the [request proxy](../src/proxy.ts) checks for a signed-in
user with `metadata.siteadmin` set to the boolean `true` in the session claims.
Test with all three identities after changing sign-in or proxy settings.

| Request | Signed out | Signed in without the claim | Site administrator |
| --- | --- | --- | --- |
| Protected page | Redirect to sign-in | Redirect to `/access-denied` | Open the page |
| Credential or batch route | 401 | 403 | Proceed to request validation and backend checks |
| [Grafana authorization](../src/app/api/auth/grafana/route.ts) | 401 | 403 | 204 |

[`GET /api/health`](../src/app/api/health/route.ts) is public and checks WebAdmin
liveness only. The Grafana route handles its own authorization so Nginx
receives status codes. See [route handling](API_ROUTE_STANDARD.md#existing-handlers)
for development exceptions.

## Which credential belongs where?

A Clerk session lets an operator use WebAdmin. The two APIs each require
their own credential. Check the [browser and server URLs](../README.md#environment-variables)
when issuance succeeds but the subsequent request fails.

| Production request | Credential and scope |
| --- | --- |
| Browser → Admin | The [Admin client](../src/lib/client/adminClient.ts) calls [`POST /api/auth/ephemeral-master-key`](../src/app/api/auth/ephemeral-master-key/route.ts) for a fresh single-use `X-Master-Key` on every request, including each page of a list. |
| Browser → Gateway | The [browser client](../src/lib/client/browserGatewayClient.ts) sends a short-lived token in `Authorization: Bearer <token>`. Operators share the parent key's grants and group balance. |
| WebAdmin server → Admin | The [server client](../src/lib/server/api-client-config.ts) uses `CONDUIT_API_TO_API_BACKEND_AUTH_KEY`. The [batch proxy](../src/lib/server/batch-proxy.ts) also sends the verified operator ID as `X-Admin-User-Id`. |
| WebAdmin server → Gateway | The [token route](../src/app/api/auth/ephemeral-key/route.ts) uses the persistent [WebAdmin virtual key](VIRTUAL-KEY-MANAGEMENT.md#first-use) to request a token. The parent secret stays on the server. |

## Verify a change

- Authenticate before reading sensitive input or contacting either backend.
  Check both denied paths in the [Admin key](../src/app/api/auth/ephemeral-master-key/route.test.ts),
  [Gateway token](../src/app/api/auth/ephemeral-key/route.test.ts) and
  [batch proxy tests](../src/lib/server/batch-proxy.test.ts).
- Verify successful credential responses use `Cache-Control: private, no-store`.
  Check their shapes with the [runtime schemas](../src/lib/api-transport/critical-response-validation.ts).
  Keep keys, authorization headers and request bodies out of logs and screenshots.
  Review [error sanitization](../src/lib/utils/error-reporting.ts) before adding diagnostic fields.
- If a credential leaks, restrict access and revoke or rotate it. Review
  [security logs](../../docs/monitoring.md#security-monitoring), key usage and group
  charges before restoring access. Preserve audit and billing records.
