# WebAdmin route handlers

For ordinary UI requests, use the [Admin](ADMIN_API_BOUNDARY.md) or
[Gateway](GATEWAY_API_BOUNDARY.md) client. Add a Next.js route when an
operation needs server credentials, operator attribution or a WebAdmin
health, authorization or error-reporting endpoint.

## Existing handlers

Link each handler in the [route tree](../src/app/api/) from this table.

| Route under `/api` | Responsibility |
| --- | --- |
| [auth/ephemeral-key](../src/app/api/auth/ephemeral-key/route.ts) | GET returns the configured virtual key ID. POST issues a short-lived Gateway credential. |
| [auth/ephemeral-master-key](../src/app/api/auth/ephemeral-master-key/route.ts) | Issues a single-use Admin credential in production. The [local bypass](../../docs/configuration.md#webadmin-sign-in) can return the development master key. |
| [auth/grafana](../src/app/api/auth/grafana/route.ts) | Answers the Nginx authorization subrequest with a status code. |
| [batches](../src/app/api/batches/%5B%5B...segments%5D%5D/route.ts) | The [batch proxy](../src/lib/server/batch-proxy.ts) forwards allowed Admin batch reads, cancellation and private downloads with the verified operator identity. |
| [error-reports](../src/app/api/error-reports/route.ts) | Validates, scrubs and samples browser reports before optional forwarding. |
| [health](../src/app/api/health/route.ts) | Serves a minimal liveness response independent of Clerk. |

## Adding or changing a route

1. Check [proxy access rules](../src/proxy.ts). For privileged operations,
   call [webAdminOperator](../src/lib/server/site-admin-auth.ts) before reading
   sensitive inputs or contacting a backend. Return the denial status.
2. Validate inputs and call [getServerAdminClient or getServerGatewayClient](../src/lib/server/api-client-config.ts).
   The Gateway helper takes a virtual key and returns a client synchronously.
   When forwarding an operator identity or streaming a private file, follow
   the batch proxy's typed `openapi-fetch` example. Use generated contracts
   and restrict upstream paths and methods.
3. Return an explicit status. For JSON errors use [toApiErrorResponse](../src/lib/errors/api-errors.ts)
   where appropriate. Mark credential and private download responses
   `Cache-Control: private, no-store`. Keep keys, authorization headers and
   sensitive request bodies out of logs.
4. Cover denied access, success, invalid input and backend failures. See the
   [credential route tests](../src/app/api/auth/ephemeral-key/route.test.ts)
   and [batch proxy tests](../src/lib/server/batch-proxy.test.ts).
   Run the [WebAdmin checks](../README.md#checks).
