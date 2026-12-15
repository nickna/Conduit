# Refreshing scoped npm overrides

A successful `npm install --package-lock-only` can leave a stale nested
dependency in place. Check the version resolved by the consumer using the
[override check](../../WebAdmin/scripts/check-dependency-overrides.mjs).
To reproduce the issue in an isolated fixture, run
[`pwsh scripts/test/reproduce-npm-scoped-override.ps1`](../../scripts/test/reproduce-npm-scoped-override.ps1)
from the repository root.

## Verified refresh for WebAdmin's coverage parser

The repository's scoped override is already applied. Use this procedure only when
reapplying it to a stale lockfile, and review the resulting diff. Do not regenerate
the entire lockfile: unrelated dependencies must retain their versions and integrity.

From `WebAdmin`, first run the lockfile check to demonstrate the inconsistency:

```powershell
node scripts/check-dependency-overrides.mjs
```

Invalidate only the known obsolete nested parser record. The command refuses to
modify a different version or a lockfile lacking the maintained hoisted parser:

```powershell
node --input-type=module -e 'import fs from "node:fs"; const file="package-lock.json"; const lock=JSON.parse(fs.readFileSync(file,"utf8")); const stale="node_modules/@istanbuljs/load-nyc-config/node_modules/js-yaml"; if(lock.packages[stale]?.version!=="3.15.2" || lock.packages["node_modules/js-yaml"]?.version!=="4.3.2") throw new Error("Unexpected graph; review before refreshing"); delete lock.packages[stale]; fs.writeFileSync(file,JSON.stringify(lock,null,2)+"\n");'
npm install --package-lock-only --ignore-scripts --no-audit --no-fund
node scripts/check-dependency-overrides.mjs
npm ci --ignore-scripts --no-audit --no-fund
npm run check:dependency-overrides
npm ls js-yaml --all
node --test scripts/coverage-config.test.mjs scripts/dependency-overrides.test.mjs
```

npm reconciles the missing node against the override and prunes the orphaned
argparse 1 / sprintf-js / esprima branch. The check resolves js-yaml from every
locked coverage loader's own ancestors, so a correct hoisted copy cannot conceal
a stale nested one. It also rejects leftover sprintf-js records. The installed
check resolves the actual parser from the loader after clean `npm ci`; the loader
fixtures exercise YAML and JSON configuration behavior.

Run WebAdmin lint, type checks, API boundary checks, hygiene and full Jest coverage,
then all three npm audits (`WebAdmin`, `tools/openapi`, `tools/ci`) before committing.
A successful lockfile-only command or a correct root parser version is insufficient
evidence that the scoped override took effect. CI checks the lockfile before audits
and the installed consumer in WebAdmin correctness.
