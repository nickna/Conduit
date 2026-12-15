# .NET 11 managed-service qualification

Use this procedure to qualify managed Gateway, Admin and WebAdmin images on
each target platform. NativeAOT has a separate [canary procedure](native-aot-canary.md).

## Qualifying an EF Core 11 build

Start with the [per-target decision and image receipts](../../evidence/dotnet11-qualification/managed-release.md).
The [database compatibility review](dotnet11-database-compatibility.md) covers
PostgreSQL 16 and 17. [ADR 0010](../decisions/0010-gateway-pricing-ownership.md)
explains why callers must retain their own pricing graphs.

1. Record the full candidate SHA. Dispatch CI with `qualify_managed=true` and
   verify the checkout SHA on both native Ubuntu 24.04 runners. Keep the normal
   CI and Native AOT checks. The [packaged rehearsal](../../scripts/ci/managed-qualification/README.md)
   tests each runner's scanned images on both PostgreSQL majors and archives
   the fallback images. Choose a rollback set compatible with the target
   schema. Preserve the frontend digest in both sets.
2. Follow the [standard streaming procedure](dotnet11-streaming-qualification.md).
   Compare the same workloads on each architecture. Keep the original failures,
   warmups, raw samples, invalid counters and unresolved accounting evidence.
3. Apply the [agreed limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929)
   independently on x64 and ARM64. Relative to the corrected .NET 10 baseline,
   require at least 95% throughput, at most 105% CPU and allocated bytes per
   validated request, and at most 110% sampled peak memory. For completion
   p50, p95 and p99 allow the larger of 5% or 2 ms above baseline. For readiness
   allow the larger of 10% or 50 ms. Report first content separately. Require
   adequate samples and valid controls before interpreting a difference.
   Separate processor models when the direction changes within an architecture.
   Use the [processor check](../../scripts/qualification/README.md#reproducing-a-processor-specific-result)
   to reproduce Neoverse-V3 results. Keep every attempt and require the
   same limits on each model.
   A failed control leaves the comparison undecided. A repeatable miss needs a
   fix and retest or a named, explicit exception for that workload and target.
4. Record the decision for each target. Keep staging and production observations
   separate from lab results. Recheck material changes and bind the real release
   to the exact protected master revision and registry digests. Copy approved
   archives, hashes and policy receipts to durable storage before CI artifacts expire.

## Metrics on .NET 11

Exercise both APIs before and after the first `/metrics` scrape. The
[prometheus-net 8.2.1 adapter](https://github.com/prometheus-net/prometheus-net/blob/v8.2.1/Prometheus/EventCounterAdapter.cs)
selects sources by prefix. On .NET 11 that also matches the
[async trace provider](https://github.com/dotnet/runtime/blob/v11.0.0/src/libraries/System.Private.CoreLib/src/System/Runtime/CompilerServices/AsyncProfilerEventSource.cs).
Subscribing even with zero keywords can turn on async profiling. This source
publishes tracing events and supplies no EventCounters. The
[shared endpoint](../../Shared/ConduitLLM.Core/Extensions/PrometheusMetricsEndpointExtensions.cs)
excludes that exact name from this adapter. Runtime and networking counters,
Meter instruments and explicit tracing sessions remain available.

Verify this with the packaged worker probe in an isolated environment.
Check real scrape traffic, external profilers and tracing agents separately
in staging. Record when the first scrape occurs relative to client warmup.
See the [local measurements](../../evidence/dotnet11-qualification/dotnet11-scrape-local.md)
and the [earlier assessment](../../evidence/dotnet11-qualification/managed-release-3db56e803.md).

## Staging checks for the managed candidate

Use the [target decisions and measured ranges](../../evidence/dotnet11-qualification/managed-release.md#decision-by-target)
with the [full workload results](../../evidence/dotnet11-qualification/dotnet11-isolated-matrix.md).
Record a row for each deployed architecture, CPU model, request shape and
measurement window. Include control and candidate digests, service quotas,
request count, concurrency, provider pacing, network conditions, warmups,
the two control directions, candidate comparisons, applicable limit and outcome.

1. Test fresh replicas and sustained load separately. Include Responses JSON,
   streaming tools, short and long streams, constrained readers and the site's
   actual chat, audio and pricing mix. Repeat the [two-client slow case](../../evidence/dotnet11-qualification/slow-pair.md)
   on fresh processes and after mixed traffic. Keep both separate from the
   eight-client and large transfer tests. Measure readiness and headroom at the
   expected peak load. Include long-lived replicas after hundreds of requests.
   Time the first Admin launch on a fresh host and subsequent restarts.
   Check four-client 1 MiB and 8 MiB audio uploads. On ARM64 keep
   Neoverse-N2 and V3 results separate, including the fast 64 KiB transfer.
   The [local measurements](../../evidence/dotnet11-qualification/dotnet11-tiered-pgo-local.md)
   show why the earlier .NET 11 throughput after warmup cannot be assumed.
   Report first content separately from completion. Treat
   p95 below 100 and p99 below 1,000 measured requests per run as diagnostic.
2. Apply the original limits. Repeat inconclusive comparisons with adequate
   controls before promotion. Run the [archive verifier](../../scripts/ci/managed-qualification/README.md)
   with `--check-tiering disabled --check-admin-tiering disabled --require-scrape --batch-schema`
   for the current rehearsal. Keep tiered compilation on and dynamic PGO off
   in both managed Release APIs. The [earlier Admin build](../../evidence/dotnet11-qualification/dotnet11-integrated-admin.md)
   exceeded the ARM64 memory limit with dynamic PGO enabled.
   Even with that setting off, [short Admin studies](../../evidence/dotnet11-qualification/dotnet11-pooled-admin.md)
   straddled the limit. Check memory over multiple balanced launch cycles
   and inspect individual peaks before setting replica limits.
   Inspect deployment overrides, including `DOTNET_` and
   `COMPlus_` runtime settings. Requalify any difference. Record any future
   exception with the owner, build, target, workload, metric and exact limit.
3. Verify browser sign-in with the actual identity provider and check both
   Admin reads, preflight, expiry and replay rejection. Investigate any failed
   page load. Check queue drains, known charges and carried holds independently.
   Record the staging outcome and owner decision before switching production
   traffic. Follow the [stop and rollback rules](#when-to-stop-or-roll-back).

## Recommended reference deployment

Record the host, container and CPU features observed on each target.

| Layer | Recommendation | Qualification boundary |
| --- | --- | --- |
| Linux host | Maintained Ubuntu Server 24.04 LTS, native x64 or ARM64 | Use the maintained GA/cloud kernel appropriate for the hardware. GA generic is the 6.8 family; record the actual kernel, including HWE/cloud variants. |
| Application userspace | Existing pinned Resolute/Ubuntu 26.04 ASP.NET container family | Container glibc/userspace and the host kernel are separate inputs. Retain both identities. |
| x64 CPU | Require x86-64-v2; prefer v3-capable server CPUs | .NET 11 raises the minimum to v2. Linux ReadyToRun targets v3; supported older CPUs may do extra startup JIT work. Record VM-exposed features. |
| ARM64 CPU | Native ARMv8.0-A or later; prefer an LSE-capable server | Linux's minimum is unchanged, while the new ReadyToRun target includes LSE. Emulated measurements cannot qualify native performance. |
| PostgreSQL | Keep the existing supported major during rollout | Check [database compatibility](dotnet11-database-compatibility.md) and patch levels on each target. |

See the [.NET CPU requirements](https://learn.microsoft.com/en-us/dotnet/core/compatibility/jit/11/minimum-hardware-requirements)
when choosing a host.

## Managed rollout and rollback procedure

Use the [candidate and fallback receipts](../../evidence/dotnet11-qualification/managed-release.md)
together with the separately tested SQL/RDB restore and live spend drain controls.
The packaged rehearsal covers isolated workloads. Verify backup recovery and
draining with the actual deployment inventory before a separately authorized swap.

**Choose the fallback before migrating.** The [schema probe](../../Shared/ConduitLLM.Configuration/Data/SchemaVersionProbe.cs)
compares the database's last migration with the one each API expects.
Test the fallback against the migrated schema. Keep the upgraded schema and
never edit migration history to force readiness.

Before crossing that boundary, stop admissions and drain the old services.
Allow for downtime if they cannot serve the new schema. Keep inference batch
admission off during the swap. The lab fixture has no batch jobs. For an
existing batch deployment follow the [batch drain and recovery procedure](batch-rollout.md#drain-and-recover)
and verify the retained worker, storage, credentials, jobs and billing holds
against the fallback. Stop if the fallback cannot recover them.

1. Retain a coherent immutable rollback set for all three services, archive hashes,
   OCI manifests/configs, source identities and successful policy receipts. Keep
   its runtime images available throughout the rollback window. Do not select a
   mutable tag. Reconstructed local baseline images do not identify the currently
   deployed production set.
2. Take verified database and Redis backups and retain the Data Protection keyring,
   application name/master key, provider-protection credentials, queue schemas
   and configuration. Retain the WebAdmin public origin and verifier identity.
   Do not combine database-major, messaging-format or keyring changes with this
   swap.
3. Use the selected Admin image's standalone migrator, then run normal hosts with
   `CONDUIT_MIGRATION_MODE=Wait`. Check schema readiness and migration history.
   Never apply downgrade migrations during rollback.
4. Stop admission to the selected instance set and drain while consumers remain
   alive. Require expected RequestLog counts, exact request-cost/ledger/spend/
   balance conservation and empty known active/scheduled/outgoing/dead-letter
   spend queues. HTTP EOF, zero Redis pending spend and process exit 0 are
   insufficient. Retain durable task/lease and queue state before stopping hosts.
   Record legitimate indeterminate usage holds and preserve their evidence;
   never force them to zero to satisfy a drain check.
5. Stop WebAdmin and managed hosts within their configured timeouts. Record actual
   exit codes, timestamps, finalizers, restart counts and OOM state. Enforce the
   declared WebAdmin SIGTERM 143 and managed-service SIGTERM 0 behavior; unexpected
   crashes or forced termination fail the rehearsal.
6. Switch the coherent three-image set while preserving shared state. Check
   migrations/readiness, authentication/authorization, protected provider and
   ephemeral credentials, BFF one-use/replay behavior, cache invalidation/restart,
   durable message delivery, streaming wire contracts and exact financial results.
7. If a gate fails, restore the retained and tested fallback set and repeat the same
   readiness, state, wire and financial checks. Preserve schema, queue payloads,
   idempotency keys and unresolved holds. Do not reprice or fabricate missing
   usage while swapping runtimes.
8. Retain staging observations separately from production observations. Any later
   production promotion uses the existing exact-master release workflow and
   records its own observation interval, actual traffic, deployment digests,
   rollback trigger and outcome.

## When to stop or roll back

Stop admission on lost or duplicated charges, changed hold evidence, wrong
prices, stale authorization, failed credential decryption, message loss,
unexpected migration changes or broken streaming. Preserve the affected IDs,
ledger, queue and key material before recovery. Investigate unexpected worker
exits even if readiness recovers. Correlate the host exception and shutdown
logs with supervisor exit status, restart count and Prometheus
`process_start_time_seconds`. Stop further rollout on unstable controls or
insufficient evidence. Roll back on a verified limit breach, repeated restart, loss of
readiness or any unresolved correctness failure. If shared state is unsafe,
keep traffic stopped while reconciling it. An image swap cannot undo a debit.

## Release gates

Check each release candidate before promotion.

- Complete exact-candidate required CI with its discovery, coverage, fault,
  PostgreSQL, CodeQL, dependency and image-policy evidence.
- Complete native ARM64 correctness and matched measurements, retaining actual
  CPU/kernel/glibc/quota and image/runtime identities. No emulated result closes
  this requirement.
- Review the expanded repeated-run performance results, diagnose budget breaches,
  and establish valid allocation acceptance or an explicitly accepted tradeoff.
- Verify the final images, including WebAdmin dependencies, against release policy.
- Confirm the deployment inventory and record approval for production promotion.
