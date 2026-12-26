# Managed image rehearsal

Use this check to verify a forward schema upgrade and an API rollback on
the upgraded database. The [CI workflow](../../../.github/workflows/ci.yml)
runs the packaged images on Linux amd64 and arm64 with PostgreSQL 16 and 17.
Images stay on the disposable runners and their loopback registries until
CI archives them. For release and recovery decisions, follow the
[managed rollout guide](../../../docs/operations/dotnet11-managed-qualification.md).

## Check the schema before dispatch

From the repository root with full Git history, run the
[schema check](check-schema.mjs). It needs Node.js and Git only.

```powershell
node scripts/ci/managed-qualification/check-schema.mjs
```

[The schema manifest](schema.json) pins two revisions and the expected
migration history. The check compares the source value of
[ConduitSchemaVersion.Current](../../../Shared/ConduitLLM.Configuration/Data/SchemaVersionProbe.cs)
against the last migration for each role.

- `previousRevision` initializes the database through the end of `previous`.
- The candidate and `fallbackRevision` must both expect the last entry in
  `upgrade`. When adding a migration, update the manifest and select a
  compatible fallback. [Preparation](prepare.sh) requires the previous
  revision to be an ancestor of the fallback and the fallback to be an
  ancestor of the candidate.

**The pinned fallback is for this rehearsal only.** Keep `af26a4e97` in the
branch history. It includes the funding schema, posting trigger and Gateway
admission checks. Its Admin lacks the wallet funding routes. Pause delivery
and admission before a swap, preserve all receipts and resume only on a build
that can verify the wallet and renew admission. Qualify a separate
[production recovery set](../../../docs/api-guides/funding.md) before enrollment.
Never downgrade the database to start an older API.

## Run and inspect CI

Dispatch CI manually on the review branch with `qualify_managed=true`.
Record the run ID, attempt and full commit SHA. The extra steps run inside
both **Packaged application business flows** jobs. Keep these fixtures on
isolated runners. The publisher creates a real debit against the test group.

For each PostgreSQL major, [the runner](rollback.mjs) starts fresh PostgreSQL,
Redis and a synthetic provider. The previous migrator applies 54 migrations.
The candidate migrator must add exactly the eight entries in `upgrade`.
The runner starts fallback, candidate and fallback again with the APIs in
`Wait` mode. Each packaged migrator must preserve the complete history.
The same WebAdmin image restarts on the same origin for all three stages.

Inspect `report.json`, the checkpoints and `cleanup.json` for each database.
Keep the listed inference batch tables empty. Exercise active jobs, storage
and holds separately under [batch rollout](../../../docs/operations/batch-rollout.md).

| Check | Required result |
| --- | --- |
| Normal requests | 3, 4 and 5 completions across the three stages. Usage, request costs, ledger and balances reconcile to `0.00480000` total. Candidate key and mapping changes invalidate Gateway caches. |
| [Cancelled stream](accounting.mjs) | Settle `0.00040000` of known usage. Preserve the unresolved hold, its hash, owner and amount through both swaps. |
| Queued spend | With both APIs stopped, queue a debit, a missing-key control and a separate batch flush request before each swap. Replaying the same debit in a new envelope preserves the original billing hour and one `0.00000100` ledger entry. All three groups drain pending spend on shutdown. |
| [Provider rotation](provider-fixture.cjs) | Eight requests use the original credential, including the cancelled stream. Five use the rotated credential. No credentials are rejected. |
| [Host recovery](hosts.mjs) | Invalid environment settings block startup despite valid file and command-line values. For each candidate API, verify effective settings, one restart after the injected worker failure, a new Prometheus process start time and clean SIGTERM. |

### Diagnose browser failures

[Chromium](webadmin-session.mjs) must render the restored key and read Admin
keys and groups on three visits **per stage**. Keep the offline signed session
on WebAdmin requests. Let the Admin preflight reach the network and require
HTTP 204. The single-use Admin credential succeeds once and replay returns
401 or 403. Inspect `incompleteNavigations` in `webadmin-progress.json` for
unfinished requests, page errors and interception failures. Earlier successes
cannot compensate for a timeout.

The [synthetic workflows](webadmin-workflows.mjs) run separately after the
real browser checks. They cover paged key search, function grants and
revocation, CSV pricing import and [indeterminate video cancellation](webadmin-video.mjs)
after reload.

## Reproduce the image receipts

Keep `managed-rollback-*`, `packaged-application-evidence-*` and
`packaged-image-archives-*` together for both architectures. CI retains them
for 30 days. Run the [verifier](verify_receipts.py) from the repository root
with PowerShell 7, Python 3.11+ and an authenticated GitHub CLI with Actions
read access. Allow several GB for the six ZIPs and a temporary image tar.
Docker is unnecessary.

```powershell
$runId = Read-Host 'Completed manual CI run ID'
$cache = "artifacts/qualification/$runId"
python scripts/ci/managed-qualification/verify_receipts.py $runId `
    --cache $cache --output "$cache/intake.json" `
    --check-tiering disabled --check-admin-tiering disabled --require-scrape --batch-schema
```

The verifier checks live run metadata, including the commit and attempt of
both packaged jobs. It downloads missing `<artifact ID>.zip` files and checks
every ZIP's size and SHA-256 on each run. Save the ZIPs before expiry. Even
cached runs require GitHub metadata. A failure exits nonzero and leaves any
existing `intake.json` untouched.

- Match image archives, layers, registry manifests, running images, Trivy
  reports and patched WebAdmin packages. The verifier retains HIGH findings
  and rejects CRITICAL findings. Both CI image policy steps must pass.
- The two tiering checks verify disabled dynamic PGO in the candidate Gateway
  and Admin images. Check deployment overrides separately. `--require-scrape`
  verifies that `System.Runtime` is enabled and async profiling stays off
  after the first scrape on both candidate hosts.
- Keep `--batch-schema` for the current history, fallback and publisher
  identities. For historical evidence, use the verifier, manifest and flags
  from the recorded revision. For example, the
  [58-migration rehearsal](https://github.com/nickna/Conduit/commit/4f333a6d6886411af1243c46863d04d9b4b26c32)
  used a different fallback.

To test the verifier offline against intact and altered fixtures with Python
assertions disabled, run the [receipt tests](test_verify_receipts.py).

```powershell
python -O scripts/ci/managed-qualification/test_verify_receipts.py
```
