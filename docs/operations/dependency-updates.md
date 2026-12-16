# Dependency update automation

[Dependabot configuration](../../.github/dependabot.yml) defines the schedule,
package groups, version exclusions and PR limits for NuGet and npm. Check
the comments beside each exclusion before changing it. Keep related packages
compatible and check peer dependencies against the repository's Node runtime.

## Activation and first-batch triage

GitHub reads the configuration from the repository's **default branch (`master`)**.
Version-update PRs also target `master`; `dev` is retired and needs no synchronization.
Merge configuration changes to master to activate them. See
[GitHub's configuration rules](https://docs.github.com/en/code-security/concepts/supply-chain-security/about-the-dependabot-yml-file)
and [target-branch behavior](https://docs.github.com/en/code-security/reference/supply-chain-security/dependabot-options-reference#target-branch).
This configuration does not enable the separate repository setting for Dependabot
security updates; existing required NuGet/npm audits remain in force.

After changing the configuration, verify that new jobs and PRs target master.
Supersede any updates still targeting the retired development branch.

1. Open **Insights → Dependency graph → Dependabot** and check each update job's
   logs. Use **Check for updates** to request the initial batch, or wait for Monday.
   Missing manifests, registry failures or configuration errors require correction;
   an empty PR list alone does not prove success.
2. List the initial PRs with
   `gh pr list --base master --author 'app/dependabot' --json number,title,url,statusCheckRollup`.
   Confirm grouped NuGet updates edit central versions and npm PRs include the
   matching lockfile. Check [API contracts](../api-guides/openapi-maintenance.md) after OpenAPI package changes.
3. Review upstream release notes, package compatibility and security/compatibility
   overrides. Keep coupled packages aligned and preserve the documented patched
   transitive floors. For WebAdmin, follow the
   [lockfile override procedure](npm-lockfile-overrides.md) and verify the installed
   dependency graph, not only the lockfile.
4. Require a successful `CI required` on the current PR revision, including the
   dependency audits, contract generation and applicable packaged/browser proof.
   If a group fails, diagnose the dependency change, separate incompatible updates
   where necessary and record any deferred major upgrade with its reason. Do not
   weaken a validation or security gate to merge a bot update.

## GitHub Actions updates

GitHub Actions updates are reviewed manually.
Dependabot edits workflow pins but does not maintain the repository's reviewed
`scripts/ci/action-versions.json` inventory. A workflow-only SHA update fails the
existing action-pin gate. Keep Actions updates in reviewed maintenance PRs: resolve
upstream tag commits, inspect runtime metadata, update the inventory and all active
workflow references together, then run `pwsh scripts/test/validate-workflows.ps1`
and `node --test scripts/ci/*.test.mjs`. Automated Actions updates should only be
enabled with a companion process that preserves this review and inventory policy.
