# Conduit API services

Check local credentials by [listing model mappings](ConduitLLM.Admin/README.md#list-model-mappings)
or [listing models](ConduitLLM.Gateway/README.md#list-models). Both reads work
without calling a model provider.

| Task | API | Local port | Compose address | Credential |
| --- | --- | --- | --- | --- |
| Configure providers, models, prices and access | [Admin](ConduitLLM.Admin/README.md) | 5002 | `http://admin:8080` | `X-Master-Key` |
| List models or run inference | [Gateway](ConduitLLM.Gateway/README.md) | 5000 | `http://api:8080` | `Authorization: Bearer <virtual-key>` |

Use [WebAdmin](../WebAdmin/README.md) or Admin to change
[runtime configuration](../docs/configuration.md#runtime-configuration-in-the-admin-ui)
in PostgreSQL. For code changes, use the [feature map](../docs/architecture/README.md)
to find handlers, shared dependencies and tests.

## Run the APIs

Run these commands from the repository root in PowerShell 7. Choose one
startup path to avoid port conflicts.

### Full development stack

Run `./scripts/dev.ps1` to create a missing `.env`, start dependencies, run
the migrator and wait for the APIs. **Keep the stack private.** The development
[WebAdmin sign-in bypass](../docs/configuration.md#webadmin-sign-in) can return
the backend master key to anyone who can reach WebAdmin.

In another terminal, run `./scripts/dev.ps1 -Status`. Follow one service with
`./scripts/dev.ps1 -Logs -LogService api` or substitute `admin`. Stop the stack
with `./scripts/dev.ps1 -Down` to preserve volumes. See the
[scripts guide](../scripts/README.md#start-a-local-stack) for more options.

Compose forwards only the settings in the [base file](../docker-compose.yml)
and [development overlay](../docker-compose.dev.yml). Check the [template](../.env.example)
for defaults. Use an override for additional variables such as trusted proxy
settings. For production builds, use the repository root as the
[Docker build context](../README.md#docker-images).

### Direct development with .NET

Use the [.NET 11 SDK](../global.json) and start PostgreSQL and Redis first.
Both [Admin](ConduitLLM.Admin/Program.Configuration.cs) and
[Gateway](ConduitLLM.Gateway/Program.Configuration.cs) load application settings
only from the environment. `dotnet run` does not load the repository `.env`.
Use `__` for nested settings, such as `Logging__LogLevel__Default`.

Open two terminals with the same [settings](../docs/configuration.md#shared-services-and-storage).
Keep credentials out of shell history.

- Set `DATABASE_URL` to the same disposable [PostgreSQL database](../docs/operations/postgresql-connection-configuration.md)
  for both hosts and the migrator.
- Set `REDIS_URL` for both hosts. Gateway requires [Redis](../docs/operations/redis-connection-configuration.md)
  even with one instance and falls back to `CONDUIT_REDIS_CONNECTION_STRING`
  if `REDIS_URL` is missing or blank. Some [Admin features](ConduitLLM.Admin/README.md#troubleshoot-access)
  are limited without Redis.
- Set the same strong `CONDUIT_API_TO_API_BACKEND_AUTH_KEY` on both APIs and
  server-side WebAdmin. Use a separate virtual key for inference.

For disposable development, run these lines in **both** terminals. In-memory
media stays local to each process. For shared media, configure durable storage
and keep [batch files private](../docs/operations/batch-rollout.md#private-storage).

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:CONDUIT_MEDIA_STORAGE_TYPE = 'InMemory'
```

In the first terminal, confirm the database target before running the
[migrator](../docs/operations/deployment/migration-deployment-strategy.md#run-the-migrator).
It applies migrations, seeds data and prepares Wolverine storage. Start Admin
after it succeeds. Disable HTTPS redirection only for local HTTP development.

```powershell
dotnet run --project tools/ConduitLLM.Migrator
if ($LASTEXITCODE -ne 0) { throw 'Migration failed. Check the database before continuing.' }
$env:ASPNETCORE_URLS = 'http://localhost:5002'
$env:CONDUIT_ENABLE_HTTPS_REDIRECTION = 'false'
dotnet run --project Services/ConduitLLM.Admin
```

Once the migration succeeds, start Gateway in the second terminal.

```powershell
$env:ASPNETCORE_URLS = 'http://localhost:5000'
dotnet run --project Services/ConduitLLM.Gateway
```

## Check readiness

Probe each API with `GET /health/live` for liveness and `GET /health/ready`
before sending traffic. Local and private probes are allowed. External probes
need [`X-Conduit-Health-Key`](../docs/monitoring.md#securing-the-health-endpoints)
or receive `404`. Check the client address behind a proxy.

If a replica is live but returns `503` on readiness, keep it out of rotation.
Check the migrator exit code, the target database and
[Wolverine startup](../Shared/ConduitLLM.Messaging.Wolverine/WolverineStartupExtensions.cs).
Check Redis on Gateway too.

With the default `CONDUIT_MIGRATION_MODE=Wait`,
both hosts [recheck the exact schema version](../Shared/ConduitLLM.Configuration/HealthChecks/PendingMigrationsReadinessCheck.cs).
Startup polling continues indefinitely by default. A positive
`CONDUIT_MIGRATION_WAIT_TIMEOUT_SECONDS` stops the host when the wait expires.
[Resolve the mismatch](../docs/operations/deployment/migration-deployment-strategy.md#troubleshooting-and-retries)
before routing traffic. `Skip` bypasses the schema check and `Apply` is invalid.

For [Prometheus scrapes](../docs/monitoring.md#metrics-and-tracing), use
`GET /metrics`. Gateway accepts private or authenticated callers. Admin
requires a private address and a dedicated [scrape key](ConduitLLM.Admin/README.md#troubleshoot-access).

## Client addresses and response headers

Both hosts use the socket peer by default. If all callers appear to come from
the same private proxy, they can share an IP quota and qualify for private
health checks. Before enabling [forwarded headers](../Shared/ConduitLLM.Security/Extensions/ForwardedHeadersExtensions.cs)
on each host, restrict direct access to the proxies.

1. Supply trusted IPs in `CONDUIT_TRUSTED_PROXY_KNOWN_PROXIES` or CIDRs in
   `CONDUIT_TRUSTED_PROXY_KNOWN_NETWORKS`. Use comma-separated lists. The
   middleware clears the framework defaults, so verify the lists contain
   valid entries.
2. Set `CONDUIT_TRUSTED_PROXY_ENABLED=true` and match
   `CONDUIT_TRUSTED_PROXY_FORWARD_LIMIT` to the trusted hops (default one).
   Check that `X-Forwarded-For` and `X-Forwarded-Proto` produce the expected
   client address and scheme.
3. For [Cloudflare](../Shared/ConduitLLM.Security/Options/TrustedProxyOptions.cs),
   `CONDUIT_TRUSTED_PROXY_TRUST_CLOUDFLARE=true` adds the bundled ranges and
   selects `CF-Connecting-IP` unless `CONDUIT_TRUSTED_PROXY_USE_CF_CONNECTING_IP=false`.

### IP filters

Check whether [Admin](ConduitLLM.Admin/README.md#troubleshoot-access) or
[Gateway](ConduitLLM.Gateway/README.md#request-limits) has filtering enabled.
Prefix each [filter setting](../Shared/ConduitLLM.Security/Services/SecurityServiceBase.cs)
with `CONDUIT_ADMIN_` or `CONDUIT_CORE_` (Gateway).

- `IP_FILTER_ALLOW_PRIVATE=true` lets private clients skip the global lists
  and database rules by default.
- For other clients, `IP_FILTER_MODE=permissive` rejects matches in
  `IP_FILTER_BLACKLIST`. The `restrictive` mode also requires a match in
  `IP_FILTER_WHITELIST`. Both lists accept comma-separated IPs or CIDRs.
  Database rules can further restrict access.

### Response headers

[Security headers](../Shared/ConduitLLM.Security/Options/SecurityOptionsExtensions.cs)
default to enabled on both hosts. `CONDUIT_ADMIN_SECURITY_HEADERS_ENABLED`
and `CONDUIT_CORE_SECURITY_HEADERS_ENABLED` control Kestrel's `Server` header
suppression and the [response middleware](../Shared/ConduitLLM.Security/Middleware/SecurityHeadersMiddleware.cs).
The middleware removes `Server` and `X-Powered-By` and adds configured headers,
including HSTS only for HTTPS. Restart after changing the settings and check
responses at both the host and the proxy, which can add its own headers.
