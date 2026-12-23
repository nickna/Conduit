# Review dependency updates

[Dependabot](../../.github/dependabot.yml) checks NuGet at the repository root
and npm in `WebAdmin`, `tools/openapi` and `tools/ci` each Monday. Each job
targets `master` and allows two open version-update PRs. Review the reason
beside each exclusion before changing it. Repository security updates and
the [CI audits](ci-validation.md#find-the-failure-evidence) are separate checks.

## Triage a missing or failed update

1. Check the configuration on `master` and inspect **Insights → Dependency
   graph → Dependabot** for the affected job. Use **Check for updates** after
   a configuration change. Check manifest discovery, registry access, open
   PR limits and group exclusions before concluding there are no updates.
2. Review open PRs and their checks.

   ```sh
   gh pr list --base master --author 'app/dependabot' --json number,title,url,statusCheckRollup
   ```

3. Compare NuGet changes with [central versions](../../Directory.Packages.props)
   and keep coupled packages aligned. For npm, check the matching lockfile,
   peer dependencies, supported Node version and [scoped overrides](npm-lockfile-overrides.md).
   Verify patched transitive dependencies in the resolved graph.
4. Review upstream changes. Recheck [generated contracts](../api-guides/openapi-maintenance.md#maintaining-documentation)
   for OpenAPI updates. If a group fails, isolate incompatible upgrades and
   document deferred majors. Require `CI required` on the current PR revision,
   including audits and the applicable packaged and browser checks.

## GitHub Actions updates

Update Actions manually. Resolve each upstream tag to its commit, review
the action runtime and change the [pin inventory](../../scripts/ci/action-versions.json)
and all active workflow references together. A SHA-only change fails the
pin check. Run the [workflow checks](ci-validation.md#reproduce-a-failed-check)
before requesting review.
