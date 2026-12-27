# Versions and releases

A push to `master` runs CI. Pushing a matching `v*` tag starts the
[release workflow](../.github/workflows/release.yml). **Even a beta tag
requires a private production migration and signed receipt before image promotion.** An older
API can lose readiness while the stable images still point to the previous
release.

## Release channels

Choose a [semantic version](https://semver.org/) for the change. Increment
the major version for an incompatible change, the minor version for a
compatible feature or the patch version for a compatible fix.

| Git tag example | Version tag on each managed image | Moving channel |
| --- | --- | --- |
| `v3.1.0-beta.1` | `:3.1.0-beta.1` | `:beta` |
| `v3.1.0` | `:3.1.0` | `:latest` |

The [tag policy](../scripts/ci/release-policy.mjs) sends every prerelease
suffix, including `rc.1`, to `:beta`. It rejects build metadata (`+...`).
[Promotion](../scripts/ci/image-promotion.mjs) refuses to overwrite a version
tag with a different digest or move a channel to an older version. NativeAOT
images follow a separate [canary procedure](operations/native-aot-canary.md).

## Prepare a release

1. Set `Version` in [Directory.Build.props](../Directory.Build.props) to the
   complete version without the leading `v`. Include the prerelease suffix
   when applicable. Keep `AssemblyVersion` and `FileVersion` numeric. Merge
   the version and source changes into `master` and record the full commit SHA.
2. Check the [latest CI push run](../scripts/ci/validate-release.mjs) on
   `master` for that exact SHA. From a checkout of the intended release
   commit, use the following read-only commands.

   ```powershell
   $sha = git rev-parse HEAD
   gh run list --repo nickna/Conduit --workflow ci.yml --branch master --event push --commit $sha --limit 1 --json databaseId,attempt,headSha,status,conclusion,url
   ```

   Open the returned URL. Require a successful run and a single successful
   **CI required** job in that attempt. A PR check or manual run cannot
   satisfy the tag workflow. Stop if the matching push is missing or pending.
3. Verify the [target database and migration history](operations/deployment/migration-deployment-strategy.md).
   Complete the [pre-migration steps](operations/dotnet11-managed-qualification.md#managed-rollout-and-rollback-procedure),
   including tested recovery images, backups and draining work. Confirm the
   recovery set can serve the upgraded schema. Arrange the private operator
   and temporary [production grant](operations/deployment/operator-migration.md).
4. Once authorized, push the matching Git tag for the verified commit.
   The workflow tests candidates, checks the channel and waits while the
   operator runs the tested Admin migrator privately. After verifying the
   signed receipt it promotes the image set and creates the GitHub Release. If a step fails,
   preserve the promotion ledger and follow [release recovery](operations/ci-validation.md#release-recovery).

## Verify a deployment

Use the successful release's `image-set.json`. Check its `version`, `sha` and
`channel` against the intended release. Deploy the three `image@digest`
references together. The `admin`, `http` (Gateway) and `webadmin` channel
tags can change at different times.

Check [readiness](monitoring.md#health-endpoints) and compare the versions
and commit prefixes in WebAdmin's [System Info](../WebAdmin/src/app/system-info/page.tsx)
with the release. Use the deployment's running image digests to verify the
exact artifacts.

## API contract reset

Share the [Gateway](api-guides/gateway-contract-migration.md) and
[Admin](api-guides/admin-contract-migration.md) migration guides with consumers.
Follow the [beta validation procedure](operations/contract-beta.md) on one
deployed image set. A stable release requires a separate decision and tag.
