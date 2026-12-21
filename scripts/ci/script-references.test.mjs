import assert from 'node:assert/strict';
import { globSync, readFileSync, statSync } from 'node:fs';
import { posix } from 'node:path';
import { test } from 'node:test';

const contributorGuides = [
  'AGENTS.md', 'README.md', '.github/workflows/README.md', 'docs/**/*.md',
  'scripts/README.md', 'scripts/migrations/README.md', 'Services/*/README.md',
  'Shared/*/README*.md', 'Shared/ConduitLLM.Configuration/*/README.md',
  'Tests/README.md', 'Tests/*/README*.md', 'WebAdmin/README.md', 'WebAdmin/docs/*.md',
];

test('guides, hooks, builds, CI and script imports reference existing files', () => {
  const sources = globSync([
    ...contributorGuides, '*.md', 'scripts/**/*.md', '.husky/*', '.github/workflows/*',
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

test('coding assistants share one root guide linked from both contributor entry points', () => {
  const guides = globSync(['**/{AGENTS,CLAUDE,GEMINI}.md', '.github/copilot-instructions.md'], {
    exclude: ['**/node_modules/**', '**/bin/**', '**/obj/**', '**/.git/**', '**/artifacts/**', '**/.next/**'],
  });
  assert.deepEqual(guides, ['AGENTS.md'], 'Keep assistant instructions in the root AGENTS.md');
  assert.match(readFileSync('README.md', 'utf8'), /\]\(AGENTS\.md\)/);
  assert.match(readFileSync('docs/README.md', 'utf8'), /\]\(\.\.\/AGENTS\.md\)/);
  const guide = readFileSync('AGENTS.md', 'utf8');
  assert.match(guide, /\]\(Tests\/README\.md\)/);
  assert.match(guide, /\]\(docs\/api-guides\/agentic-workflows\.md\)/);
});

test('WebAdmin documents each API handler in its route guide', () => {
  const guide = readFileSync('WebAdmin/docs/API_ROUTE_STANDARD.md', 'utf8');
  const links = [...guide.matchAll(/\]\(\.\.\/(src\/app\/api\/[^)]+\/route\.ts)\)/g)]
    .map(([, path]) => decodeURIComponent(path));
  const handlers = globSync('src/app/api/**/route.ts', { cwd: 'WebAdmin' })
    .map(path => path.replaceAll('\\', '/'));
  assert.deepEqual(links.sort(), handlers.sort());
});

test('contributor guides point to current files, projects and npm scripts', () => {
  const packages = new Map(['WebAdmin', 'tools/openapi', 'tools/ci'].map(directory =>
    [directory, JSON.parse(readFileSync(`${directory}/package.json`, 'utf8')).scripts ?? {}]));
  const missing = new Set();
  for (const file of globSync(contributorGuides)) {
    const text = readFileSync(file, 'utf8');
    const source = file.replaceAll('\\', '/');
    // Decisions and migration histories may need to name what they replaced.
    if (!source.startsWith('docs/decisions/') && !source.endsWith('-migration.md')) {
      assert.doesNotMatch(text, /\b(?:RabbitMQ|MassTransit|getServerCoreClient|handleSDKError)\b/i,
        `${source} refers to a retired backend or WebAdmin helper`);
    }
    for (const [, link] of text.matchAll(/\]\(([^#\s)]+)(?:#[^)]*)?\)/g)) {
      if (/^[a-z]+:|^\/\//i.test(link)) continue;
      const path = posix.join(posix.dirname(source), decodeURIComponent(link));
      if (path.startsWith('../') || !statSync(path, { throwIfNoEntry: false })) missing.add(`${source} -> ${path}`);
    }
    // These guides run dotnet from the repository root, with a file or a project directory.
    for (const [, path] of text.matchAll(/\bdotnet (?:build|test|restore|run --project) ([\w.][\w./-]*)/g)) {
      const target = statSync(path, { throwIfNoEntry: false });
      if (target?.isFile() && /\.(csproj|slnx)$/.test(path)) continue;
      if (target?.isDirectory() && globSync(`${path}/*.csproj`).length === 1) continue;
      missing.add(`${source} -> ${path}`);
    }
    // The contract and override runbooks run npm inside the owning package.
    let cwd = source.startsWith('WebAdmin/') ? 'WebAdmin' : '.';
    if (source === 'docs/api-guides/openapi-maintenance.md') cwd = 'tools/openapi';
    if (source === 'docs/operations/npm-lockfile-overrides.md') cwd = 'WebAdmin';
    const npm = /\bnpm (?:--prefix ([\w./-]+) )?(run [\w:-]+|test|ci)\b(?: --prefix ([\w./-]+))?/g;
    for (const [, prefix, command, suffix] of text.matchAll(npm)) {
      const directory = prefix ?? suffix ?? cwd;
      const name = command.replace(/^run /, '');
      if (!packages.has(directory)) missing.add(`${source} -> unknown npm directory ${directory}`);
      else if (command !== 'ci' && !Object.hasOwn(packages.get(directory), name)) {
        missing.add(`${source} -> ${directory}/package.json has no ${name} script`);
      }
    }
  }
  assert.equal(missing.size, 0, [...missing].join('\n'));
});
