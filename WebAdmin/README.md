# Conduit WebAdmin

WebAdmin is the Next.js administration interface for Conduit. It uses
TypeScript, Mantine, React Query and Zustand. See the [architecture](docs/ARCHITECTURE.md)
for request flow and the [documentation index](docs/README.md) for feature guides.

## Quick start

**Keep development private.** The development overlay bypasses Clerk and can
return the backend master key to the browser. For shared access follow the
[production sign-in instructions](../docs/configuration.md#webadmin-sign-in).

Follow the [local setup](../README.md#quick-start) and run `./scripts/dev.ps1`
from the repository root in PowerShell 7. Open [WebAdmin](http://localhost:3000).
Compose Watch syncs source changes and rebuilds when dependencies change. Use
the [development script](../scripts/README.md) for status, logs and rebuilds.

## Development

### API integration

Use the application clients under [src/lib/client](src/lib/client/). They
manage credentials and use generated Admin and Gateway types with `openapi-fetch`.

- Call [withAdminClient](src/lib/client/adminClient.ts) for
  [Admin operations](docs/ADMIN_API_BOUNDARY.md). In production each outgoing
  browser request uses a fresh, single-use master key.
- Await [getBrowserGatewayClient](src/lib/client/browserGatewayClient.ts) for
  [Gateway operations](docs/GATEWAY_API_BOUNDARY.md). Browser requests use a
  short-lived token for the WebAdmin virtual key. See [virtual key management](docs/VIRTUAL-KEY-MANAGEMENT.md)
  for first use and function permissions.
- Keep application code independent of external SDK packages and workspaces.
  Use [Next.js routes](docs/API_ROUTE_STANDARD.md) for server-only work.
  Regenerate [contracts and wire types together](../docs/api-guides/openapi-maintenance.md#maintaining-documentation)
  when an HTTP shape changes.

### Checks

Run checks on the host from the repository root. The development container
manages its own dependencies and `.next` volume. Use a separate environment
for production builds.

```powershell
npm ci --prefix WebAdmin
npm --prefix WebAdmin run lint
npm --prefix WebAdmin run type-check
npm --prefix WebAdmin run check:api-boundary
npm --prefix WebAdmin test -- --runInBand
```

Add tests for changed behavior and check the affected screen in a browser.
See [contributor guidance](../AGENTS.md), [package scripts](package.json)
and [CI validation](../docs/operations/ci-validation.md) for additional checks.

### Dependency maintenance

When changing dependency overrides, follow the [verified lockfile refresh procedure](../docs/operations/npm-lockfile-overrides.md).
`npm --prefix WebAdmin run check:dependency-overrides` checks both the locked
coverage parser and the installed consumer. A lockfile-only refresh can retain
an obsolete nested dependency.

## Features

### Chat and video generation

[Chat](docs/chat-features.md) supports JSON and server-sent events. Video
generation uses [SignalR for progress](docs/websocket-integration.md) and an
authenticated status read for the final outcome. Keep the original task ID
when a status read fails. Resubmitting generation can incur a second charge.

### Batch jobs

Open **Core Management → Batch Jobs** to filter history, inspect request outcomes and billing, request cancellation, or download retained private files. Actual costs are settled amounts from the original billing group. The detail view labels the standard-price comparison and estimated savings. See [operator recovery](../docs/api-guides/batch-billing.md#operator-recovery) for jobs that need reconciliation.

The [batch proxy](src/lib/server/batch-proxy.ts) verifies site administrator
access and sends the operator identity and deployment credentials to Admin.
The local development bypass records the actor as `development-siteadmin`.

## Environment Variables

Use [Compose](../docker-compose.yml) and the [environment template](../.env.example)
to configure the services. In production WebAdmin verifies the signed-in
user's `siteadmin: true` claim through Clerk. See [security considerations](docs/SECURITY-CONSIDERATIONS.md)
for credential handling.

| Variable | Description | Default |
|----------|-------------|---------|
| `CONDUIT_ADMIN_API_EXTERNAL_URL` | Browser-facing Admin endpoint | `http://localhost:5002` |
| `CONDUIT_API_EXTERNAL_URL` | Browser-facing Gateway endpoint | `http://localhost:5000` |
| `CONDUIT_ADMIN_API_BASE_URL` | Server-facing Admin endpoint | `http://admin:8080` in Compose |
| `CONDUIT_API_BASE_URL` | Server-facing Gateway endpoint | `http://api:8080` in Compose |
| `CONDUIT_API_TO_API_BACKEND_AUTH_KEY` | Backend service authentication key | Required |
| `NEXT_PUBLIC_CLERK_PUBLISHABLE_KEY` | Clerk publishable key for authentication | Required with Clerk |
| `CLERK_SECRET_KEY` | Clerk secret key for authentication | Required with Clerk |
| `CLERK_AUTH_ENABLED` | Set to `true` for shared access | `true` in base Compose, `false` in the development overlay |
| `ERROR_REPORTING_URL` | Server-side ingestion URL for scrubbed browser errors. Leave empty to disable reporting. | Disabled |
| `ERROR_REPORTING_TOKEN` | Optional bearer token used only by the same-origin reporting proxy | None |
| `ERROR_REPORTING_SAMPLE_RATE` | Deterministic fraction of unique errors forwarded (`0`-`1`) | `1` |
| `ERROR_REPORTING_RELEASE` | Release/build identifier attached by the server proxy | `unknown` |
| `ERROR_REPORTING_ENVIRONMENT` | Deployment environment attached by the server proxy | `development` in Compose |

Browser errors are deduplicated and scrubbed before being posted to `/api/error-reports`. The
proxy scrubs them again and never exposes its backend URL or token to the browser. Prompts,
generated content, request/response bodies, credentials, authorization data, and URL query strings
are removed. Reporting and transport failures are best-effort and never interrupt the UI.

Production builds emit browser source maps for operator symbolication. The bundled Nginx
edge denies public `.map` requests. Retain or upload the maps from the build artifact to the
configured reporting system under the same `ERROR_REPORTING_RELEASE` value.

## Docker deployment

The Compose Nginx edge serves WebAdmin on port 3000 and routes `/grafana/` to
the private Grafana service. The edge checks administrator access through the
[Grafana authorization route](src/app/api/auth/grafana/route.ts). Set the
private `CONDUIT_GRAFANA_ADMIN_PASSWORD` and configure `CONDUIT_GRAFANA_ROOT_URL`
for the public subpath. See [monitoring](../docs/monitoring.md).

## License

ISC
