# Conduit WebAdmin

WebAdmin is Conduit's Next.js administration interface. Manage providers,
model mappings, prices and access through Admin, then try the configured
models through Gateway. Browse the [feature guides](docs/README.md) or
[troubleshoot a failed request](docs/TROUBLESHOOTING.md).

## Quick start

**Keep the development stack private.** The development overlay bypasses
Clerk. Anyone who can reach WebAdmin can obtain the backend master key.
For shared access, follow [production sign-in](../docs/configuration.md#webadmin-sign-in).

Check the [Docker and PowerShell prerequisites](../scripts/README.md#start-a-local-stack).
Run commands from the repository root in PowerShell 7.

```powershell
./scripts/dev.ps1
```

The script creates a missing root `.env`, preserves existing settings and
starts both APIs and WebAdmin. Open [WebAdmin](http://localhost:3000).
Compose Watch syncs source edits and rebuilds on changes to `package.json`,
`package-lock.json` or the Dockerfile. Ctrl+C stops the watcher and leaves
the services running. Use `./scripts/dev.ps1 -Status` to check them or
`./scripts/dev.ps1 -Down` to stop them and keep the data.

On an empty installation, [import models and prices](../docs/api-guides/model-catalog.md#first-import)
and [configure a chat route](../docs/configuration.md#configure-your-first-chat-route).
[Chat](docs/chat-features.md) and media generation can incur charges.
If a saved image or video model has been retired, select an available model
before generating. Rejected drafts stay editable. **Dismiss** clears the image
error. Submitting again starts a new request.
Keep the original task ID to [check a video outcome](docs/websocket-integration.md).

After a reload, use **Check status** on an unresolved video. **Clear History**
keeps outstanding task IDs. Save a copy of the ID before clearing browser
storage or switching devices. Resubmitting can incur a second charge.

## Administration and diagnostics

- In **IP Filtering**, review the saved global policy before changing rules.
  Disabling filtering also disables per-key IP rules. Test failures mean the
  decision is unknown. Confirm policy changes after reviewing the default
  behavior for requests without matching rules.
- In **Provider Errors**, select **Review keys**. Clearing recorded errors and
  re-enabling credentials are separate actions. Check the affected keys,
  including any sharing an account, before confirming recovery.
- **Virtual Keys** shows expiration separately from the enabled setting. Enter
  expiration in local time or clear the field to remove it. Check the selected
  group and balance in **Add Credits** before saving.
- For providers with secret settings, finish setup in **Add New Credential**.
  Bedrock bearer keys need no AWS secret. IAM access key IDs require the matching
  secret, plus a session token for temporary credentials. To complete an
  existing ID, use **Repair IAM credential** on its credential menu.
- **Models** lists configured mappings separately from catalog support. Leave
  provider overrides at **Inherit** to follow the model defaults. Clearing
  model parameters restores the series defaults.
- In **Provider Sync**, applying a removal or deprecation disables the indicated
  mapping immediately, including when the provider lists a future expiration.
- **Prompt Caching** keeps policy edits while you filter or retry analytics.
  Review any unreadable stored policy before confirming replacement.
- **Request Logs** matches the selected alias exactly and filters successes
  (200–299) and errors (400–599) before pagination. Custom dates include the
  entire last local day. **Refresh** advances relative date ranges and preserves
  custom dates. CSV and JSON exports contain the current page. Admin API
  callers can opt in with `exactModel=true` and use either `status` or
  `statusGroup` (`success` or `error`) on a request.
- **Media Assets** scopes selections to one key. Changing the group clears
  the selection immediately. Both dates in the filter include the full local
  calendar day. Download counts reflect files handed to the browser.
- Review [media cleanup](../docs/operations/deployment/media-cleanup-configuration.md#manual-cleanup)
  before changing retention or deleting stored files.

## Batch jobs

In **Core Management → Batch Jobs**, select **Only jobs needing attention**
and **Apply filters**. Open a job ID to inspect request outcomes and download
retained files. **Actual settled cost** shows the charge to the original
billing group. **Estimated standard cost** and **Estimated savings** are
[comparisons](../docs/api-guides/batch-billing.md#monitoring-in-webadmin).

For an eligible job, choose **Request cancellation → Confirm cancellation**,
then **Refresh status**. Completed work can still be billed. Keep the job ID
for [settlement and recovery](../docs/api-guides/batch-billing.md#operator-recovery).
The [batch proxy](src/lib/server/batch-proxy.ts) sends the verified operator
ID to Admin. The development bypass records `development-siteadmin`.

## Environment variables

For Compose, use the [root template](../.env.example). The [base service](../docker-compose.yml)
sets the internal addresses directly. The [development overlay](../docker-compose.dev.yml)
changes the WebAdmin image target and sign-in mode.

| Caller | Gateway | Admin |
| --- | --- | --- |
| WebAdmin server | `CONDUIT_API_BASE_URL` → `http://api:8080` in Compose | `CONDUIT_ADMIN_API_BASE_URL` → `http://admin:8080` in Compose |
| Browser | `CONDUIT_API_EXTERNAL_URL` → `http://localhost:5000` locally | `CONDUIT_ADMIN_API_EXTERNAL_URL` → `http://localhost:5002` locally |

Set external URLs to service roots the browser can reach. Allow the WebAdmin
origin on both APIs. The [production server client](src/lib/server/api-client-config.ts)
rejects loopback base URLs.

- Share `CONDUIT_API_TO_API_BACKEND_AUTH_KEY` between the two APIs and
  server-side WebAdmin. Keep it out of public variables and browser logs.
- Base Compose sets `CLERK_AUTH_ENABLED=true`. Supply
  `NEXT_PUBLIC_CLERK_PUBLISHABLE_KEY` and `CLERK_SECRET_KEY` and include
  the boolean `metadata.siteadmin` claim set to `true` in the session. The overlay
  sets `CLERK_AUTH_ENABLED=false` even when Clerk keys are present.
  [Check access](docs/SECURITY-CONSIDERATIONS.md) before sharing a deployment.

### Run Next.js on the host

If Admin and Gateway already run separately and port 3000 is free, install
the [host dependencies](#checks). Use [WebAdmin/.env.example](.env.example)
to create `WebAdmin/.env.development.local` if absent. Set the local backend
secret and both Clerk keys. Bind the server to loopback.

```powershell
npm --prefix WebAdmin run dev -- --hostname 127.0.0.1 --port 3000
```

Open `http://localhost:3000` to match the default allowed origin. This
command runs only Next.js. The Compose proxy already uses port 3000 when
the full stack is running.

### Grafana and error reporting

The [Compose proxy](../nginx/webadmin.conf) checks [operator access](src/app/api/auth/grafana/route.ts)
before forwarding `/grafana/`. Keep Grafana private because it allows
anonymous viewing internally. Set `CONDUIT_GRAFANA_ADMIN_PASSWORD` and
use the full public URL ending in `/grafana/` for `CONDUIT_GRAFANA_ROOT_URL`.

The [production browser reporter](src/lib/utils/error-reporting.ts) scrubs
errors, deduplicates them for ten seconds and posts to `/api/error-reports`.
Keep credentials, prompts and raw payloads out of diagnostics. The
[server route](src/app/api/error-reports/route.ts) scrubs reports again.

| Server setting | Behavior |
| --- | --- |
| `ERROR_REPORTING_URL` and optional `ERROR_REPORTING_TOKEN` | Destination and Bearer token for forwarding. An empty URL disables forwarding and returns 204. |
| `ERROR_REPORTING_SAMPLE_RATE` | Fraction from 0 to 1, default 1. A 202 can mean the report was sampled out. Verify delivery at the receiver. |
| `ERROR_REPORTING_RELEASE` and `ERROR_REPORTING_ENVIRONMENT` | Compose defaults to `unknown` and `development` even for the production image. Set both for each deployment. |

[Production builds](next.config.js) emit browser source maps. Keep them
private and match them to `ERROR_REPORTING_RELEASE`. The bundled proxy
returns 404 for WebAdmin `.map` requests.

## Development

Follow the [application architecture](docs/ARCHITECTURE.md) and use
[Admin](docs/ADMIN_API_BOUNDARY.md) for management, [Gateway](docs/GATEWAY_API_BOUNDARY.md)
for inference and [Next.js routes](docs/API_ROUTE_STANDARD.md) for server-only
operations. When an HTTP shape changes, [regenerate both contracts and clients](../docs/api-guides/openapi-maintenance.md#maintaining-documentation).

### Checks

Use [Node 22 as in CI](../.github/workflows/ci.yml) on the host. Run
`npm ci` on first use and after lockfile changes. Compose manages its own
dependencies and `.next` volume. Use a separate environment for production builds.

```powershell
npm ci --prefix WebAdmin
npm --prefix WebAdmin run lint
npm --prefix WebAdmin run type-check
npm --prefix WebAdmin run check:api-boundary
npm --prefix WebAdmin test -- --runInBand
```

Exercise changed screens in a browser. For [dependency overrides](../docs/operations/npm-lockfile-overrides.md),
run `npm --prefix WebAdmin run check:dependency-overrides` after installation.
See the [package scripts](package.json) and [CI checks](../docs/operations/ci-validation.md).

## License

The [WebAdmin package](package.json) declares ISC. The [repository license](../LICENSE) is MIT.
