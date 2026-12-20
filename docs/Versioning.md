# Versions and releases

Conduit uses [Semantic Versioning](https://semver.org/). Increment the major
version for an incompatible change, the minor version for a compatible feature,
or the patch version for a compatible fix.

## Release channels

The [release workflow](../.github/workflows/release.yml) derives image tags
from the Git tag. A push to `master` runs CI without publishing a release.

| Example Git tag | Immutable image tag | Moving channel |
| --- | --- | --- |
| `v3.1.0` | `:3.1.0` | `:latest` |
| `v3.2.0-beta.1` | `:3.2.0-beta.1` | `:beta` |

Any valid prerelease suffix selects the beta channel. The
[tag validator](../scripts/ci/release-policy.mjs) rejects build metadata
(`+...`) because the Git version must also work as a Docker tag.

## Prepare a release

1. Update the .NET version properties in [Directory.Build.props](../Directory.Build.props)
   and merge the source and version changes into `master`. Set `Version` to the
   complete version without the leading `v`, including any prerelease suffix.
   Keep `AssemblyVersion` and `FileVersion` numeric.
2. Wait for **CI required** to pass on the master push for the exact commit.
   The [release check](../scripts/ci/validate-release.mjs) verifies that the
   tagged commit is on master and has a successful run.
3. **Before pushing a tag, including a beta**, verify the target database,
   migration history, drain plan and schema-compatible recovery set. The
   [migrator](operations/deployment/migration-deployment-strategy.md) runs
   against the production environment's database before image promotion.
   Older API instances can lose readiness even if `:latest` stays unchanged.
4. Push the matching version tag. The workflow tests candidate images,
   runs the migrator and promotes the managed images. NativeAOT builds stay on the
   [canary path](operations/native-aot-canary.md).
5. Deploy the three digests from the successful GitHub Release's `image-set.json`
   together. Channel tags can change at different times. If promotion stops
   partway through, follow [release recovery](operations/ci-validation.md#release-recovery).

In WebAdmin, open [System Info](../WebAdmin/src/app/system-info/page.tsx)
to compare the running versions and commits with the release you deployed.

## API contract reset

Review the [Gateway](api-guides/gateway-contract-migration.md) and
[Admin](api-guides/admin-contract-migration.md) changes with consumers.
Follow the [beta validation procedure](operations/contract-beta.md) before
deciding whether to cut a separate stable release.
