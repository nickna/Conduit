# Verify WebAdmin's scoped npm override

Run the [lockfile check](../../WebAdmin/scripts/check-dependency-overrides.mjs)
from the repository root. It resolves `js-yaml` from each
`@istanbuljs/load-nyc-config` consumer and rejects leftover `sprintf-js`
entries. A stale nested copy can hide a correct root version even after
`npm install --package-lock-only` succeeds.

```powershell
node WebAdmin/scripts/check-dependency-overrides.mjs
```

If it passes, skip the repair and [verify the installation](#verify-the-installation).
To reproduce the stale graph in an isolated fixture, run
[`./scripts/test/reproduce-npm-scoped-override.ps1`](../../scripts/test/reproduce-npm-scoped-override.ps1)
from the repository root.

## Verified refresh for WebAdmin's coverage parser

Only use this repair for the specific stale nested `3.15.2` entry with
`4.3.2` hoisted and pinned in the [manifest](../../WebAdmin/package.json).
Review local changes first. Work in `WebAdmin` in PowerShell 7 with Node 22.
The script checks the graph before removing the single obsolete record.

```powershell
@'
import fs from 'node:fs'
const file = 'package-lock.json'
const manifest = JSON.parse(fs.readFileSync('package.json', 'utf8'))
const lock = JSON.parse(fs.readFileSync(file, 'utf8'))
const loader = '@istanbuljs/load-nyc-config'
const stale = `node_modules/${loader}/node_modules/js-yaml`
if (manifest.overrides?.[loader]?.['js-yaml'] !== '4.3.2' ||
    lock.packages[stale]?.version !== '3.15.2' ||
    lock.packages['node_modules/js-yaml']?.version !== '4.3.2') {
  throw new Error('Unexpected graph. Review before refreshing.')
}
delete lock.packages[stale]
fs.writeFileSync(file, JSON.stringify(lock, null, 2) + '\n')
'@ | node --input-type=module
if ($LASTEXITCODE) { throw 'Stopped before npm refresh' }
npm install --package-lock-only --ignore-scripts --no-audit --no-fund
node scripts/check-dependency-overrides.mjs
git diff -- package-lock.json
```

Stop on any failure. Check that npm pruned the orphaned `argparse` 1,
`sprintf-js` and `esprima` dependencies. Investigate unrelated version or
integrity changes before proceeding. Avoid regenerating the whole lockfile.

## Verify the installation

In a disposable WebAdmin checkout, run the following from `WebAdmin`.
`npm ci` replaces the installed dependencies. The installed check resolves
the parser from the coverage loader and the tests exercise YAML and JSON.

```powershell
npm ci --ignore-scripts --no-audit --no-fund
npm run check:dependency-overrides
npm ls js-yaml --all
node --test scripts/coverage-config.test.mjs scripts/dependency-overrides.test.mjs
```

Before committing, run the [WebAdmin checks](../../WebAdmin/README.md) with
a normal clean install, including lint, types, API boundaries, hygiene and
Jest coverage. Check all three npm audits in [CI](../../.github/workflows/ci.yml).
