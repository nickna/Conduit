import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, statSync, writeFileSync } from 'node:fs';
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
  mkdirSync(join(root, 'scripts'));
  for (const path of ['.env.example', 'scripts/dev.ps1']) copyFileSync(path, join(root, path));
  return root;
}

test('local setup creates distinct secrets once and preserves existing settings', t => {
  const root = fixture(t);
  const output = run("function docker { throw 'Unexpected Docker call' }\n./scripts/dev.ps1 -InitOnly", root);
  const path = join(root, '.env');
  const initial = readFileSync(path, 'utf8');
  const secrets = [...initial.matchAll(/^CONDUIT_(?:API_TO_API_BACKEND_AUTH_KEY|GRAFANA_ADMIN_PASSWORD|ADMIN_METRICS_KEY)=(.+)$/gm)]
    .map(match => match[1]);
  assert.equal(new Set(secrets).size, 3);
  assert.ok(secrets.every(value => Buffer.from(value, 'base64').length === 32 && !output.includes(value)));
  if (process.platform !== 'win32') assert.equal(statSync(path).mode & 0o077, 0);
  run('./scripts/dev.ps1 -InitOnly', root);
  assert.ok(readFileSync(path, 'utf8') === initial);
});

test('a concurrent .env wins and setup removes only its own temporary file', t => {
  const root = fixture(t);
  const path = join(root, '.env');
  writeFileSync(path, 'LOCAL_VALUE=42', { flag: 'wx' });
  const before = readdirSync(root);
  run(`
    # Simulate a competing setup that wins after the initial existence check.
    function Test-Path { $false }
    try { ./scripts/dev.ps1 -InitOnly }
    catch [IO.IOException] { exit 0 }
    throw 'Expected a no-overwrite move failure'
  `, root);
  assert.equal(readFileSync(path, 'utf8'), 'LOCAL_VALUE=42');
  assert.deepEqual(readdirSync(root), before);
});

test('Unix setup creates a private .env without a separate chmod', { skip: process.platform === 'win32' }, t => {
  const root = fixture(t);
  run(`
    function chmod { throw 'Expected permissions to be set at creation' }
    ./scripts/dev.ps1 -InitOnly
  `, root);
  assert.equal(statSync(join(root, '.env')).mode & 0o777, 0o600);
});

// Exercise lifecycle commands without touching a daemon, user volumes or a live Admin API.
const compose = `
function docker {
    if ($args[0] -eq 'version') { $global:LASTEXITCODE = 0; return '28.0.0' }
    if (($args[0..4] -join ' ') -ne 'compose -f docker-compose.yml -f docker-compose.dev.yml') {
        throw 'Unexpected Docker command'
    }
    if ($args[5] -eq 'config' -and !(Test-Path -LiteralPath .env -PathType Leaf)) {
        throw 'Missing .env at Compose validation'
    }
    $global:LASTEXITCODE = 0
    Write-Host ($args[5..($args.Length - 1)] -join ' ')
}
`;

test('WebAdmin startup can retry after invalid setup', t => {
  const root = fixture(t);
  const template = join(root, '.env.example');
  writeFileSync(template, 'MISSING_SECRETS=1');
  run(`
    function docker { throw 'Docker called before setup completed' }
    try { ./scripts/dev.ps1 -WebAdmin -NoWatch }
    catch { if ($_.Exception.Message -like 'Expected one * assignment in .env.example.') { exit 0 }; throw }
    throw 'Expected setup failure'
  `, root);
  const env = join(root, '.env');
  assert.throws(() => readFileSync(env), { code: 'ENOENT' });
  copyFileSync('.env.example', template);
  assert.match(run(compose + './scripts/dev.ps1 -WebAdmin -NoWatch', root), /build webadmin/);
  assert.ok(readFileSync(env, 'utf8').length > 0);
});

test('startup preserves customized settings byte for byte', t => {
  const root = fixture(t);
  const env = join(root, '.env');
  const custom = '# local settings\r\nLOCAL_VALUE=42';
  writeFileSync(env, custom, { flag: 'wx' });
  run(compose + './scripts/dev.ps1 -NoWatch', root);
  assert.equal(readFileSync(env, 'utf8'), custom);
});

