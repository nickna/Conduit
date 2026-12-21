# Validate the API contract beta

Use [#1903](https://github.com/nickna/Conduit/issues/1903) to record the
reviewer, deployment, observations and decision. Start with the
[candidate assessment](../../evidence/contract-reset/beta.md). A successful
CI run covers fixtures. Start the soak clock only after verifying the
deployed release.

## Before tagging

1. Review the [agreed soak and decision criteria](../../evidence/contract-reset/beta.md#agreed-soak-and-decision-criteria).
   Share the
   [Gateway](../api-guides/gateway-contract-migration.md) and
   [Admin](../api-guides/admin-contract-migration.md) migration notes.
2. Follow the [release procedure](../Versioning.md#prepare-a-release).
   Record the full merged SHA, matching prerelease tag and successful
   `ci.yml` **push** to `master` at that SHA. Check **CI required**,
   **Contracts and official SDK clients**, migration validation and both
   packaged application jobs. Keep the run URL and attempt.
3. Confirm the production environment's `CONDUIT_RELEASE_DATABASE_URL`
   points at the approved database. Determine which running hosts share
   it. **A beta tag can make existing hosts unready before any deployment.**
   Read the ordered history on the target and compare it to
   [the migration inventory](../../scripts/ci/managed-qualification/schema.json).

   ```sql
   SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId";
   ```

   Investigate gaps, unexpected migrations or missing history. Review the
   pending SQL in the CI run's `conduit-migrations-idempotent` artifact.
   Rehearse the upgrade against a restored copy. Verify the
   [managed rollback rehearsal](../../scripts/ci/managed-qualification/README.md)
   on the candidate and qualify a complete recovery set for the new schema.
   Follow the [drain, backup and restore procedure](dotnet11-managed-qualification.md#managed-rollout-and-rollback-procedure)
   before the production migration. Stop if recovery is unproven.
4. Record all three registry digests on each channel before tagging.
   If a tag is absent, retain evidence of absence. Authentication and
   network errors leave the baseline unknown. Resolve them first.

## Check publication and deployment

After authorization, use the [tag workflow](../../.github/workflows/release.yml).
Record the successful run and GitHub prerelease URLs. Check the
[migrator logs](deployment/migration-deployment-strategy.md#release-sequence)
for seed errors even on exit code zero. Download `image-set.json` and
`promotion-ledger.json` from that release.

- Match the version and SHA to the Git tag and require channel `beta`,
  `migrationSucceeded: true` and state `promoted`. Check the ledger's
  `latestBefore` and `latestAfter` against the original stable baseline.
- With Docker authenticated to GHCR, run the following from the directory
  holding the release files. Compare `:<version>` and `:beta` with the
  index digest for each service and `:latest` with the stable baseline.

  ```sh
  jq -r '.images[] | "\(.service) \(.image)@\(.digest)"' image-set.json
  version=$(jq -er '.version' image-set.json)
  for service in admin http webadmin; do
    for tag in "$version" beta latest; do
      docker buildx imagetools inspect "ghcr.io/nickna/conduit-$service:$tag"
    done
  done
  ```

- If publication is incomplete or the stable baseline differs, stop and
  follow [release recovery](ci-validation.md#release-recovery). Rolling
  back tags leaves the database changes in place.
- Deploy all three `image@digest` references together to the isolated beta
  target. Check the running image identities, Admin and Gateway
  `/health/ready`, WebAdmin `/api/health` and **System Info**. Record the
  service versions, SHA, deployment ID and UTC start time.

## Exercise the deployed contracts

Run all four checks on the same image set at the start, every hour and
at the end of the 24-hour window. Record the UTC time and outcome of
each of the 25 rounds for **@nickna** to review.

Use an isolated provider fixture and dedicated test credentials. Configure
only the test aliases on the Gateway key. The probes can trigger charges.
For a paid test follow the [provider test limits](ci-validation.md#net-tests)
and obtain explicit approval first. Keep credentials out of logs and shell
history. Set the Admin credential only for the Admin check.

From the release checkout, use Node 22 and a Python 3.13 virtual environment.
Install the locked clients with `npm ci --prefix tools/openapi` and
`python -m pip install -r tools/openapi/sdk-smoke/requirements.txt`.
Supply the following environment variables to the two Gateway processes.

| Variable | Value |
| --- | --- |
| `CONDUIT_SMOKE_BASE_URL` | Trusted HTTPS Gateway URL ending in `/v1`. Local fixtures can use HTTP loopback. |
| `CONDUIT_SMOKE_API_KEY` | Dedicated virtual key for the controlled routes |
| `CONDUIT_SMOKE_CHAT_MODEL` | Text chat alias supporting streaming and `max_completion_tokens` |
| `CONDUIT_SMOKE_EMBEDDING_MODEL` | Embedding alias |
| `CONDUIT_SMOKE_IMAGE_MODEL` | Image alias supporting JSON with `b64_json` |
| `CONDUIT_SMOKE_IMAGE_STREAM_MODEL` | Image alias supporting SSE and `partial_images` |
| `CONDUIT_SMOKE_SPEECH_MODEL` | Speech alias supporting `alloy` and MP3 |

```sh
python tools/openapi/sdk-smoke/python-beta.py
node tools/openapi/sdk-smoke/node-beta.mjs
```

Each client makes nine requests without SDK retries. Require both exit codes
to be zero and retain all results. Verify model list and retrieval, regular
and streamed chat, embeddings, JSON images, a completed image stream and
speech bytes. Correlate the intentional fingerprint 400 with **zero** provider
calls. Inspect fixture logs for delivery order, usage and charge counts.
Six requests per client can be billable. Do not rerun an ambiguous timeout
until its provider outcome is known.

In WebAdmin, sign in, check **System Info** and exercise **Virtual Keys**.
Follow the [disposable key procedure](../api-guides/admin-contract-migration.md#check-the-beta-with-a-disposable-key)
and run `node tools/openapi/sdk-smoke/admin-beta.mjs` with its separate
environment. Check the paginated list, versioned edit and restoration.
Keep the expected 428 and 412 distinct from unexpected failures.

## Decide whether to proceed

Report the observed UTC interval, sample counts by client and operation,
expected negative tests, unexpected statuses, client exceptions, timeouts,
stream interruptions, readiness failures and billing discrepancies. Compare
probe output with [service telemetry](../monitoring.md). Keep request IDs
and links to redacted evidence. A monitoring gap is missing evidence.

Hold for incomplete coverage, an unexplained failure or a regression.
Record the affected SHA and digests, defect links, owner and next review.
After a fix, identify the new candidate and repeat validation on that set.
After the full window, record the decision from **@nickna** and the supporting
evidence in #1903. If approved, link a separate stable release task or tag.
This procedure ends with the decision and never promotes beta images to `:latest`.
