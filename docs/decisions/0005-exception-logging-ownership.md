# ADR 0005. Log exceptions where the outcome is decided

Accepted on 2026-08-05 · [#1307](https://github.com/nickna/Conduit/issues/1307)

## Decision

Log an exception once, in the layer that decides what happens next.
If a repository logs a missing model as an error and rethrows, HTTP
middleware logs the same failure again as a 404 warning. The duplicate
entry can page an operator for a client mistake.

| Failure context | Who decides the outcome |
| --- | --- |
| HTTP response | [Exception middleware](../../Shared/ConduitLLM.Core/Middleware/ExceptionHandlingMiddlewareBase.cs) maps the exception to a status and log level before writing the response. |
| Message delivery | The [Wolverine endpoint policy](../../Shared/ConduitLLM.Messaging.Wolverine/WolverineEndpointPolicy.cs) determines retries and when to move a message to the error queue. |
| Hosted work | The worker loop decides whether to continue, back off or stop. |
| Startup | The host decides whether it can run with the available dependencies. |

## When to catch

Catch an exception to translate it, decide on a retry, compensate for a
failure, change durable state or return a documented fallback. If the
failure propagates, let the layer that handles it log the exception.
If recovery succeeds, choose a level that reflects the recovery. Keep
failures that affect access, billing or persistence visible.

Use structured scopes or activity tags for safe operation identifiers.
Changing the level of a log immediately before an unchanged rethrow still
duplicates the exception. Metrics and cleanup alone do not transfer ownership.

For example, [HTTP metrics middleware](../../Shared/ConduitLLM.Core/Middleware/HttpMetricsMiddlewareBase.cs)
records an exception, rethrows it and cleans up in `finally`. The
[regression tests](../../Tests/ConduitLLM.Tests/Core/Middleware/HttpMetricsMiddlewareBaseTests.cs)
check that Admin and Gateway each log one warning for invalid arguments
(400) or missing models (404), and one error for an unexpected failure (500).

## Enforcement

Run the [CI guard](../../scripts/test/verify-exception-logging.ps1) from the
repository root.

```powershell
./scripts/test/verify-exception-logging.ps1
```

The guard parses tracked C# files. It rejects a catch with exactly two
statements when a logging method on its list is followed by a bare `throw;`.
Exception types and filters do not affect the check. Review other logging
methods and longer catch blocks for the same duplicate logging.
