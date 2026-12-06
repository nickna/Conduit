# .NET 11 managed-service qualification

Phase 2 is tracked in [#1766](https://github.com/nickna/Conduit/issues/1766), under
the [.NET 11 epic](https://github.com/nickna/Conduit/issues/1763). This document
records qualification and a rehearsed rollback procedure. It does not authorize
production promotion. Native AOT retains its separate capability matrix and
[canary procedure](native-aot-canary.md).

## Qualifying an EF Core 11 build

Start with the [per-target decision and image receipts](../../evidence/dotnet11-qualification/managed-release.md).
The [database compatibility review](dotnet11-database-compatibility.md) covers
PostgreSQL 16 and 17. [ADR 0010](../decisions/0010-gateway-pricing-ownership.md)
retains caller-owned pricing graphs. The historical comparisons below used EF
Core 10 and remain useful for reproducing earlier findings.

1. Record the full candidate SHA. Dispatch CI with `qualify_managed=true` and
   verify the checkout SHA on both native Ubuntu 24.04 runners. Keep the normal
   CI and Native AOT checks. The [packaged rehearsal](../../scripts/ci/managed-qualification/README.md)
   tests each runner's scanned images on both PostgreSQL majors and archives
   the fallback images. Use the pinned batch-compatible .NET 11 APIs for
   rollback after the four batch migrations. Preserve the exact frontend
   digest in both sets. Keep corrected .NET 10 as the performance reference.
2. Follow the [standard streaming procedure](dotnet11-streaming-qualification.md).
   Check the [stream controls](../../evidence/dotnet11-qualification/dotnet11-isolated-streaming.md),
   [mixed workloads](../../evidence/dotnet11-qualification/dotnet11-isolated-mixed.md),
   [V3 comparisons](../../evidence/dotnet11-qualification/dotnet11-isolated-mixed-v3.md),
   [audio](../../evidence/dotnet11-qualification/dotnet11-isolated-audio.md)
   and [Admin](../../evidence/dotnet11-qualification/dotnet11-isolated-admin.md).
   Keep the earlier [Responses and tools](../../evidence/dotnet11-qualification/dotnet11-pooled-core.md)
   and [short workloads](../../evidence/dotnet11-qualification/dotnet11-pooled-short.md)
   tied to their own source revision.
   Evaluate the [pre-batch build](../../evidence/dotnet11-qualification/managed-release-8bb7f0552.md)
   separately. Keep the original failures, warmups, raw samples, invalid
   allocation counters and unresolved accounting evidence.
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

## Historical candidate and evidence boundaries

The sections below through the profiling handoff describe earlier builds.
For the current lab decision use the [managed assessment](../../evidence/dotnet11-qualification/managed-release.md).
For the batch schema skip to the [rollout and rollback procedure](#managed-rollout-and-rollback-procedure).

[PR #1771](https://github.com/nickna/Conduit/pull/1771) merged as
`66c5c3dad682d40d13ed7391b327ea2397553d58`. Its reviewed head was
`e04e87b073fac689e803b794c5957f02be84c1a0`. Local packaged rehearsals use the
reviewed head's actual binaries and image identities; they are not relabelled as
merge-commit release images. A production release must retain its own exact
master SHA, successful CI, registry digests and attestations through the existing
[release process](ci-validation.md).

The controls are unchanged legacy source
`f68cb5fae1130bbe1ef4fc30aca7a3266094dbaa` and a separate Responses-fixed .NET 10
control, `911d7b6bbe54b4a6b77058b75ee2a86bc2d59097`. Rebuilds use SDK 10.0.404 and
runtime 10.0.15. They are separate from the original frozen phase-0 builds.
The candidate uses SDK 11.0.100/runtime 11.0.0, retaining EF Core 10 and Npgsql 10.
This comparison includes the migration's necessary source/compiler/framework
changes; a difference cannot automatically be attributed to the CLR alone.

The exact merged candidate's
[required CI run](https://github.com/nickna/Conduit/actions/runs/43768423253)
passed all 21 expanded jobs. The
[authenticated evidence intake](../../evidence/dotnet11-qualification/dotnet11-phase2-master-ci.json) verifies selected
artifact ZIP digests and individual TRX outcomes: main 6,337 passed with three
existing skips, serialization 290, fault injection 105, billing invariants 123
with one existing diagnostic skip, and native ARM64 duration/serialization/OpenAPI
39/290/109. All six component coverage ratchets passed; this is not a whole-repo
coverage claim. PostgreSQL 16/17 locks, migration, official SDK/contracts,
SignalR, durable transport/media/S3, CodeQL, dependency policy and both native
architecture packaged business-flow jobs also passed. These correctness results
are distinct from native performance measurements and the separate Native AOT
pipeline. Changes to the qualification tooling and WebAdmin image receive their
own PR CI and source/image identities.
The merged candidate's
[separate Native AOT pipeline](https://github.com/nickna/Conduit/actions/runs/43768423144)
also passed all three declared linux-x64 publication/image jobs. This preserves
its existing feature matrix; it does not qualify native ARM64 AOT or production
promotion.
The phase-2 PR at `33637e19e1424032313f5d243b0bc972c7488d16` also passed its
[complete ordinary CI](https://github.com/nickna/Conduit/actions/runs/43774398777).
The [hosted image index](../../evidence/dotnet11-qualification/dotnet11-phase2-hosted-images.json) independently binds
all six native-CI images to archive/config/registry/raw-scan and native boot
evidence. Each platform passed 26 business/browser checks; all six scans reported
zero HIGH/CRITICAL findings and zero exceptions under the unchanged policy.
These ordinary CI identities remain distinct from production release images.
The latest harness head `6e5bfc5343f2780ee52216945c208850da662c4b` passed
[all 21 ordinary CI jobs](https://github.com/nickna/Conduit/actions/runs/43779951958)
as well. Its [separate six-image index](../../evidence/dotnet11-qualification/dotnet11-phase2-hosted-images-v2.json)
independently verifies both artifact ZIPs, all six image TAR hashes, genuine scan
and configuration identities, native 26-check business flows and cleanup. These
new API image bytes are not relabelled as the older `33637e19` archives.

## Recommended reference deployment

The actual production host and database inventory remains unconfirmed. These are
reference recommendations, not observations of a deployed environment.

| Layer | Recommendation | Qualification boundary |
| --- | --- | --- |
| Linux host | Maintained Ubuntu Server 24.04 LTS, native x64 or ARM64 | Use the maintained GA/cloud kernel appropriate for the hardware. GA generic is the 6.8 family; record the actual kernel, including HWE/cloud variants. |
| Application userspace | Existing pinned Resolute/Ubuntu 26.04 ASP.NET container family | Container glibc/userspace and the host kernel are separate inputs. Retain both identities. |
| x64 CPU | Require x86-64-v2; prefer v3-capable server CPUs | .NET 11 raises the minimum to v2. Linux ReadyToRun targets v3; supported older CPUs may do extra startup JIT work. Record VM-exposed features. |
| ARM64 CPU | Native ARMv8.0-A or later; prefer an LSE-capable server | Linux's minimum is unchanged, while the new ReadyToRun target includes LSE. Emulated measurements cannot qualify native performance. |
| Existing PostgreSQL | Keep its supported major; use the current minor patch | Qualify 16.16 for PostgreSQL 16. Avoid coupling a major database upgrade to this runtime rollout. |
| New PostgreSQL | 17.12, with PostgreSQL 16.16 compatibility coverage | These are the repository's exercised majors. PostgreSQL 17 support ends November 8, 2029. Newer majors need their own qualification. |

Recommendation checked November 15, 2026 against the primary
[.NET supported OS](https://github.com/dotnet/core/blob/main/release-notes/11.0/supported-os.md),
[CPU requirements](https://learn.microsoft.com/en-us/dotnet/core/compatibility/jit/11/minimum-hardware-requirements),
[official image families](https://github.com/dotnet/dotnet-docker/blob/main/README.aspnet.md),
[Ubuntu kernel lifecycle](https://ubuntu.com/kernel/lifecycle),
[Ubuntu release lifecycle](https://ubuntu.com/about/release-cycle) and
[PostgreSQL support policy](https://www.postgresql.org/support/versioning/).
Keep these pins under normal security maintenance after qualification.

## Completed bounded rehearsals

The local Linux amd64 results and their limits are recorded in the
[phase-2 issue](https://github.com/nickna/Conduit/issues/1766#issuecomment-6902384561).
The [packaged evidence index](../../evidence/dotnet11-qualification/dotnet11-phase2-packaged-evidence.json) retains
source/image/archive/report identities, the final financial and browser checks,
actual scan counts and cleanup limits. Its logical bundle paths identify locally
retained evidence, not public download URLs or production deployment digests.
They do not establish native ARM64 acceptance or production capacity.

| Rehearsal | Result and limits |
| --- | --- |
| Complete Gateway workload-method smoke | 23 cases × three sources × three repetitions, one request each: 207 observations. Only the three historical Responses JSON failures remained. All nine financial drains passed before shutdown. This is functional evidence, not a p99 estimate. |
| Exact financial conservation | Fixed .NET 10 and candidate each recorded `0.02311500` in request costs, ledger debit and lifetime spend. Candidate's three after-usage indeterminate holds retained `0.12414000`; fully reconciled is intentionally false. Legacy retained its known missing `0.00022500` charge and remains unqualified. |
| Durable spend recovery | A restored copy of an earlier failed smoke had two actual queued audio spends. Both settled once across 11→10→11, adding exactly `0.00250000`. Original failed SQL/RDB evidence and unrelated historical holds were preserved. |
| API image rollback | PostgreSQL 17.12 legacy→candidate→legacy and PostgreSQL 16.16 fixed-control→candidate→fixed-control passed. Each retained 12 request logs, `0.00480000` exact spend, no duplicate debits, unchanged migrations, protected credentials, cache restart/invalidation and queued message compatibility. |
| Complete three-service rollback | Admin/Gateway/WebAdmin 10→11→10 passed 62 checks: 33 API/shutdown and 29 WebAdmin checks, with 12 financial requests. Actual headless Edge exercised the browser/BFF and one-use credentials across swaps. |
| WebAdmin image maintenance | Pinning Node 22.23.5 and removing the unused global npm/npx bundle only from the production stage passed another complete 62-check rollback. All 2,144 `/app` entries retained identical hashes/links/modes/owners versus the base-update-only image. Its actual digest-addressed scan reported zero HIGH/CRITICAL and one MEDIUM finding; no exception or policy change was used. The tracked recipe's different layer grouping has separately verified native image/scan/boot identities in the hosted image index above. |
| Authentication limits | Locally signed Clerk-compatible JWTs went through the production verifier. Unsigned, forged and non-admin issuance was denied; cross-version one-use credentials were accepted once and replay denied. This does not exercise a live identity provider, revocation or logout. |
| Data Protection | Actual production protector and file keyring worked across 10→11 and rotated 11→10; a different application name failed closed. Packaged rollback retained the same keyring. |
| Lifecycle and configuration | Eight packaged lifecycle and four actual-host configuration cases passed. Both applications clear JSON/CLI providers and use environment variables. Invalid environment values failed before readiness; valid environment values won over conflicting JSON/CLI inputs. |
| Frozen baseline integrity | All 365 original and 2,534 extended inventory entries still match their original byte lengths and SHA-256 hashes. Historical failures were not rewritten. |

Controlled .NET 10 background-worker failures stopped the host with exit 0;
.NET 11 surfaces the background-service exception and terminates unsuccessfully.
In the tested packaged PID1 environment the observed exit was 139, versus 134
behind an init process. Minimal managed and native `abort()` controls showed the
same placement-dependent distinction. Explicit SIGTERM exits were 0 for both
managed services. This bounded characterization does not make an arbitrary 139
an acceptable production exit. Investigate unexpected crashes, OOM and SIGKILL.
WebAdmin's shipped Next.js signal cleanup exits 143 after SIGTERM; this was
independently checked against its actual shipped code and bounded ready/stop
controls, then enforced in the three-service rehearsal.

## First native Admin/cache results

The initial [native measurement run](https://github.com/nickna/Conduit/actions/runs/43770860051)
used harness head `873587a32b22f4447dbbf2984779402a91b17604` to measure candidate
`66c5c3dad682d40d13ed7391b327ea2397553d58`. Both Admin/cache jobs passed execution,
artifact-digest verification and exact analyzer replay. The
[compact native index](../../evidence/dotnet11-qualification/dotnet11-phase2-native-cache.json) retains source/hardware,
per-run observations, paired summaries and raw-artifact identities. New runs
remain separate cohorts; their quantiles are not pooled with these results.

| Architecture | Fixed .NET 10 → .NET 11 paired Admin RPS ratio | Paired CPU/call ratio | Working throughput result |
| --- | ---: | ---: | --- |
| x64, 4 logical Xeon 6975P-C CPUs | 0.9641 | 0.9479 | Within the 0.95 threshold |
| ARM64, 4 Neoverse-N2 CPUs | 0.9189 | 0.9794 | Breach; no accepted tradeoff |

These are medians of same-run ratios, not ratios of aggregate medians. Both
architectures' fixed-control full-response p50/p95/p99 and sampled-memory
comparisons fit the working rules. That does not erase the ARM throughput
shortfall. Other control comparisons also breached diagnostics: x64 legacy→fixed
throughput/p99 and legacy→candidate p99, and ARM64 legacy→fixed CPU. Interpret
those variations before assigning a pure runtime cause. Admin hosts used actual
Server GC, so affected .NET 10 allocation ratios remain unavailable.

The separately scoped workstation-GC cache microbenchmarks show a pricing-cache
latency increase against the fixed .NET 10 control on both architectures:

| Architecture | Cold p50 ratio | L1 p50 ratio | Redis L2 p50 ratio |
| --- | ---: | ---: | ---: |
| x64 | 1.377 | 1.243 | 1.756 |
| ARM64 | 1.311 | 1.577 | 1.215 |

The .NET 10 pricing controls were substantially more stable. Inspected cache and
entity source blobs are identical across the three cohorts, while compiler,
runtime/framework JSON generation and the Microsoft Redis-cache adapter changed
together. L1 reconstructs owned graphs without inherently decoding payload JSON;
serialization alone is not an established explanation. The current pricing L1
fixture allocates 7,016 process-wide bytes at p50 on both candidate architectures.
This specific workstation-GC scope is separate from the invalid Server GC
allocation baseline and does not qualify historical observations without GC
metadata.

The [phase-4 decision](../decisions/0010-gateway-pricing-ownership.md) separates
reconstruction from serialization, generation checks and Redis costs. The old
collector's 10,000-chunk snapshot pattern allocated approximately 1.19 GB per
stream in its synchronous thread-local scope. [Phase 3](https://github.com/nickna/Conduit/issues/1767)
replaced the enhanced-chat collector. Standard streaming needs its own measurements.
No result in this section grants performance acceptance.

A [second independent native cohort](../../evidence/dotnet11-qualification/dotnet11-phase2-native-cache-repeat.json)
at harness head `33637e19` repeated the ARM64 throughput breach: paired fixed→11
ratio 0.8833, versus 0.9189 previously. Its x64 ratio was 0.9979, versus 0.9641
previously. Pricing-cache p50 increases repeated in all three states on both
architectures. Keep the cohorts and their variability separate; do not pool
their request quantiles or accept a tradeoff automatically.

The [third cohort](../../evidence/dotnet11-qualification/dotnet11-phase2-native-cache-v2.json), at harness `6e5bfc53`,
passed independent artifact/source/analyzer replay and unchanged financial-table
checks. Its ARM64 Admin throughput ratio was 1.0045, so the earlier ARM breach
did not repeat. Its x64 ratio was 0.8995 with CPU/call 1.0726, both outside the
working thresholds; sampled memory fit on both architectures. These shifting
results require diagnosis of cohort variability rather than an ARM-only causal
claim. Pricing-cache cold/L1/L2 p50 ratios remained higher: x64
1.114/1.491/1.190 and ARM64 1.206/1.527/1.225. No requests or cohorts are pooled.

## Matched measurement method

The first complete native Gateway cohort at harness `873587a3` passed independent
source/binary/artifact and exact financial replay on both architectures. Its
[portable main index](../../evidence/dotnet11-qualification/dotnet11-phase2-native-main.json) retains the 23-case
primary profile, seven expanded core cases, first-content/relay/server-flush
metrics, GC/memory, readiness/drain/shutdown and fixed-control-to-candidate
working-budget statuses. Additional control comparisons remain in the artifacts.
Each architecture has 345 primary case/run observations and 70 expanded core
observations. Core cases have 1,000 measured requests per run and five process
pairs; primary small-sample tails retain their diagnostic limits.

The [new ProviderV2 main cohort](../../evidence/dotnet11-qualification/dotnet11-phase2-native-main-v2.json) at harness
`6e5bfc53` also completed on both native architectures. Independent replay checks
all three source archives, 578 published files and 86 harness files per artifact,
345 primary/70 core observations and all 25 live drains. Each architecture has
330 genuine callback cancellation observations, including 30 external warmups;
all final clocks are coherent. The catch fallback did not occur in these runs;
its registration-disposal case is covered by deterministic framework tests.
Fixed/candidate request counts and exact financial totals below are unchanged.
This remains a separate cohort with no allocation or performance acceptance.

Standard 10,000-chunk CPU increased again: paired ratios 1.309 on x64 and 1.622
on ARM64, with every pair above 1.0. Full-response p50 ratios were 1.483/1.607.
The new x64 VM uses AMD 7763/Azure rather than the older Intel/AWS host; compare
within-VM pairs and repeat directions, without pooling absolute rates.

For each fixed/candidate cohort, all 44,110 measured/warmup requests reconcile
exactly to `3.76443750` in logs, ledger debit and lifetime spend, with balance
`96.23556250`. Legitimate unresolved holds total `2.2768000`, with known
indeterminate cost `0.004125` already included in spend; fully reconciled remains
false. All 25 live drains per architecture passed. Legacy retains exactly five
Responses failures and `0.000375` missing known charges, so it remains unqualified.

A [separate x64 repeat](../../evidence/dotnet11-qualification/dotnet11-phase2-native-main-repeat-x64.json) at harness
`33637e19` passed the same strict source/artifact/analyzer and exact financial
replay, with identical request counts and spend. Its 1,000/10,000-chunk standard
stream CPU ratios were 1.474/1.407, versus 1.515/1.343 initially. The enhanced
10,000-chunk CPU ratio was 0.963 in the repeat. This repeated contrast points
toward standard-stream per-chunk processing as a profiling target; the standard
path already skips the shared collector, so that collector is not a demonstrated
explanation. CPU stacks are still needed to distinguish JSON/UTF-8, writes,
flushes and scheduling. Core chat-JSON throughput was 0.955 in the repeat, so the
initial five-percent breach was not stable even though the direction repeated.
Keep all individual budgets and cohorts; do not pool requests. The ARM64 repeat
failed provider observation integrity and is not qualified by this x64 result.
Standard/enhanced protocols have different wire and collector work; this contrast
does not isolate a cost center. In the two older x64 cohorts, enhanced long
streams used more absolute CPU; the newer AMD cohort changes that comparison.
Compare runtime pairs within each protocol.

Working performance breaches include core chat-JSON throughput ratios
0.9353/0.9407 on x64/ARM64; x64 core Responses-JSON 0.9202 (ARM64 1.0137).
Core x64 standard-short p95 and ARM64 chat/enhanced-short p99 also breach their
working rules. In the small-sample 10,000-chunk standard stream, throughput
ratios are 0.7213/0.6908, with CPU ratios 1.3426/1.4211. Those long-stream
observations support a focused cost investigation, not a population-p99 claim.
Some checks improve or pass, but the dataset does not support a universal
performance improvement or an accepted rollout tradeoff.

The separately collected
[64 KiB pressure index](../../evidence/dotnet11-qualification/dotnet11-phase2-native-pressure.json) contains 60 fully
validated observations and 15 live drains per architecture. Each source cohort
settles exactly 20 requests for `0.00150000`, with no unresolved holds. Enhanced
fast-reader throughput ratios 0.9017/0.8813 and duration ratios 1.1124/1.1355
breach working diagnostics on x64/ARM64; several CPU comparisons also breach.
All sampled peak-memory checks fit +10%. Paced-reader provider-write spans
increase materially, supporting pressure propagation within this fixture.
These single-request case/run samples do not establish population tails or
production saturation capacity. The original 8 KiB failures remain separate.

The [ProviderV2 pressure repeat](../../evidence/dotnet11-qualification/dotnet11-phase2-native-pressure-v2.json) also
passed whole-artifact, source/binary, complete-response and exact financial
replay on each architecture: 60 validated observations, 15 live drains and
20 requests for `0.00150000` per source, with no holds. Enhanced-fast throughput
ratios 0.9074/0.8807 and duration ratios 1.1073/1.1365 repeat the x64/ARM64
working breaches; standard-paced CPU ratios 1.1280/1.0788 also breach. Sampled
memory fits, while allocation comparison and population tails remain unavailable.
The first ARM64 attempt lost its runner before upload. After seven siblings
finished, normal cancellation settled that stale run record and a single ARM64
retry completed. Attempt 2 aliases retain the seven original execution times;
the interruption and successful retry are distinct, and no partial data is used.

The [qualification fixture](../../scripts/qualification/README.md) runs default-GC
JIT services from clean source archives. The workflow runs x64 and ARM64 on native
Ubuntu 24.04 runners. Both runtimes execute on the same runner within each job;
cross-VM and cross-architecture rates are not matched pairs. Host-published
measurements remain separate from Resolute container performance.

The main profile repeats the frozen 23-case catalog and adds 1,000 measured
requests plus 100 separate warmups per run for seven ordinary JSON/SSE/tool/
Responses cases. Five repetitions are the default. Quantiles are calculated per
run and reported with medians/ranges and same-run pairs; request samples are not
pooled to manufacture confidence. Long-stream/cancellation/pressure distributions
remain diagnostics at their declared small sample sizes.

A separate pressure profile uses the frozen C# 10 MiB fast/paced standard and
enhanced SSE controls with a separately derived 64 KiB receive-buffer catalog,
including actual OS buffer observations and provider write/awaited-flush timing.
The original 8 KiB first case timed out in both native legacy controls before
reaching the candidate. Those incomplete-wire observations remain failed
evidence, not a demonstrated .NET 11 regression. A separate original-8-KiB
diagnostic profile runs each source once on the same VM, retaining TCP/sysctl
observations and explicit deadline outcomes with no financial or performance
qualification. Neither read pacing nor a fast provider flush proves upstream
backpressure. Admin/cache/collector measurements use a
separate profile. A list-based streaming-metrics microbenchmark is not evidence
of durable queue throughput.

The [new ProviderV2 8 KiB cohort](../../evidence/dotnet11-qualification/dotnet11-phase2-native-pressure8-v2.json) passed
independent ZIP/source/binary/identity and strict-policy replay on both native
architectures. Four of six source/architecture observations remain failed 120-second deadlines; x64
fixed and ARM64 candidate completed in 1.754/2.761 seconds. The collection's green
status grants no protocol/financial/performance acceptance. Failed transfers were
99.8–100% receive-window limited, but a successful case also briefly queued
2.47 MB. Queue size alone is not a failure classifier or a causal explanation.
This remains separate from the 64 KiB financial/complete-response cohort.

Workload/provider binaries remain on .NET 10. Each source/run gets a fresh provider
with identical logical payload identifiers across runtime pairs. Exact sources,
SDKs, published binaries, observer versions, CPU/OS/kernel/glibc/cgroup data,
infrastructure identities, raw individual reports, metrics, financial SQL/RDB
and failed attempts are retained. Gateway windows exclude separate warmups but
include client startup/finalization and server background work. No idle CPU is
subtracted. A sampled working-set maximum is not an instantaneous allocation peak.

The original provider fixture is preserved. A later main-profile rerun exposed
a timestamp-registration race: disposing its request-aborted registration before
the catch can leave the marker zero despite a caught cancellation. The versioned
`ProviderV2` records only an actually cancelled public token observed at catch,
with current time, explicit provenance and raw callback evidence. Deterministic
registration-disposal/negative/concurrency tests cover the helper. The strict
validator continues to reject zero cancellation evidence. This changes the
observation cohort; successful older datasets and failed reruns are not rewritten.

A [retrospective V1 clock audit](../../evidence/dotnet11-qualification/dotnet11-phase2-historical-provider-audit.json)
found one external before-usage warmup in the
original ARM64 main cohort with a genuine positive cancellation callback but a
zero handler-end field and no error yet. The mutable snapshot was not finalized;
the original client accepted cancellation evidence without requiring finalization.
That warmup stays outside the timed Gateway window and is not relabelled as a
final provider snapshot. Measured cancellation rows in both original main
artifacts and the x64 repeat have coherent positive handler-end clocks. Exact
financial replay remains separately recorded. V2's detached progress/final DTOs
and strict provenance checks close this observation gap in new cohorts.
That request has a retained settled tombstone for a bounded estimate of
`0.00134750`; it is not one of the 55 unresolved holds. The audit does not claim a
unique per-request SQL join or independently replay the tokenizer.

The phase-0 budgets were proposals when the historical comparisons ran.
The owner subsequently adopted the [limits above](#qualifying-an-ef-core-11-build)
for both native targets. Minimum tail sample sizes and paired repetitions
still apply. Every breach needs diagnosis or a documented accepted tradeoff
before rollout. Collection success explicitly writes
`performanceAcceptanceGranted: false`.

### Allocation gate: open

This heading describes the historical data. For new builds, see the
[calibrated method](../../scripts/qualification/Allocation/README.md),
[Gateway results](../../evidence/dotnet11-qualification/dotnet11-isolated-streaming.md)
and [Admin results](../../evidence/dotnet11-qualification/dotnet11-isolated-admin.md).
Those comparisons apply only to their workloads and instrumented windows.

The complete smoke exposed four decreasing .NET 10 process allocation counters
under default adaptive Server GC, approximately −546 to −584 MB. The
[upstream DATAS fix](https://github.com/dotnet/runtime/pull/131069) retains allocation
history for retired heaps in .NET 11; .NET 10.0.15 omits that history. A positive
window can also be understated. Therefore affected .NET 10 values, including
positive ones, are retained as raw evidence and excluded from allocation ratios.
Their allocation acceptance gate remains unsatisfied.

The versioned observer adds actual GC-mode/configuration metadata on both
runtimes. The frozen observer remains preserved. No value is clamped, replaced
with the approximate high-water counter, or made comparable by changing GC
policy. Allocation-tick events count allocation-context handouts and do not
provide an exact substitute with an established window-error bound. A bounded
standalone reproducer recorded heap-count transitions without a sampled counter
decrease; asynchronously dispatched heap events cannot establish exact retirement
boundaries. This does not exonerate the real workload failure. Latency, CPU, sampled memory, protocol and exact financial
collection can proceed while allocation qualification remains open.

### Budget-breach profiling handoff

Use a separate instrumented cohort for the fixed/candidate standard 1,000 and
10,000-chunk cases and enhanced 10,000-chunk control, on each native architecture.
Keep exact payloads, provider/runtime identities, default GC, live financial drain
and alternating order. Trace overhead does not become a new release baseline.

Pin and retain the diagnostic tool's version, package/hash and actual arguments.
Prefer kernel on-CPU and scheduler stacks with `dotnet-trace collect-linux`
profiles `dotnet-common,cpu-sampling,thread-time`, explicitly scoped to the Gateway
PID. The [official tool prerequisites](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/dotnet-trace#dotnet-trace-collect-linux)
include native Linux x64/ARM64, kernel 6.4+ with `CONFIG_USER_EVENTS`, mounted
tracefs and root access. Check those capabilities before collection. Ordinary
`collect` with `dotnet-sampled-thread-time` estimates thread wall time; it cannot
substitute for on-CPU attribution. Retain event-loss/unresolved-stack limits and
separate concurrent-GC, serializer/UTF-8, write/flush and scheduling costs.

No such CPU-stack collection has executed in these cohorts. Native ARM64 tracing
still requires an ARM64 runner with those capabilities; Windows/x64 or emulation
cannot close that investigation. The completed native ARM64 fixture measurements
and image checks do not require a new local ARM64 machine.

## Managed rollout and rollback procedure

Use the [candidate and fallback receipts](../../evidence/dotnet11-qualification/managed-release.md)
together with the separately tested SQL/RDB restore and live spend drain controls.
The packaged rehearsal covers isolated workloads. Verify backup recovery and
draining with the actual deployment inventory before a separately authorized swap.

**Choose the fallback before migrating.** The [schema probe](../../Shared/ConduitLLM.Configuration/Data/SchemaVersionProbe.cs)
requires the expected last migration. The old .NET 10 images can serve the
historical 54-migration database only. After the four batch migrations the
tested rollback uses .NET 11 images that recognize all 58 entries. Keep the
upgraded schema. Never edit migration history to force readiness.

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
`process_start_time_seconds`. The deliberate test failure is never an allowed
production crash. Stop further rollout on unstable controls or insufficient
evidence. Roll back on a verified limit breach, repeated restart, loss of
readiness or any unresolved correctness failure. If shared state is unsafe,
keep traffic stopped while reconciling it. An image swap cannot undo a debit.

## Release gates

Use the [phase-2 checklist](https://github.com/nickna/Conduit/issues/1766) for
current completion and the latest native-run results. Evaluate these gates for
each actual release candidate:

- Complete exact-candidate required CI with its discovery, coverage, fault,
  PostgreSQL, CodeQL, dependency and image-policy evidence.
- Complete native ARM64 correctness and matched measurements, retaining actual
  CPU/kernel/glibc/quota and image/runtime identities. No emulated result closes
  this requirement.
- Review the expanded repeated-run performance results, diagnose budget breaches,
  and establish valid allocation acceptance or an explicitly accepted tradeoff.
- Qualify final source-bound images, including the independently tested WebAdmin
  base/runtime-dependency maintenance, without hiding historical HIGH findings.
- Confirm the actual deployment inventory and separately authorize production
  promotion. No production rollout has been performed as part of these fixtures.
