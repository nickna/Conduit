import assert from 'node:assert/strict';
import { globSync, readFileSync, statSync } from 'node:fs';
import { test } from 'node:test';

test('developer guides, hooks and CI reference existing scripts', () => {
  const sources = globSync([
    '*.md', 'docs/**/*.md', 'scripts/**/*.md', 'WebAdmin/README.md', 'Services/*/README.md',
    'Tests/README.md', 'Tests/*/README.md', '.husky/*', '.github/workflows/*',
    '.github/actions/*/action.y*ml', 'scripts/ci/container-smoke.mjs',
  ]);
  const isFile = path => statSync(path, { throwIfNoEntry: false })?.isFile();
  // Match literal repository paths, including relative Markdown links, but skip globs and variables.
  const reference = /(?<![\w/-])(?:\.\.?\/)*(scripts\/[\w./-]+\.(?:ps1|psm1|[cm]?js|py|cs|sh|sql))\b/g;
  const missing = new Set();
  for (const source of sources) {
    if (!isFile(source)) continue;
    const text = readFileSync(source, 'utf8').replaceAll('\\', '/');
    for (const [, path] of text.matchAll(reference)) {
      // WebAdmin jobs and instructions also use scripts/<name>.mjs from inside WebAdmin.
      if (/^scripts\/[^/]+\.mjs$/.test(path) && isFile(`WebAdmin/${path}`)) continue;
      if (!isFile(path)) missing.add(`${source} -> ${path}`);
    }
  }
  assert.equal(missing.size, 0, [...missing].join('\n'));
});
