# GitHub Actions workflows

Base new work on `master` and target PRs there, as described in the
[repository guide](../../AGENTS.md). To close multiple issues on merge, use
a closing keyword for each one in the PR description, e.g. `Closes #123, closes #456`.

The protected `CI required` check must succeed on every pull request targeting
`master` and every push to `master`, including documentation-only changes.
PRs select complete validation jobs from their cumulative changed paths.
Pushes and manual CI runs use the full suite. Follow the
[local validation steps](../../docs/operations/ci-validation.md#reproduce-a-failed-check)
to verify workflow syntax, expressions and the required job graph.

PR selection starts conservatively. Allowlisted documentation-only changes run selection, the source/workflow guard, and all dependency audits. Changes confined to WebAdmin and allowlisted documentation also run the complete WebAdmin correctness/coverage job, all three production images and packaged browser flows, and JavaScript CodeQL. `WebAdmin/src/generated/**`, backend/shared/build/tooling/CI paths, unknown paths, and empty, uncertain, or oversized diffs select every job. `scripts/ci/change-impact.mjs` retains the complete changed-path inventory and reasons in `artifacts/ci-selection/plan.json`, uploaded as `ci-selection`; oversized plans use a compact full-validation job output. Selected jobs must succeed; only jobs explicitly excluded by the plan may be skipped. Failures, cancellations, and missing results always fail `CI required`. See [selection policy and rollout](../../docs/operations/ci-validation.md) for the rationale and measurement procedure.

| Workflow | Active triggers | Executed proof |
|---|---|---|
| CI (`ci.yml`) | Pushes and PRs to `master`, manual runs | The aggregate checks every selected job. The full suite covers backend correctness and coverage, functional and deterministic timing inventories, serialization, billing faults and invariants, durable media, SignalR, Wolverine across two hosts, analyzers, contracts and official SDKs, WebAdmin correctness, CSS and dead code, dependency audits, real S3 storage, packaged production images, Chromium, migrations, locks and CodeQL. |
| Migration validation | Called by CI; manual | EF inventory and pending-model checks, fresh and partial upgrades, and packaged migrator retries on isolated PostgreSQL. The full SQL artifact must apply twice, with history matching EF's inventory after each pass. Missing infrastructure or tooling fails validation. |
| Distributed lock ownership | Called by CI; manual | PostgreSQL 16/17 lock integration, [transaction recovery](../../docs/operations/dotnet11-database-compatibility.md) and JIT/native production lock probes. Main CI owns the ordinary 230 lock/caller cases. |
| CodeQL | Called by CI for selected PRs and all full runs, weekly scans and standalone manual runs on `master` | WebAdmin-only PRs analyze JavaScript. Full CI, weekly and manual scans analyze C# and JavaScript. CI scans its own revision. The C# build remains instrumented and separate from normal and native builds. |
| [Managed runtime qualification](runtime-qualification.yml) | PRs to `master` changing this workflow or `scripts/qualification/**`, plus manual runs | The full matrix compares .NET 10 and 11 on native Linux x64 and ARM64 across Gateway, pressure, pressure diagnostics and Admin/cache workloads. Manual runs can call the [streaming](stream-qualification.yml) or [Admin](admin-qualification.yml) workflows for focused measurements. See the [fixture and replay guide](../../scripts/qualification/README.md). |
| NativeAOT | Pushes to `master`, PRs to `master` changing backend, shared, native, build or SDK inputs, weekly and manual runs | Both linux-x64 native publishes, PostgreSQL, Redis, MinIO and authenticated provider, SSE, task, SignalR and media probes, packaged non-root entrypoint execution and image checks. A smoke failure fails its job. Logs, metrics and symbols are retained. Native remains canary-only. |
| Release | `v*` tag push | Strict SemVer/master ancestry/exact-SHA successful master CI; immutable candidate manifest; three digest-addressed security scans and real packaged/browser proof; serialized production preflight, migration, verified promotion and GitHub Release. Independent native canaries are scanned/executed and never promoted to default channels. |

CI publishes no deployment images. Release candidates use unique run/attempt names; official version tags are immutable. Stable versions advance `latest`, prereleases advance `beta`. Production serialization covers migration, all three repositories and GitHub Release creation, with older-channel rejection and a retained recovery ledger. Deploy from the complete verified image-set artifact, using digests. See [CI policy and recovery](../../docs/operations/ci-validation.md) and [native canary policy](../../docs/operations/native-aot-canary.md).

Manual CI's `measure_previous_scheduling` input defaults false. For a paired timing
experiment, run true then false on the identical revision: before-mode restores the
serialized packaged-build start and two repeated 230-case selections while keeping
all required proofs. `scripts/ci/ci-timings.mjs --compare BEFORE_ID AFTER_ID` verifies
the controls and records wall time, runner minutes and packaged-lane elapsed time.
The packaged browser lane also retains a dedicated fixed-fixture benchmark with two
warmups, seven samples, measured reference comparisons and environment identities.

Before cutting a release, merge its source/version update to master and wait for that exact SHA's `CI required` success. Arrange an authorized private operator and set the temporary public `CONDUIT_MIGRATION_GRANT` in the protected production environment. Follow the [operator receipt procedure](../../docs/operations/deployment/operator-migration.md) for both stable and beta tags. Keep database credentials off the runner. A failed preflight, smoke, scan, migration or receipt check prevents official image promotion. Do not trigger a release to test PR changes.

Tests have not moved to archive. Use `scripts/ci/run-tests.ps1 -Project PROJECT -Suite NAME -Filter 'Component=TRAIT'` for retained TRX/counts/logs, with isolated Docker/PostgreSQL/Redis infrastructure where required. Main tests run Debug with matching build configuration; release-migration components have separate required ownership. See the CI policy for exact inventories, intentional skips, coverage minima and paid-provider opt-in rules.

All active workflows default to read-only contents permissions; package/content/security-event writes are limited to the jobs that need them. External actions use reviewed immutable SHAs in `scripts/ci/action-versions.json`. Updates must refresh the inventory and pass validation. [Dependency update automation](../../docs/operations/dependency-updates.md) schedules grouped NuGet/npm PRs to master, with activation and first-batch triage tracked by #1063. Actions updates retain the reviewed inventory procedure; candidate scans, package audits and CodeQL provide separate evidence.
