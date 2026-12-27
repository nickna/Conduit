# Contract reset readiness review, 20 December 2026

**Hold beta publication and stable promotion.** No tag, Release, deployment
or soak has been recorded for [#1903](https://github.com/nickna/Conduit/issues/1903).
Client errors and HTTP failures on a deployed beta are unmeasured.

## Candidate and evidence

The reviewed source is [master at `4caca457bef8666ed9efcbd96d9e362595c5c49a`](https://github.com/nickna/Conduit/commit/4caca457bef8666ed9efcbd96d9e362595c5c49a).
That commit still declares `3.0.0`. The proposed first prerelease is
**`v3.0.0-beta.1`** on the version line from [#1054](https://github.com/nickna/Conduit/pull/1054).
At review, [the only product tag](https://github.com/nickna/Conduit/tags)
was `v0.1.0-alpha`. The [releases](https://github.com/nickna/Conduit/releases)
also include older client packages.

| Check on the reviewed source | Evidence |
| --- | --- |
| Exact `master` push | [CI run 50582134246, attempt 1](https://github.com/nickna/Conduit/actions/runs/50582134246/attempts/1) succeeded, including [CI required](https://github.com/nickna/Conduit/actions/runs/50582134246/job/156082761365) |
| Contract checks and official SDKs | [Passed](https://github.com/nickna/Conduit/actions/runs/50582134246/job/156077627074) with controlled upstreams |
| Migration validation | [Passed](https://github.com/nickna/Conduit/actions/runs/50582134246/job/156077627414) with [idempotent SQL](https://github.com/nickna/Conduit/actions/runs/50582134246/artifacts/17348292944) |
| Packaged application and browser | [amd64](https://github.com/nickna/Conduit/actions/runs/50582134246/job/156077627057) and [arm64](https://github.com/nickna/Conduit/actions/runs/50582134246/job/156077627100) passed with CI images |

The final tag target is **pending**. Merge the [prerelease version](../../Directory.Build.props)
and migration notes first. Record the resulting SHA and repeat these checks
on its exact push before tagging. Do not reuse the earlier CI pass.

Both [#1901](https://github.com/nickna/Conduit/issues/1901) and
[#1902](https://github.com/nickna/Conduit/issues/1902) closed with
[#1904](https://github.com/nickna/Conduit/pull/1904), included in the reviewed
source. Streaming images require a compatible route and a completion event.
Chat rejects caller fingerprints before dispatch. See the
[Gateway limits](../../docs/api-guides/gateway-contract-migration.md#handle-errors-and-streaming-limits)
and [Admin changes](../../docs/api-guides/admin-contract-migration.md).

## Local validation of the preparation changes

- The Gateway integration suite passed 32 tests with disposable Redis,
  simulated providers, Python OpenAI 2.48.0 and Node OpenAI 7.72.0. Both
  deployment probes passed, including the intentional 400 and provider
  invocation counts.
- The focused Admin and OpenAPI suites passed 230 tests. Against a local
  Debug Admin with a fresh PostgreSQL 16 database and Redis, the direct
  Admin probe refused an enabled key. With a disabled fixture it returned
  200, 200, 428, 200, 412 and 200. A separate read confirmed restoration.
- WebAdmin passed all 612 Jest tests across 86 suites. The Windows npm
  install could not find Node for the file watcher, so the local run used
  `npm ci --ignore-scripts` and checked the watcher directly with Node.
- Isolated PostgreSQL 16.15 and 17.11 each started with the 54 migrations
  from [`624c18312`](https://github.com/nickna/Conduit/commit/624c18312786c65bac58a774a1b2279588daed0b).
  The local Release migrator added exactly six on each, with zero pending
  on a repeat run. Ordered histories matched the inventory, each database
  had one default retention policy and no seed errors appeared. This
  exercise used disposable databases and local DLLs. Deployed image
  rollback and recovery from a production backup remain untested.
- The CI policy suite passed 297 tests with one Unix-only check skipped
  on Windows. The 16 managed receipt tests passed. Release tests exercised
  populated and absent stable tags and rejected changes during simulated
  beta promotion. No registry tags were written.

## Blockers before tagging

1. At the time of this review the production environment allowed `v*` tags.
   Neither that environment nor the repository listed the former
   `CONDUIT_RELEASE_DATABASE_URL` secret. The updated release procedure requires
   a [temporary operator grant](../../docs/operations/deployment/operator-migration.md).
   Confirm the target, access and affected hosts before authorizing it.
2. The target's migration history, drain, backup restoration and a tested
   recovery image set remain unverified. The [inventory](../../scripts/ci/managed-qualification/schema.json)
   has 60 migrations through `20261214025428_AddModelCostCatalogSources`.
   Check [batch billing ownership](../../docs/operations/batch-rollout.md),
   explicit function grants for existing keys and catalog pricing. The
   [rehearsal fallback](../../scripts/ci/managed-qualification/README.md)
   matches the schema but predates #1904. Qualify recovery images that
   preserve both fixes. Retagging images cannot reverse the migration.
3. GHCR denied anonymous reads and the local GitHub CLI lacks package
   read access. All three `:beta` and `:latest` baselines are unknown.
   Establish them with authenticated registry access and identify the
   isolated target for the three managed digests.

## Agreed soak and decision criteria

**@nickna** will review the results. The agreed window is 24 uninterrupted
hours on one verified image set in an isolated beta with controlled fixtures.
Run the [beta checks](../../docs/operations/contract-beta.md#exercise-the-deployed-contracts)
at hour 0, every hour through hour 23 and at hour 24. Each of the 25 rounds
covers the official Python and Node SDKs, the direct Admin check and the
WebAdmin flow. Retain all results and continuous service telemetry.

Hold for any unexplained failure, regression or incomplete evidence.
Check client errors, unexpected HTTP failures, lost stream completions,
billing differences, stale-write successes and readiness failures.

**Next review** is after the version merge and green push CI, once the
operator can provide the database and recovery evidence, registry baseline
and deployment target. Record the outcome in #1903. Revisit
stable only after the full observed window and reviewer decision. Stable
publication needs a separate release action.
