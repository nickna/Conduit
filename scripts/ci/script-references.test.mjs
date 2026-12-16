import assert from 'node:assert/strict';
import { globSync, readFileSync, statSync } from 'node:fs';
import { posix } from 'node:path';
import { test } from 'node:test';

test('guides, hooks, builds, CI and script imports reference existing files', () => {
  const sources = globSync([
    '*.md', 'docs/**/*.md', 'scripts/**/*.md', 'WebAdmin/README.md', 'Services/*/README.md',
    'Tests/README.md', 'Tests/*/README.md', '.husky/*', '.github/workflows/*',
    '.github/actions/*/action.y*ml', 'Services/*/Dockerfile*', 'WebAdmin/Dockerfile*',
    'Directory.Build.*', '{Services,Shared,Tests,tools}/**/*.{csproj,targets,props}',
    'scripts/**/*.{ps1,mjs,cjs,js,py}',
  ], {
    exclude: ['**/bin/**', '**/obj/**', '**/node_modules/**'],
  });
  const isFile = path => statSync(path, { throwIfNoEntry: false })?.isFile();
  // Match literal repository paths, including relative Markdown links, but skip globs and variables.
  const reference = /(?<![\w/-])(?:\.\.?\/)*(scripts\/[\w./-]+\.(?:ps1|psm1|[cm]?js|py|cs|sh|sql|targets|props))\b/g;
  const imports = {
    js: /(?:\bfrom\s+|\bimport\s*\(?)['"](\.\.?\/[\w./-]+\.[cm]?js)['"]/g,
    ps1: /(?:Join-Path\s+\$PSScriptRoot\s+['"]|\$PSScriptRoot\/)([\w./-]+\.(?:ps1|psm1|py))['"]/gi,
    py: /\.with_name\(['"]([\w.-]+\.py)['"]\)/g,
  };
  const missing = new Set();
  for (const source of sources) {
    if (!isFile(source)) continue;
    const text = readFileSync(source, 'utf8').replaceAll('\\', '/');
    for (const [, path] of text.matchAll(reference)) {
      // WebAdmin jobs and instructions also use scripts/<name>.mjs from inside WebAdmin.
      if (/^scripts\/[^/]+\.mjs$/.test(path) && isFile(`WebAdmin/${path}`)) continue;
      if (!isFile(path)) missing.add(`${source} -> ${path}`);
    }
    const normalized = source.replaceAll('\\', '/');
    const extension = posix.extname(normalized).slice(1);
    const relative = imports[extension.endsWith('js') ? 'js' : extension];
    if (!normalized.startsWith('scripts/') || !relative) continue;
    // PowerShell here-strings can contain stand-alone fixtures with their own script roots.
    const code = extension === 'ps1' ? text.replace(/@(['"])[ \t]*\r?\n[\s\S]*?^\1@/gm, '') : text;
    for (const [, name] of code.matchAll(relative)) {
      const path = posix.join(posix.dirname(normalized), name);
      if (path.startsWith('scripts/') && !isFile(path)) missing.add(`${source} -> ${path}`);
    }
  }
  assert.equal(missing.size, 0, [...missing].join('\n'));
});
