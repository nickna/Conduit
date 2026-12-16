import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, statSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';

function run(script, cwd) {
  const result = spawnSync('pwsh', ['-NoProfile', '-NonInteractive', '-Command',
    "$ErrorActionPreference = 'Stop'\n" + script], { cwd, encoding: 'utf8', timeout: 30_000 });
  assert.ifError(result.error);
  assert.equal(result.status, 0, result.stderr);
  return result.stdout.trim();
}

function fixture(t) {
  const root = mkdtempSync(join(tmpdir(), 'conduit-local-'));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  mkdirSync(join(root, 'scripts/dev'), { recursive: true });
  for (const path of ['.env.example', 'scripts/dev.ps1', 'scripts/dev/init-env.ps1',
    'scripts/dev/create-test-virtual-key.ps1']) copyFileSync(path, join(root, path));
  return root;
}

test('local setup creates distinct secrets once and preserves existing settings', t => {
  const root = fixture(t);
  const output = run('./scripts/dev/init-env.ps1', root);
  const path = join(root, '.env');
  const initial = readFileSync(path, 'utf8');
  const secrets = [...initial.matchAll(/^CONDUIT_(?:API_TO_API_BACKEND_AUTH_KEY|GRAFANA_ADMIN_PASSWORD)=(.+)$/gm)]
    .map(match => match[1]);
  assert.equal(new Set(secrets).size, 2);
  assert.ok(secrets.every(value => Buffer.from(value, 'base64').length === 32 && !output.includes(value)));
  if (process.platform !== 'win32') assert.equal(statSync(path).mode & 0o077, 0);
  run('./scripts/dev/init-env.ps1', root);
  assert.ok(readFileSync(path, 'utf8') === initial);
});

test('a failed chmod leaves no partial .env and setup can retry', { skip: process.platform === 'win32' }, t => {
  const root = fixture(t);
  run(`
    function chmod { $global:LASTEXITCODE = 1 }
    try { ./scripts/dev/init-env.ps1 }
    catch { if ($_.Exception.Message -eq 'Failed to restrict access to .env.') { exit 0 }; throw }
    throw 'Expected setup failure'
  `, root);
  assert.equal(existsSync(join(root, '.env')), false);
  run('./scripts/dev/init-env.ps1', root);
  assert.ok(statSync(join(root, '.env')).size > 0);
});

// Exercise lifecycle commands without touching a daemon, user volumes or a live Admin API.
const compose = `
function docker {
    if (($args[0..4] -join ' ') -ne 'compose -f docker-compose.yml -f docker-compose.dev.yml') {
        throw 'Unexpected Docker command'
    }
    $global:LASTEXITCODE = 0
    Write-Host ($args[5..($args.Length - 1)] -join ' ')
}
`;

test('development startup resets volumes only for an explicit clean after a successful build', t => {
  const root = fixture(t);
  const dev = flags => run(compose + './scripts/dev.ps1 ' + flags, root);
  const normal = dev('');
  assert.doesNotMatch(normal, /down|--volumes/);
  assert.match(normal, /up -d --wait .*watch --no-up webadmin/s);
  const reset = dev('-Clean -NoWatch');
  assert.match(reset, /build\r?\ndown --volumes --remove-orphans\r?\nup -d --wait/);
  assert.doesNotMatch(reset, /watch/);
  assert.equal(dev('-Down'), 'down --remove-orphans');
  assert.equal(dev('-Status'), 'ps --all');
  assert.equal(dev('-Logs -LogService core'), 'logs --follow api');
});

test('a build error stops a reset before volumes are removed', t => {
  const output = run(`
    function docker {
        Write-Host $args[5]
        $global:LASTEXITCODE = if ($args[5] -eq 'build') { 1 } else { 0 }
    }
    try { ./scripts/dev.ps1 -Clean -NoWatch }
    catch { if ($_.Exception.Message -like '*build failed*') { exit 0 }; throw }
    throw 'Expected failure'
  `, fixture(t));
  assert.equal(output.replaceAll('\r', ''), 'config\nbuild');
});

test('local test key creation resolves the generated Compose secret and returns only the key', t => {
  const root = fixture(t);
  for (const path of ['docker-compose.yml', 'docker-compose.dev.yml']) copyFileSync(path, join(root, path));
  run('./scripts/dev/init-env.ps1', root);
  const output = run(`
    $env:CONDUIT_API_TO_API_BACKEND_AUTH_KEY = $null
    $expected = (Select-String -LiteralPath .env -Pattern '^CONDUIT_API_TO_API_BACKEND_AUTH_KEY=(.+)$').Matches.Groups[1].Value
    function Invoke-RestMethod {
        param($Uri, $Headers, $Body, $Method)
        $data = $Body | ConvertFrom-Json
        if ($Uri -ne 'http://localhost:5002/v1/admin/virtual-keys' -or $Method -ne 'Post' -or
            $Headers['X-Master-Key'] -cne $expected -or $data.virtualKeyGroupId -ne 7 -or
            $data.keyName -ne 'Example' -or [DateTime]$data.expiresAt -lt [DateTime]::UtcNow.AddHours(23)) {
            throw 'Invalid key request'
        }
        @{ virtualKey = 'fixture-result' }
    }
    ./scripts/dev/create-test-virtual-key.ps1 -GroupId 7 -KeyName Example
  `, root);
  assert.equal(output, 'fixture-result');
});