test('management and invalid commands never bootstrap a checkout', t => {
  const root = fixture(t);
  const output = run(compose + `
    function Invoke-RestMethod { throw 'Unexpected Admin request' }
    ./scripts/dev.ps1 -Down
    ./scripts/dev.ps1 -Status
    ./scripts/dev.ps1 -Logs -LogService core
    foreach ($invalid in @(
      { ./scripts/dev.ps1 -Clean -InitOnly },
      { ./scripts/dev.ps1 -Down -NewTestKey -GroupId 1 },
      { ./scripts/dev.ps1 -NewTestKey -GroupId 0 }
    )) {
      try { & $invalid; throw 'Expected incompatible parameters to fail' }
      catch [System.Management.Automation.ParameterBindingException] {}
    }
    ./scripts/dev.ps1 -NewTestKey:$false -GroupId 1
    ./scripts/dev.ps1 -InitOnly:$false
  `, root);
  assert.equal(output.replaceAll('\r', ''), 'down --remove-orphans\nps --all\nlogs --follow api');
  assert.equal(existsSync(join(root, '.env')), false);
});

test('development startup resets volumes only for an explicit clean after a successful build', t => {
  const root = fixture(t);
  const dev = flags => run(compose + './scripts/dev.ps1 ' + flags, root);
  const normal = dev('');
  assert.match(normal, /Created \.env .*config --quiet/s);
  assert.doesNotMatch(normal, /down|--volumes/);
  assert.match(normal, /up -d --wait .*watch --no-up webadmin/s);
  const reset = dev('-Clean -NoWatch');
  assert.match(reset, /build\r?\ndown --volumes --remove-orphans\r?\nup -d --wait/);
  assert.doesNotMatch(reset, /watch/);
});

test('startup requires a known Docker Engine 28+ before building or resetting', t => {
  run(`
    function docker {
        if (($args -join ' ') -ne 'version --format {{.Server.Version}}') { throw 'Unexpected Compose call' }
        $global:LASTEXITCODE = 0
        return $server
    }
    foreach ($server in '27.5.1', 'unknown', '') {
        try { ./scripts/dev.ps1 -Clean -NoWatch }
        catch { if ($_.Exception.Message -like '*Docker Engine 28.0.0*') { continue }; throw }
        throw 'Expected version check failure'
    }
    exit 0
  `, fixture(t));
});

test('a build error stops a reset before volumes are removed', t => {
  const output = run(`
    function docker {
        if ($args[0] -eq 'version') { $global:LASTEXITCODE = 0; return '29.1.0' }
        Write-Host $args[5]
        $global:LASTEXITCODE = if ($args[5] -eq 'build') { 1 } else { 0 }
    }
    try { ./scripts/dev.ps1 -Clean -NoWatch }
    catch { if ($_.Exception.Message -like '*build failed*') { exit 0 }; throw }
    throw 'Expected failure'
  `, fixture(t));
  assert.match(output.replaceAll('\r', ''), /\nconfig\nbuild$/);
  assert.doesNotMatch(output, /down|volumes/);
});

test('a shell credential allows explicit key creation without setting up Docker or .env', t => {
  const root = fixture(t);
  const output = run(`
    function docker { throw 'Unexpected Docker call' }
    $env:CONDUIT_API_TO_API_BACKEND_AUTH_KEY = 'local-credential'
    function Invoke-RestMethod {
        param($Headers, $Body, $MaximumRedirection, $NoProxy)
        $data = $Body | ConvertFrom-Json
        if ($Headers['X-Master-Key'] -cne 'local-credential' -or $data.keyName -ne 'Local test key' -or
            $MaximumRedirection -ne 0 -or !$NoProxy) { throw 'Invalid request' }
        @{ virtualKey = 'test-result' }
    }
    ./scripts/dev.ps1 -NewTestKey -GroupId 1
  `, root);
  assert.equal(output, 'test-result');
  assert.equal(existsSync(join(root, '.env')), false);
});

test('local test key creation resolves the generated Compose secret and returns only the key', t => {
  const root = fixture(t);
  for (const path of ['docker-compose.yml', 'docker-compose.dev.yml']) copyFileSync(path, join(root, path));
  run('./scripts/dev.ps1 -InitOnly', root);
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
    ./scripts/dev.ps1 -NewTestKey -GroupId 7 -KeyName Example
  `, root);
  assert.equal(output, 'fixture-result');
});
