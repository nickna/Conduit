# WebAdmin route handlers

For ordinary browser requests, use the [Admin](ADMIN_API_BOUNDARY.md) or
[Gateway](GATEWAY_API_BOUNDARY.md) client. Add a Next.js route when WebAdmin
must hold a credential, verify the operator for a backend action or answer a
request itself.

## Existing handlers

Each entry links to one handler in the [route tree](../src/app/api/).
Paths are relative to `/api`.

| Route | Methods and behavior |
| --- | --- |
| [auth/ephemeral-key](../src/app/api/auth/ephemeral-key/route.ts) | GET returns the WebAdmin virtual key ID or `null`. POST issues a short-lived Gateway token and returns the browser-facing Gateway URL. |
| [auth/ephemeral-master-key](../src/app/api/auth/ephemeral-master-key/route.ts) | POST issues a single-use Admin credential in production. The [development bypass](../../docs/configuration.md#webadmin-sign-in) returns the backend master key. |
| [auth/grafana](../src/app/api/auth/grafana/route.ts) | GET answers the Nginx authorization subrequest with 204, 401 or 403. |
| [batches](../src/app/api/batches/%5B%5B...segments%5D%5D/route.ts) | GET lists jobs, reads one job or streams its input, output or error file. POST requests cancellation for one job. |
| [error-reports](../src/app/api/error-reports/route.ts) | POST returns 204 when reporting is off. Otherwise it limits reports to 64 KiB, validates, scrubs and samples them before forwarding. |
| [health](../src/app/api/health/route.ts) | GET checks WebAdmin liveness independently of Clerk and both APIs. |

Keep development private. In development, credential and batch routes
bypass Clerk only with `CLERK_AUTH_ENABLED=false`. The Grafana handler
bypasses Clerk for any value other than `true`, including an unset variable.
Production requires a [signed-in site administrator](SECURITY-CONSIDERATIONS.md#check-access)
for all three.

## Adding or changing a route

1. Review [proxy.ts](../src/proxy.ts). The proxy normally redirects
   unauthorized users. Include privileged JSON or file endpoints in
   `requiresApiStatus` when clients need HTTP 401 or 403 instead.
   The Grafana handler checks access itself so Nginx receives a status.
2. In a privileged handler, call [webAdminOperator](../src/lib/server/site-admin-auth.ts)
   before reading sensitive inputs or contacting a backend. Return its
   denial status. Derive the actor from the verified session.
3. Validate input and use [getServerAdminClient or getServerGatewayClient](../src/lib/server/api-client-config.ts).
   Both helpers return clients synchronously. The Gateway helper takes a
   virtual key. For operator attribution or private downloads, follow the
   [batch proxy](../src/lib/server/batch-proxy.ts). It restricts upstream
   operations and query parameters, sets `X-Admin-User-Id` itself and
   streams files without forwarding browser credentials.
4. Check intent before a mutation. For example, `POST /api/batches/{id}/cancel`
   requires `X-Conduit-Batch-Action: cancel` and either `Sec-Fetch-Site: same-origin`
   or a matching `Origin`. The proxy sends no caller-supplied body.
5. Return explicit statuses and use [toApiErrorResponse](../src/lib/errors/api-errors.ts)
   for JSON errors where appropriate. Mark credentials and private files
   `Cache-Control: private, no-store`. Keep secrets and raw bodies out of logs.
6. Update the table above. The [route check](../../scripts/ci/script-references.test.mjs)
   expects one link per handler. Cover denial before backend access, bad
   input, success and backend failures. See the [credential tests](../src/app/api/auth/ephemeral-key/route.test.ts),
   [batch proxy tests](../src/lib/server/batch-proxy.test.ts) and
   [WebAdmin checks](../README.md#checks).
