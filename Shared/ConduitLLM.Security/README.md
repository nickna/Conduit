# ConduitLLM.Security

Both APIs use this library for client addresses, health access, response
headers and IP checks. The hosts own credential validation and decide when
to run those checks. See [deployment settings](../../docs/configuration.md#security-settings-in-root-compose)
for Compose defaults and [SecurityOptionsExtensions](Options/SecurityOptionsExtensions.cs)
for the settings each host reads.

## Trace a request

1. Both [Admin](../../Services/ConduitLLM.Admin/Program.cs) and
   [Gateway](../../Services/ConduitLLM.Gateway/Program.Middleware.cs) process
   [trusted proxy headers](Extensions/ForwardedHeadersExtensions.cs) before
   reading the client address. Check the [trusted hops](../../Services/README.md#client-addresses-and-response-headers)
   if unrelated callers share a quota or qualify for private probes.
2. [Health authorization](Middleware/HealthEndpointAuthorizationMiddleware.cs)
   runs before the API credential checks. An [unauthorized external probe](../../docs/monitoring.md#securing-the-health-endpoints)
   returns `404` before the [response header middleware](Middleware/SecurityHeadersMiddleware.cs)
   runs.
3. [SecurityMiddlewareBase](Middleware/SecurityMiddlewareBase.cs) calls the
   host's [ISecurityService](Interfaces/ISecurityService.cs) and writes a
   rejection when the check fails. Trace the host before diagnosing a
   missing attempt or ban.

**[Admin](../../Services/ConduitLLM.Admin/Services/SecurityService.cs)** returns
`401` for a missing or invalid key on protected routes and records the failure
when [tracking is enabled](../../Services/ConduitLLM.Admin/README.md#troubleshoot-access).
The service checks bans after validating the credential. A successful check
leaves earlier attempts in place.

**[Gateway](../../Services/ConduitLLM.Gateway/Services/SecurityService.Core.cs)**
runs authentication and authorization before the IP checks. The service looks
for `FailedAuth` and `AuthSuccess` in `HttpContext.Items` to record or clear
attempts. The [virtual key handler](../../Services/ConduitLLM.Gateway/Authentication/VirtualKeyAuthenticationHandler.cs)
sets neither marker. A `401` alone does not establish that a failure was counted.

## Request limits and ban expiry

[SecurityServiceBase](Services/SecurityServiceBase.cs) scopes general IP
counters and failed attempts by service (`admin-api` or `core-api`) and
client IP. Each control has different expiry rules.

| Control | Behavior |
| --- | --- |
| [IP request limit](Services/FixedWindowCounter.cs) | The first increment starts a fixed window. Counts above the maximum return `429`. Later increments leave the expiry unchanged. |
| [Failed attempts](Services/FailedAuthTracker.cs) | Each recorded failure refreshes the inactivity window. Reaching the threshold replaces the attempts with a ban. |
| Active ban | Later failures update the count and masked credential metadata. The original deadline stays fixed. Clearing attempts preserves an active ban. |

Gateway also checks [discovery limits](../../Services/ConduitLLM.Gateway/Services/SecurityService.RateLimiting.cs)
before the general IP window. Check [Gateway settings](../../Services/ConduitLLM.Gateway/README.md#request-limits)
for defaults and overrides. Diagnose [virtual key and group limits](../../docs/operations/rate-limiting.md#diagnose-a-rejection)
separately.

## Verify distributed tracking

With `CONDUIT_SECURITY_USE_DISTRIBUTED_TRACKING=true` (the default) and a
registered `IConnectionMultiplexer`, replicas share counters through Redis.
The failed-auth Lua script updates paired `attempts` and `ban` hashes in one
Redis slot using the `security:failed_auth:v2:{service:ip}:` prefix. Redis
time determines the deadline. Keep raw credentials out of state and logs.

- Without the multiplexer or with distributed tracking disabled, counters
  are local to each instance. Gateway still [requires Redis](../../docs/configuration.md#shared-services-and-storage).
- During a Redis outage, counter increments and ban lookups can fail open.
  Credential checks still apply. Disabling failed-auth protection skips
  both the tracker and legacy ban checks.
- During a rolling upgrade, live legacy `ban:{ip}` entries remain effective
  until their recorded deadline. The first new ban is mirrored for older
  readers. Partial legacy attempt counts do not carry over. Drain older
  writers to finish the transition to atomic updates.

Run the [security tests](../../Tests/ConduitLLM.Tests/Security/) from the
repository root. Point `TEST_REDIS_CONNECTION` at a disposable Redis server
to exercise [concurrent updates](../../Tests/ConduitLLM.Tests/Security/FailedAuthTrackerTests.cs)
and [cross-instance behavior](../../Tests/ConduitLLM.Tests/Security/FailedAuthServiceTests.cs).
The [test fixture](../../Tests/ConduitLLM.Tests/Core/Services/RedisTestServer.cs)
skips Redis cases when no connection is configured and local Redis is absent.
An unreachable configured server fails those tests.

```powershell
dotnet test Tests/ConduitLLM.Tests --filter 'FullyQualifiedName~ConduitLLM.Tests.Security.'
```
