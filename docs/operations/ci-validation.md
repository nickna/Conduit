# CI and release validation

Use the [workflow overview](../../.github/workflows/README.md) to find the job that
owns a check. For a failed release, go to [release recovery](#release-recovery).
For a failed database upgrade, check the [migration logs and history](deployment/migration-deployment-strategy.md#troubleshooting-and-retries)
before attempting promotion.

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
  everything. Pushes to `master` and manual CI runs use the full plan.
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
it. Keep the production concurrency and cancellation checks intact.

### .NET tests

Copy the project, filter, configuration, environment and count limits from the failing
[CI job](../../.github/workflows/ci.yml). For example, with Docker available, run the
isolated S3 storage tests using the same [test runner](../../scripts/ci/run-tests.ps1).

```powershell
pwsh ./scripts/ci/run-tests.ps1 -Project Tests/ConduitLLM.IntegrationTests -Suite s3-storage -Filter 'Component=S3Storage' -Minimum 3
```

The runner defaults to Release, a minimum of one executed case and zero skips.
Core uses Debug, `-Coverage`, `-CoreInventories` and
`-Filter 'Component!=ReleaseMigration'`. Match its `-Minimum` and
`-MaximumSkips` to CI. Use `-NoBuild` only after building the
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
rules for `master`. Compare them with the
[checked-in policy](../../scripts/ci/branch-protection.json).

```powershell
pwsh ./scripts/ci/configure-protection.ps1 -Repository nickna/Conduit
```

**Adding `-Apply` writes the policy to `master`.** Use it only for an
authorized change with administration access. Save the current configuration
first and review any settings the policy would replace. The helper reads the
rules back after a successful update. If the update fails, inspect the live
rules before retrying.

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

**Pause production dispatches.** Check for running and queued releases.
Keep the channel frozen through verification. The [production job](../../.github/workflows/release.yml)
serializes preflight, the [private migration and receipt check](deployment/operator-migration.md),
image promotion and GitHub Release creation. Stop any active private migrator
or wait for it to finish safely before recovery. Losing the job does not
terminate a private migration.
Each registry write is separate. The manual recovery command runs outside
that job's lock.

Save the failed run's logs and `production-promotion-ledger` artifact.
Inspect `promotion-ledger.json` for `state`, `migrationSucceeded`, `migrationReceipt`, `previous`,
`events`, `failure` and `rollbackFailure`. If the ledger is missing and a
write may have started, [reconstruct it](#lost-promotion-ledger) before
attempting recovery.

### Decide which action is safe

- **First check the database.** Verify the tested Admin digest, migration
  result and [schema history](deployment/migration-deployment-strategy.md#before-tagging).
  If preflight failed or migration success is uncertain, resolve that first.
  Keep traffic drained if the deployed APIs expect an older schema.
  Moving tags cannot undo a migration.
- **For a beta, verify stable digests.** Compare `latestBefore` and
  `latestAfter` with registry history. A missing tag is `null`. A registry
  lookup failure leaves the state unknown. A `latestVerificationFailure`
  can coexist with `state: promoted` and no GitHub Release. Reconcile this
  first. A fresh preflight would take a new baseline.

| Observed state | Action |
| --- | --- |
| Preflight rejected a stale, incomplete or mixed channel, or labels are missing | Check the previous release and registry history. Recover the interrupted release before attempting a new one. |
| `rolled-back` | Verify all three moving tags match `previous`. Rerun the failed production job with the original candidates. Immutable version tags may already exist at the intended digests. |
| `promoting`, `recovery-required` or an interrupted write | [Complete the original promotion](#complete-a-partial-promotion) only after checking that no other release intervened. |
| `promoted` with no GitHub Release | Verify the channel and any beta checks, then rerun the failed production job to finish publication. |

A production rerun repeats preflight and generates a fresh challenge.
First reconcile the database and the prior operator's logs. Reauthorize the
operator and target, then follow the private procedure again only after
confirming that repeating the migration is safe. No receipt can be reused. After
publication, verify the attached `image-set.json` against the tag, SHA and
all three live digests. Follow the [managed rollout procedure](dotnet11-managed-qualification.md#managed-rollout-and-rollback-procedure)
to deploy the set together.

### Complete a partial promotion

Freeze the channel. Confirm the failed attempt was its last writer and the
database checks still hold. Compare the ledger's `migrationReceipt` with the
JSON following `Verified migration receipt` in the **same production attempt**.
Match the GitHub status ID, creator, timestamp and signature, the reviewer's
archived grant and the private evidence. Get the run ID and attempt directly
from the failed job. Stop if the records disagree or any evidence is missing.

Use a trusted local checkout of the failed release commit, authenticate Docker
to GHCR and work on a **copy** of the ledger. The
[recovery command](../../scripts/ci/release-images.mjs) **writes version and channel tags**.

```sh
node scripts/ci/release-images.mjs recover PATH_TO_LEDGER_COPY PATH_TO_ORIGINAL_GRANT RUN_ID ATTEMPT
```

Recovery verifies the original signature at the recorded verification time
and checks the signed image set and channel baselines. It requires the first
immutable version tag at its intended digest. If publication never started,
reconcile the database and follow the protected rerun procedure above.
[Promotion](../../scripts/ci/image-promotion.mjs) checks the candidate labels
and requires every channel tag to have either its previous or intended digest.
Beta also checks the original `:latest` baseline. Retain the updated ledger,
verify all version and channel digests and complete GitHub Release publication
as above.

### Lost promotion ledger

If the ledger upload failed during a partial publication, keep the channel
frozen. Reconstruct a copy in a trusted checkout of the failed release commit.

1. Save the failed run's `validated-image-set` artifact as `image-set.json`
   and the complete JSON after `Verified migration receipt` as `receipt.json`.
   Verify the tag, SHA, channel and all three digests against the approved
   release. The earlier public challenge alone cannot authorize recovery.
2. Compare `challenge.previous` in the receipt against registry history and
   the last verified release. All three values must be digests or all three
   must be `null` for a verified first publication. For beta, also verify
   `challenge.latestBefore` against the stable channel at preflight. A `null`
   entry requires evidence of an absent tag. Never infer prior values from
   today's mixed tags. Stop if these checks fail or another writer intervened.
3. From the repository root, restore the signed values and start an empty
   event history. Preserve the originals.

   ```sh
   node --input-type=module <<'JS'
   import { readFileSync, writeFileSync } from 'node:fs'
   const read = path => JSON.parse(readFileSync(path, 'utf8'))
   const migrationReceipt = read('receipt.json')
   const { previous, latestBefore } = migrationReceipt.challenge
   const ledger = {
     ...read('image-set.json'), previous, migrationReceipt,
     state: 'recovery-required', events: []
   }
   if (ledger.channel === 'beta') ledger.latestBefore = latestBefore
   writeFileSync('reconstructed.json', JSON.stringify(ledger, null, 2), { flag: 'wx' })
   JS
   ```

4. Use a copy and the independently archived evidence to
   [complete the partial promotion](#complete-a-partial-promotion).
