# Qualify and deploy managed .NET 11 services

Use this guide for the managed Gateway, Admin and WebAdmin image set.
For a deployment, start with the [rollout checklist](#managed-rollout-and-rollback-procedure).
For a performance comparison, use the [measurement procedure](dotnet11-streaming-qualification.md).
NativeAOT has a separate [canary procedure](native-aot-canary.md).

## Qualifying an EF Core 11 build

1. Record the full candidate SHA. Dispatch [CI](../../.github/workflows/ci.yml)
   with `qualify_managed=true` and verify the checkout on both native runners.
   The [packaged rehearsal](../../scripts/ci/managed-qualification/README.md)
   exercises the upgrade and reverse swap against [PostgreSQL 16 and 17](dotnet11-database-compatibility.md).
   This adds checks to ordinary CI. It does not publish images.
2. Retain `managed-rollback-*`, `packaged-application-evidence-*` and
   `packaged-image-archives-*` together. Run the [receipt verifier](../../scripts/ci/managed-qualification/README.md)
   with `--check-tiering disabled --check-admin-tiering disabled --require-scrape --batch-schema`.
   Check archive hashes, policy results, both database reports and cleanup.
   The rehearsal fallback tests schema compatibility. It predates some
   [alias handling changes](deployment/migration-deployment-strategy.md#mapping-alias-upgrade).
3. Compare workloads on each target using the corrected .NET 10 control.
   Apply the [agreed limits](https://github.com/nickna/Conduit/issues/1766#issuecomment-7433863929)
   independently on x64 and ARM64. Keep different CPU models separate when
   they disagree. Use the [processor check](../../scripts/qualification/README.md#reproducing-a-processor-specific-result)
   for Neoverse-V3.

| Metric | Limit relative to the control |
| --- | --- |
| Validated throughput | At least 95% |
| CPU and allocated bytes per validated request | Each at most 105% |
| Sampled peak memory | At most 110% |
| Completion p50, p95 and p99 | Increase of at most the larger of 5% or 2 ms |
| Readiness | Increase of at most the larger of 10% or 50 ms |

Report first content separately. Insufficient samples or failed controls
leave a comparison undecided. Preserve all attempts, including invalid
counters, failures and outstanding holds. A repeatable miss needs a fix and
retest or an explicit exception naming the owner, build, target, workload,
metric and limit. Record the decision per target. [Previous measurements](../../evidence/dotnet11-qualification/managed-release.md#decision-by-target)
apply only to the builds and workloads they covered.

## Metrics on .NET 11

Exercise both APIs before and after the first `/metrics` scrape. Record when
it occurs relative to warmup. The [shared adapter](../../Shared/ConduitLLM.Core/Extensions/PrometheusMetricsEndpointExtensions.cs)
excludes `System.Runtime.CompilerServices.AsyncProfilerEventSource` from
the EventCounter subscription. Subscribing to that source can enable
async profiling even with zero keywords. It supplies no EventCounters.

Check the [packaged worker probe](../../scripts/ci/managed-qualification/hosts.mjs)
in isolation, then check the deployment's actual scrapers, profilers and
tracing agents separately. See the [scrape measurements](../../evidence/dotnet11-qualification/dotnet11-scrape-local.md).

## Staging checks for the managed candidate

For each measurement window record the architecture, CPU model, control and
candidate digests, quotas, workload, warmups, request count, concurrency,
provider pacing and network conditions. Keep both control directions,
candidate comparisons, limits and outcomes. Compare against the
[workload matrix](../../evidence/dotnet11-qualification/dotnet11-isolated-matrix.md).

- **Load and headroom.** Test fresh and long-lived replicas at expected peak
  load. Include Responses JSON, streaming tools, short and long streams and
  the site's chat, audio and pricing mix. Run the [two slow readers](../../evidence/dotnet11-qualification/slow-pair.md)
  both fresh and after mixed traffic. Keep eight-reader and large transfer
  results separate. Check four-client 1 MiB and 8 MiB audio uploads. On
  ARM64 separate Neoverse-N2 and V3, including the fast 64 KiB transfer.
  Treat p95 below 100 requests and p99 below 1,000 per run as diagnostic.
- **Startup and memory.** Time cold Admin launch and restarts. Inspect
  individual peaks over balanced launches. Verify tiered compilation is on
  and dynamic PGO is off for managed Release [Gateway](../../Services/ConduitLLM.Gateway/ConduitLLM.Gateway.csproj)
  and [Admin](../../Services/ConduitLLM.Admin/ConduitLLM.Admin.csproj).
  Inspect `DOTNET_` and `COMPlus_` overrides. Requalify any difference.
- **Browser and billing.** Sign in through the actual identity provider.
  Check both Admin reads, preflight, credential expiry and replay rejection.
  Investigate failed loads. Verify queue drains, known charges and carried
  holds independently. Record the staging outcome and owner decision.

## Recommended reference deployment

Use native x64 and ARM64 hosts for measurements. Record the actual CPU
features visible to the VM, host OS, kernel, glibc, container image, quotas
and runtime. The comparison jobs use Ubuntu 24.04 runners. The managed
[Gateway](../../Services/ConduitLLM.Gateway/Dockerfile) and [Admin](../../Services/ConduitLLM.Admin/Dockerfile)
images pin the Resolute ASP.NET userspace. Keep the database major stable.

Check the [.NET CPU requirements](https://learn.microsoft.com/en-us/dotnet/core/compatibility/jit/11/minimum-hardware-requirements)
when choosing a host. Use at least x86-64-v2 or ARMv8.0-A. Prefer v3-capable
x64 and LSE-capable ARM64 servers for the Linux ReadyToRun targets. Measure
startup on the deployment hardware.

## Release gates

Before authorizing a tag, verify [required CI](ci-validation.md) for the
exact master push, including discovery, coverage, fault, PostgreSQL, CodeQL,
dependency and image-policy checks. Retain native ARM64 correctness evidence,
matched measurements and the decision on each budget. Confirm the deployment
inventory and a tested recovery set. The [tag workflow](../Versioning.md#prepare-a-release)
validates the actual release candidates, including WebAdmin dependencies.

## Managed rollout and rollback procedure

**Complete steps 1–4 before pushing any release tag, including a beta.**
The production job can migrate the shared database before new hosts start.
[Readiness](../../Shared/ConduitLLM.Configuration/Data/SchemaVersionProbe.cs)
requires the exact migration expected by each API. Plan for downtime.

1. **Qualify a fallback.** Test all three recovery images against a restored,
   upgraded database. Retain their immutable digests, manifests, configs,
   source identities, archive hashes and policy receipts through the rollback
   window. Verify SQL and Redis backup restoration and spend draining with
   the actual deployment inventory. Keep keyrings and message formats stable.
2. **Stop admissions.** Pause writes and keep consumers alive during drain.
   Follow [batch drain and recovery](batch-rollout.md#drain-and-recover)
   for existing inference jobs. The packaged rehearsal uses empty batch
   tables. Verify that fallback workers, storage and credentials can recover
   the real jobs and billing holds. Keep batch admission off through cutover.
3. **Reconcile spend.** Verify expected request log counts and exact agreement
   across request costs, ledger entries, spend and balances. Check active,
   scheduled, outgoing and dead-letter spend queues. HTTP completion, zero
   Redis pending spend or a clean exit alone cannot prove a drain. Preserve
   [unresolved holds](indeterminate-streaming-usage.md), task leases and
   queue evidence. Never clear an outstanding hold to pass a drain check.
4. **Stop and preserve state.** Check shutdown deadlines, timestamps, exit
   codes, finalizers, restarts and OOM state. The packaged rehearsal expects
   SIGTERM exits of 143 for WebAdmin and 0 for the APIs. Investigate crashes
   and forced stops. Take verified database and Redis backups. Preserve Data
   Protection keys and application name, master and provider credentials,
   queue schemas, configuration, WebAdmin origin and verifier identity.
5. **Release and verify.** Follow the [migration sequence](deployment/migration-deployment-strategy.md#release-sequence).
   Deploy the three verified digests together. Use `CONDUIT_MIGRATION_MODE=Wait`
   and check migration history, readiness, sign-in, authorization, provider
   and short-lived credentials, replay rejection, cache invalidation after
   restart, message delivery, streams and exact financial results.
6. **Resume or recover.** Resume traffic only after checks pass. On rollback,
   keep admission closed, drain any new work and restore the tested image
   set together. Repeat step 5's checks on the upgraded database. Preserve
   queue payloads, idempotency keys and unresolved holds. Never downgrade
   the schema, edit migration history, reprice charges or fabricate usage.
   Record production digests, traffic, observation times, trigger and outcome
   separately from staging.

## When to stop or roll back

Stop admission on lost or duplicated charges, changed hold evidence, wrong
prices, stale authorization, failed credential decryption, message loss,
unexpected migration changes or broken streams. Preserve affected IDs and
state. Keep traffic stopped while reconciling unsafe shared state. An image
swap cannot undo a debit.

Pause rollout on insufficient evidence or unstable controls. Correlate worker
failures with supervisor exit codes, restart counts and Prometheus
`process_start_time_seconds` even if readiness recovers. Roll back on a
verified limit breach, repeated restarts, loss of readiness or unresolved
correctness failures.
