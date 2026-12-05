# Managed image rehearsal

Run the CI workflow on a specific review branch with `qualify_managed=true`.
Record the run SHA. The normal build, scan, browser and contract checks still
apply. The extra steps use the same native x64 and ARM64 jobs and their local
images. They do not publish a registry image or deploy a service.

The [preparation script](prepare.sh) builds the corrected .NET 10 Admin and
Gateway from `911d7b6b` using the historical pinned SDK and runtime. It scans
the exact archives through the job's loopback registry and applies the normal
image policy. Both sets use the same patched WebAdmin. Restart it on the same
origin at each swap. This avoids reintroducing older frontend dependencies.

On each PostgreSQL major the [runner](rollback.mjs) creates a private fixture
with fresh Redis and PostgreSQL storage and a synthetic provider. It runs the
standalone migrator and starts the services in Wait mode on each leg. The
sequence is .NET 10, .NET 11, then the original .NET 10 images. Never run the
publisher against a real database. It creates a billable test event.

Three independent groups make accounting errors visible.

* Twelve normal requests must settle exactly 0.00480000. The test checks each
  request cost and usage, ledger, balance, cache invalidation, encrypted provider
  credentials and ephemeral credentials. Only WebAdmin receives the browser's
  offline signed session. Require the restored row to render and both Admin
  reads to succeed on all three navigations. Intercept only WebAdmin requests
  in Chromium so the Admin preflight goes over the network. Require its
  successful response. The report keeps selected paths, statuses and browser
  network errors without headers, bodies or query strings.
* Cancelling an enhanced stream after usage must settle the known 0.00040000
  and preserve an unresolved hold. Compare its original bytes, owner and amount
  across restarts. This group deliberately remains unresolved.
* With both services stopped, the outgoing runtime publishes a real debit and a
  missing-key control. Both messages must be queued before the next boot.
  The same logical debit crosses the reverse swap in a new envelope. Its original
  billing hour, one ledger row and 0.00000100 spend must survive replay.
  Require the separate batch flush request to complete successfully. After
  stopping both APIs verify that all three groups have drained pending and
  processing spend. Keep the cancelled group's unresolved reservation intact.

The debit mode refuses connections outside the named fixture database, host
and user. The preparation step verifies rejection with a different database name.
Keep the entire rehearsal isolated even with this check.

After rollback the [host checks](hosts.mjs) mount a test-only hosting startup
assembly into each candidate image. Invalid environment options must stop startup
despite valid JSON and CLI values. With valid environment options, verify actual
settings, trigger one background worker failure, require one supervisor restart,
observe the new Prometheus process start time and verify graceful SIGTERM.
A nonzero injected exit does not excuse a crash during ordinary service.

Keep the `managed-rollback-*`, `packaged-application-evidence-*` and
`packaged-image-archives-*` artifacts together. Verify checksums before reuse.
Require both database reports, cleanup, scans and the enclosing jobs to pass.
Archive retention is limited. Retain approved release and fallback images
separately for deployment. Follow the [managed runbook](../../../docs/operations/dotnet11-managed-qualification.md)
for performance decisions and production authorization.
