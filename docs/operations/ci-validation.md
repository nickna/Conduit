# CI and release validation

Use the [workflow overview](../../.github/workflows/README.md) to find the job that
owns a check. For a failed release, go to [Release recovery](#release-recovery).

## Understand a pull request result

**CI required** is the [protected merge check](../../scripts/ci/branch-protection.json).
Start with the run summary and the `ci-selection` artifact. Its `plan.json` records the
base and head commits, paths, job selections and reasons.

- The [selector](../../scripts/ci/change-impact.mjs) examines the entire PR, including
  deleted files and both sides of renames. Allowlisted documentation still runs source,
  workflow and dependency checks. WebAdmin changes add frontend, packaged application
  and JavaScript CodeQL checks.
- Generated clients cross the API boundary. Changing them, backend code, tooling or any
  unclassified input runs full validation. Empty, uncertain or oversized diffs also select
  everything. Pushes to `master` or `dev` and manual CI runs use the full plan.
- The [aggregate](../../scripts/ci/required-check.mjs) checks the selector's output and
  [required job list](../../scripts/ci/required-jobs.json) in the same run. Only explicitly
  excluded jobs may skip. Failed, cancelled or missing results block the merge.

## Reproduce a failed check

Run commands from the repository root. For workflow changes, install the locked tooling
and run the syntax, job dependency, selection and test discovery checks.

```sh
npm ci --prefix tools/ci
pwsh ./scripts/test/validate-workflows.ps1
node scripts/ci/native-sdk.mjs
node --test scripts/ci/*.test.mjs
python scripts/ci/test_test_evidence.py
```

Keep external action revisions and the [pin inventory](../../scripts/ci/action-versions.json)
in sync. The validator checks the [actionlint archive hashes](../../scripts/ci/actionlint-config.json).
On unsupported platforms, pass `-Actionlint` with a verified executable. When upgrading,
test queue support and remove the compatibility diagnostic once the new release supports
it. Keep production serialization and cancellation tests intact.

### .NET tests

Copy the project, filter, configuration, environment and count limits from the failing
[CI job](../../.github/workflows/ci.yml). For example, with Docker available, run the
isolated S3 storage tests using the same [test runner](../../scripts/ci/run-tests.ps1).

```powershell
pwsh ./scripts/ci/run-tests.ps1 -Project Tests/ConduitLLM.IntegrationTests -Suite s3-storage -Filter 'Component=S3Storage' -Minimum 3
```

The runner defaults to Release, one executed case and zero skips. Core uses Debug,
`-Coverage`, `-CoreInventories` and `-Filter 'Component!=ReleaseMigration'`. Match
its `-Minimum` and `-MaximumSkips` to CI. Use `-NoBuild` only after building the
same configuration. The [evidence validator](../../scripts/ci/test-evidence.py)
checks distinct functional methods, named timing methods and passed lock cases
in the same run. Omit `-CoreInventories` when testing only part of the suite.
[Migration validation](../../.github/workflows/migration-validation.yml) owns the excluded
tests and requires the [EF tools](../../scripts/migrations/README.md) and PostgreSQL.

Use disposable PostgreSQL, Redis and object storage where required. The OpenAI SDK smoke
fixture starts Redis in Docker unless `TEST_REDIS_CONNECTION` specifies an existing test
instance. For [manual provider scenarios](../../scripts/ci/critical-path-map.json), verify
that the intended fault occurred. Paid calls require explicit operator opt-in, an isolated
deployment, a dedicated account and key, a hard spending ceiling and request and time
limits. Never give PR jobs production credentials.

### Find the failure evidence

| Symptom | Where to look |
| --- | --- |
| Missing tests or unexpected skips | Compare the TRX, execution log and JSON in `artifacts/tests/<suite>` or the `tests-<suite>` artifact with the selected filter and [functional](../../scripts/ci/functional-inventory.json), [timing](../../scripts/ci/timing-inventory.json) and [lock](../../scripts/ci/lock-unit-ownership.json) inventories. |
| Coverage regression | Check `tests-core` or `tests-webadmin` against the [component minima](../../scripts/ci/coverage-baseline.json). CI measures .NET executable lines and Jest statements. A missing component also fails. Explain baseline changes with full-suite results. |
| WebAdmin failure | Inspect the [Jest checks](../../scripts/ci/jest-evidence.mjs) and `webadmin-hygiene-evidence` for Stylelint and Knip reports. For generated client drift or contract warnings, follow [OpenAPI maintenance](../api-guides/openapi-maintenance.md). |
| Package or image audit | Inspect `dependency-security-evidence` or the architecture's scan output. [Policy](../../scripts/ci/security-policy.mjs) blocks high and critical dependencies and critical image findings, including unfixed ones. [Exceptions](../../scripts/ci/security-exceptions.json) require exact scope, package, version and advisory, an owner, reason, approval link and unexpired UTC date. |
| Packaged application failure | Inspect `packaged-application-evidence-<arch>` for image identities, health logs, screenshots and Chromium traces. Compare [browser timings](../../scripts/ci/browser-performance-policy.mjs) only across matching environments. |

Use manual CI with `qualify_managed=true` for a [schema upgrade and rollback rehearsal](../../scripts/ci/managed-qualification/README.md).
For scheduling experiments, run `measure_previous_scheduling=true` then `false` on the
same commit. Compare successful runs with identical job inventories and runner classes.
Report elapsed time separately from summed runner minutes.

## Manual CI maintenance

### Inspect branch protection

Use an authenticated GitHub CLI with read access to the repository's protection
settings. The [helper](../../scripts/ci/configure-protection.ps1) prints the live
rules for `master` and `dev` in that order. Compare both with the
[checked-in policy](../../scripts/ci/branch-protection.json).

```powershell
pwsh ./scripts/ci/configure-protection.ps1 -Repository nickna/Conduit
```

**Adding `-Apply` writes the policy to both branches.** Use it only for an
authorized change with administration access. Save both current configurations
first and review any settings the policy would replace. The helper updates one
branch at a time. Read both back after a change, including after a partial failure.

### Refresh the browser benchmark

Download `packaged-application-evidence-amd64` from a successful, reviewed CI run
for the x64 reference. Use `container-smoke/browser-benchmark.json` from the
extracted artifact. The [benchmark](../../tools/ci/browser-benchmark.mjs) measures
when all four virtual keys appear after navigation, with two warmups and seven
timed samples. The separate `browser-performance.json` contains navigation diagnostics.

Verify the run URL, commit, image IDs and samples against the run before
updating the reference. Compare ratios only when Chromium, platform, architecture,
CPU model and count, and runner image match. Record any change of environment
or method and explain why a new reference is appropriate.

```sh
node scripts/ci/record-browser-baseline.mjs PATH_TO_ARTIFACT/container-smoke/browser-benchmark.json
git diff -- scripts/ci/browser-performance-baseline.json
node --test scripts/ci/browser-performance-policy.test.mjs
```

The [recorder](../../scripts/ci/record-browser-baseline.mjs) validates the report,
removes the previous comparison and overwrites the [tracked baseline](../../scripts/ci/browser-performance-baseline.json).
Keep the original artifact for review.

## Release recovery

Follow the [release channels and tagging procedure](../Versioning.md). The
[release workflow](../../.github/workflows/release.yml) requires successful `master`
push CI for the tagged commit. It scans and exercises the exact managed image set
on both architectures. Production serializes preflight, migration, promotion and
GitHub Release creation. The registry updates the three repositories separately.
Deploy the digests together from the successful release's `image-set.json`.

1. **Preserve the evidence.** Download `production-promotion-ledger` from the failed run
   and save the registry logs. Inspect `promotion-ledger.json` for `state`, `failure`,
   `rollbackFailure`, `migrationSucceeded`, previous digests and write events.
   For a beta, compare `latestBefore` with `latestAfter`. Each records the
   three stable digests, using `null` for a missing tag. The final read runs
   after beta promotion. A `latestVerificationFailure` can leave `state` set
   to `promoted` with no GitHub Release. Freeze dispatches and reconcile
   against registry history before retrying. Retain the original ledger
   since a fresh preflight takes a new baseline.
   If the runner stopped before upload, [reconstruct the ledger](#lost-promotion-ledger)
   before attempting to recover a mixed channel.
2. **Check migration first.** If preflight failed or migration success is unconfirmed,
   resolve that failure before promotion. Preflight rejects older versions, mixed or
   incomplete channels and missing version labels. Verify legacy digests against source
   and version records before repairing a channel. Retagging images cannot undo
   [database migrations](deployment/migration-deployment-strategy.md).
3. **Retry a verified rollback.** For `rolled-back`, rerun the failed production job
   with the original validated candidates. The job takes the same lock and repeats the
   idempotent migration. Immutable version tags may already exist at the intended digests.
4. **Recover partial promotion.** For `recovery-required` or an interrupted write, stop
   new production dispatches and confirm no promotion is running or queued. From a
   trusted checkout of the failed release commit, authenticate Docker to GHCR and run
   the [recovery command](../../scripts/ci/release-images.mjs) on a **copy** of the ledger.

   ```sh
   node scripts/ci/release-images.mjs recover PATH_TO_LEDGER_COPY
   ```

   [Recovery](../../scripts/ci/image-promotion.mjs) requires recorded migration success,
   matching candidate labels and a current channel digest equal to the previous or
   intended value for every service. Beta recovery also checks that each
   `:latest` tag matches the original preflight. Stop if another release
   has changed the channel.
   Keep the updated ledger and verify all three version and channel digests.
5. **Confirm publication.** If promotion succeeded but publication did not, rerun the
   production job to finish the GitHub Release. Verify the attached image set before
   resuming production dispatches.

### Lost promotion ledger

Stop production dispatches and verify that no promotion is running or queued.
Keep the channel frozen through verification. A fresh preflight rejects a mix
of old and new digests. To finish the interrupted release, reconstruct its
pre-write ledger in a trusted checkout of the failed release commit.

1. Save the failed run's `validated-image-set` artifact as `image-set.json`.
   Verify its SHA, version, channel and three candidate digests against the tag
   and run logs. Confirm that preflight and the migration step using that Admin
   digest **both succeeded in that attempt**. Stop if evidence is missing.
2. Use registry history and the last verified release for that channel to
   establish the three digests immediately before the first channel write.
   Record them in `previous.json` as an object keyed by `admin`, `http` and
   `webadmin`. For a verified first publication, use JSON `null` for all three.
   For a beta, also reconstruct the stable tags at preflight in
   `latest-before.json` using the same keys. Use `null` only for a tag
   verified absent at that time.
   Never infer the old set from today's mixed tags. Stop on any intervening
   write by another release or if a prior digest cannot be verified.
3. From the repository root, create a new ledger with an empty event history.
   The `migrated` command records the verified outcome. It does not run migrations.

   ```sh
   set -e
   node --input-type=module <<'JS'
   import { readFileSync, writeFileSync } from 'node:fs'
   import { services } from './scripts/ci/image-promotion.mjs'
   const read = path => JSON.parse(readFileSync(path, 'utf8'))
   const previous = read('previous.json')
   const values = services.map(service => previous[service])
   if (!values.every(v => v === null) && !values.every(v => typeof v === 'string' && /^sha256:[a-f0-9]{64}$/.test(v))) {
     throw new Error('Incomplete previous channel')
   }
   const ledger = { ...read('image-set.json'), previous, migrationSucceeded: false, state: 'preflight', events: [] }
   if (ledger.channel === 'beta') ledger.latestBefore = read('latest-before.json')
   writeFileSync('reconstructed.json', JSON.stringify(ledger, null, 2), { flag: 'wx' })
   JS
   node scripts/ci/release-images.mjs migrated reconstructed.json
   ```

4. Preserve the reconstructed file and supporting evidence. Follow steps 4 and 5
   of [release recovery](#release-recovery) with a copy. The recovery command
   checks every candidate and refuses an unexpected live digest before writing.
