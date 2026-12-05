import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

import { verifyHosts } from './hosts.mjs';
import { cancelAfterUsage, verifyHold, verifyQueue } from './accounting.mjs';
import { createWebAdminQualification } from './webadmin-session.mjs';

const root = dirname(fileURLToPath(import.meta.url));
const baseline = 'fixed-911';
const candidate = 'candidate';
const postgresRef = process.argv[2];
assert.match(postgresRef, /^postgres:(16|17)$/);
const id = `conduit-phase2-1766-${baseline}-${Date.now()}`;
const owner = id;
const output = resolve('artifacts/managed-qualification', postgresRef.split(':')[1], id);
mkdirSync(output, { recursive: true });
const save = (name, value) => writeFileSync(join(output, name), JSON.stringify(value, null, 2) + '\n');
const docker = (args) =>
  execFileSync(process.platform === 'win32' ? 'docker.exe' : 'docker', args, {
    stdio: ['ignore', 'pipe', 'pipe'],
    encoding: 'utf8',
    timeout: 240_000,
    maxBuffer: 16 * 1024 * 1024,
  }).trim();
const inspect = (name) => JSON.parse(docker(['inspect', name]))[0];
const image = (ref) => JSON.parse(docker(['image', 'inspect', ref]))[0];
const hash = (value) => createHash('sha256').update(value).digest('hex');
const containers = [];
const report = {
  schemaVersion: 1,
  status: 'running',
  rollbackExercised: false,
  startedAtUtc: new Date().toISOString(),
  baseline,
  candidate,
  output,
  owner,
  production: false,
  checks: [],
  stages: [],
  executedRequests: [],
  fixtureImages: {},
  candidateRevision: process.env.GITHUB_SHA,
  fallbackRevision: '911d7b6bbe54b4a6b77058b75ee2a86bc2d59097',
};
let network;
let successfulRequests = 0;
const master = 'phase2-isolated-master-32-bytes-only';
const env = {
  DATABASE_URL: 'postgresql://phase2:phase2-owned-only@postgres:5432/phase2_rollback',
  REDIS_URL: 'redis://redis:6379/2',
  CONDUIT_API_TO_API_BACKEND_AUTH_KEY: master,
  CONDUIT_MIGRATION_MODE: 'Wait',
  CONDUIT_ENABLE_HTTPS_REDIRECTION: 'false',
  BatchSpending__FlushIntervalSeconds: '1',
  ConduitLLM__Messaging__Backend: 'Wolverine',
  ConduitLLM__Messaging__Wolverine__Transport: 'Postgresql',
  ConduitLLM__Messaging__Wolverine__AutoProvision: 'false',
};
const webadminQualification = createWebAdminQualification({ output, report });
function check(name, condition, details) {
  assert.ok(condition, name);
  report.checks.push({ name, details });
  save('report-progress.json', report);
  console.log(`PASS ${name}`);
}
async function until(name, action, timeout = 90_000) {
  const deadline = Date.now() + timeout;
  let last;
  while (Date.now() < deadline) {
    try {
      const result = await action();
      if (result) return result;
    } catch (error) {
      last = error;
    }
    await new Promise((r) => setTimeout(r, 500));
  }
  throw new Error(`${name}: ${last?.message ?? 'condition not satisfied'}`);
}
function start(role, ref, port, extraEnv = {}, extraArgs = [], command = [], fixedHostPort = '') {
  const name = `${id}-${role}`;
  const containerId = docker([
    'run',
    '--detach',
    '--name',
    name,
    '--network',
    id,
    '--network-alias',
    role,
    '--label',
    `conduit.phase2.owner=${owner}`,
    '--cpus',
    role === 'admin' || role === 'gateway' ? '2' : '1',
    '--memory',
    role === 'admin' || role === 'gateway' ? '1536m' : '768m',
    ...(port ? ['--publish', `127.0.0.1:${fixedHostPort}:${port}`] : []),
    ...Object.entries(extraEnv).flatMap(([k, v]) => ['--env', `${k}=${v}`]),
    ...extraArgs,
    ref,
    ...command,
  ]);
  const config = inspect(containerId);
  assert.equal(config.Config.Labels['conduit.phase2.owner'], owner);
  const record = {
    id: containerId,
    name,
    role,
    imageId: config.Image,
    created: config.Created,
    mounts: config.Mounts.map((m) => ({ type: m.Type, name: m.Name, destination: m.Destination })),
  };
  containers.push(record);
  save('owned-containers.json', containers);
  assert.equal(config.Image, ref);
  const url = port ? `http://127.0.0.1:${config.NetworkSettings.Ports[`${port}/tcp`][0].HostPort}` : undefined;
  return { ...record, url };
}
function attached(role, argumentsAfterCreate) {
  const name = `${id}-${role}-${containers.length}`;
  const containerId = docker([
    'create',
    '--name',
    name,
    '--label',
    `conduit.phase2.owner=${owner}`,
    ...argumentsAfterCreate,
  ]);
  const config = inspect(containerId);
  assert.equal(config.Config.Labels['conduit.phase2.owner'], owner);
  const owned = { id: containerId, name, role, imageId: config.Image, created: config.Created };
  containers.push(owned);
  save('owned-containers.json', containers);
  try {
    const output = docker(['start', '--attach', containerId]);
    const finished = inspect(containerId);
    assert.equal(finished.State.Running, false);
    assert.equal(finished.State.ExitCode, 0);
    return output;
  } finally {
    let current = inspect(containerId);
    assert.equal(current.Id, containerId);
    assert.equal(current.Name, `/${name}`);
    assert.equal(current.Config.Labels['conduit.phase2.owner'], owner);
    assert.equal(current.Image, owned.imageId);
    if (current.State.Running) {
      docker(['stop', '--time', '45', containerId]);
      current = inspect(containerId);
      assert.equal(current.State.Running, false);
    }
    docker(['rm', '--volumes', containerId]);
    owned.removed = true;
    save('owned-containers.json', containers);
  }
}
async function api(base, path, method = 'GET', body, headers = {}) {
  const response = await fetch(base + path, {
    method,
    headers: { 'content-type': 'application/json', ...headers },
    body: body === undefined ? undefined : JSON.stringify(body),
    signal: AbortSignal.timeout(20_000),
  });
  const text = await response.text();
  let data;
  try {
    data = JSON.parse(text);
  } catch {
    data = text;
  }
  return { status: response.status, data, headers: response.headers };
}
function sql(query) {
  return docker([
    'exec',
    `${id}-postgres`,
    'psql',
    '-X',
    '-q',
    '-t',
    '-A',
    '-v',
    'ON_ERROR_STOP=1',
    '-U',
    'phase2',
    '-d',
    'phase2_rollback',
    '-c',
    query,
  ]);
}
function redis(...args) {
  return docker(['exec', `${id}-redis`, 'redis-cli', '-n', '2', '--raw', ...args]);
}
function units(value) {
  assert.match(String(value), /^-?\d+(?:\.\d{1,8})?$/);
  const negative = String(value).startsWith('-');
  const [whole, part = ''] = String(value).replace(/^-/, '').split('.');
  const amount = BigInt(whole) * 100_000_000n + BigInt(part.padEnd(8, '0'));
  return negative ? -amount : amount;
}
function formatUnits(value) {
  assert.ok(value >= 0n);
  return `${value / 100_000_000n}.${String(value % 100_000_000n).padStart(8, '0')}`;
}
function pair(cohort) {
  const fixed = cohort === baseline;
  const refs = {
    admin: fixed ? process.env.FALLBACK_ADMIN : (process.env.CI_ADMIN_IMAGE ?? 'conduit-admin:ci'),
    gateway: fixed ? process.env.FALLBACK_GATEWAY : (process.env.CI_GATEWAY_IMAGE ?? 'conduit-http:ci'),
    webadmin: process.env.CI_WEBADMIN_IMAGE ?? 'conduit-webadmin:ci',
  };
  return Object.fromEntries(
    Object.entries(refs).map(([role, ref]) => {
      assert.ok(ref, 'Missing ' + cohort + ' ' + role + ' image');
      const info = image(ref);
      assert.equal(info.Os, 'linux');
      assert.equal(info.Architecture, process.arch === 'x64' ? 'amd64' : process.arch);
      assert.ok(info.Config.User && !['0', 'root'].includes(info.Config.User));
      if (fixed && role !== 'webadmin')
        assert.equal(info.Config.Labels['org.opencontainers.image.revision'], report.fallbackRevision);
      return [role, { id: info.Id }];
    }),
  );
}
async function stopHost(host, stageName) {
  docker(['stop', '--time', '45', host.id]);
  const state = inspect(host.id);
  save(`${stageName}-${host.role}-shutdown-state.json`, {
    containerId: host.id,
    imageId: state.Image,
    state: state.State,
    expectedExitCode: host.role === 'webadmin' ? 143 : 0,
    signal: 'SIGTERM',
  });
  writeFileSync(join(output, `${stageName}-${host.role}.log`), docker(['logs', host.id]));
  const expectedExit = host.role === 'webadmin' ? 143 : 0;
  check(
    `${stageName} ${host.role} SIGTERM cleanup`,
    !state.State.Running && !state.State.OOMKilled && state.State.ExitCode === expectedExit,
    { exitCode: state.State.ExitCode, expectedExitCode: expectedExit, oomKilled: state.State.OOMKilled },
  );
  assert.equal(state.Config.Labels['conduit.phase2.owner'], owner);
  docker(['rm', '--volumes', host.id]);
  containers.find((c) => c.id === host.id).removed = true;
}
function checkpoint(name, key, group, providerKeyId) {
  const result = JSON.parse(
    sql(
      `WITH ledger AS (
        SELECT * FROM "VirtualKeyGroupTransactions" WHERE "VirtualKeyGroupId"=${group.id}
      )
      SELECT json_build_object(
        'database',current_database(), 'postgresVersion',current_setting('server_version'),
        'group',(SELECT json_build_object('balance',"Balance"::text,'spent',"LifetimeSpent"::text,
            'credits',"LifetimeCreditsAdded"::text) FROM "VirtualKeyGroups" WHERE "Id"=${group.id}),
        'logs',(SELECT json_build_object('count',count(*),'cost',coalesce(sum("Cost"),0)::text,
            'wrongUsageOrStatus',count(*) FILTER(WHERE "InputTokens" IS DISTINCT FROM 100
              OR "OutputTokens" IS DISTINCT FROM 50 OR "StatusCode" IS DISTINCT FROM 200
              OR "Cost" IS DISTINCT FROM 0.0004 OR "BilledAtUtc" IS NULL))
            FROM "RequestLogs" WHERE "VirtualKeyId"=${key.id}),
        'ledger',(SELECT json_build_object(
            'debit',coalesce(sum("Amount") FILTER(WHERE "TransactionType"=2 AND NOT "IsDeleted"),0)::text,
            'duplicateKeys',count("IdempotencyKey")-count(DISTINCT "IdempotencyKey")) FROM ledger),
        'providerCiphertext',(SELECT json_build_object('protected',"ApiKey" LIKE 'penc:v1:%',
            'digest',md5("ApiKey")) FROM "ProviderKeyCredentials" WHERE "Id"=${providerKeyId}),
        'migrations',(SELECT json_agg("MigrationId" ORDER BY "MigrationId") FROM "__EFMigrationsHistory"))`,
    ),
  );
  save(`${name}-observed-before-assertions.json`, result);
  const expected = BigInt(successfulRequests) * 40_000n;
  assert.equal(Number(result.logs.count), successfulRequests);
  assert.equal(Number(result.logs.wrongUsageOrStatus), 0);
  assert.equal(units(result.logs.cost), expected);
  assert.equal(units(result.ledger.debit), expected);
  assert.equal(units(result.group.spent), expected);
  assert.equal(units(result.group.balance), 10_000_000_000n - expected);
  assert.equal(units(result.group.credits), 10_000_000_000n);
  assert.equal(Number(result.ledger.duplicateKeys), 0);
  assert.equal(result.providerCiphertext.protected, true);
  const ring = redis('LRANGE', 'Conduit-DataProtection-Keys', '0', '-1');
  result.dataProtection = {
    keyCount: Number(redis('LLEN', 'Conduit-DataProtection-Keys')),
    serializedKeyRingSha256: hash(ring),
    keyIds: [...ring.matchAll(/<key id="([^"]+)"/g)].map((m) => m[1]),
  };
  assert.ok(result.dataProtection.keyCount > 0);
  result.redisKeyCount = Number(redis('DBSIZE'));
  result.expectedSuccessfulRequests = successfulRequests;
  result.reservations = {
    active: Number(redis('HLEN', `spend_reservations:group:${group.id}`)),
    started: Number(redis('HLEN', `spend_reservations_started:group:${group.id}`)),
    indeterminate: Number(redis('HLEN', `spend_reservations_indeterminate:group:${group.id}`)),
    settledTombstones: Number(redis('HLEN', `spend_reservations_settled:group:${group.id}`)),
    reservedSpend: redis('GET', `reserved_spend:group:${group.id}`) || '0',
    pendingSpend: redis('GET', `pending_spend:group:${group.id}`) || '0',
    pendingUnits: redis('GET', `pending_spend_units:group:${group.id}`) || '0',
    pendingWindowUnits: redis('GET', `pending_spend_window_total_units:group:${group.id}`) || '0',
    windows: [],
  };
  assert.equal(result.reservations.active, 0);
  assert.equal(result.reservations.started, 0);
  assert.equal(result.reservations.indeterminate, 0);
  assert.equal(units(result.reservations.reservedSpend), 0n);
  assert.equal(units(result.reservations.pendingSpend), 0n);
  assert.equal(BigInt(result.reservations.pendingUnits), 0n);
  assert.equal(BigInt(result.reservations.pendingWindowUnits), 0n);
  for (const prefix of [
    'pending_spend_window_units',
    'processing_spend_window_units',
    'processing_spend_units',
    'processing_spend',
  ]) {
    const keys = redis('--scan', '--pattern', `${prefix}:group:${group.id}:*`).split('\n').filter(Boolean);
    for (const key of keys) {
      const value = redis('GET', key) || '0';
      assert.equal(prefix.endsWith('_units') ? BigInt(value) : units(value), 0n);
      result.reservations.windows.push({ key, value });
    }
  }
  result.snapshotScope =
    'Read-only per-store checkpoints after request completion and exact durable flush; not a cross-store atomic transaction.';
  save(`${name}-checkpoint.json`, result);
  return result;
}
function publishQueued(probe, keyId, publisherImage, legacy) {
  const publisherPath = resolve(legacy ? 'artifacts/managed-publisher-10' : 'artifacts/managed-publisher');
  const args = [
    '--network',
    id,
    '--cpus',
    '1',
    '--memory',
    '768m',
    '--mount',
    `type=bind,src=${publisherPath},dst=/publisher,readonly`,
    ...Object.entries(env).flatMap(([k, v]) => ['--env', `${k}=${v}`]),
    '--entrypoint',
    'dotnet',
    publisherImage,
    '/publisher/WolverineSmokePublisher.dll',
    probe,
    '--rollback-spend',
    String(keyId),
  ];
  writeFileSync(join(output, `${probe}-publisher.log`), attached('publisher', args));
  save(`${probe}-publisher-identity.json`, {
    targetFramework: legacy ? 'net10.0' : 'net11.0',
    publisherImage,
    assembly: join(publisherPath, 'WolverineSmokePublisher.dll'),
    sha256: hash(readFileSync(join(publisherPath, 'WolverineSmokePublisher.dll'))),
    queuedWhileApplicationHostsStopped: true,
    protocolScope:
      'Four representative unchanged spend/batch/image-cancel/video-cancel contracts, not every application message type.',
  });
}

try {
  const pairs = { [baseline]: pair(baseline), [candidate]: pair(candidate) };
  if (process.env.GITHUB_ACTIONS === 'true') {
    const state = JSON.parse(readFileSync('artifacts/image-evidence/state.json', 'utf8'));
    assert.equal(state.source.checkoutSha, report.candidateRevision);
    for (const entry of state.images) {
      assert.equal(pairs[candidate][entry.service === 'http' ? 'gateway' : entry.service].id, entry.imageId);
    }
    assert.equal(state.images.length, 3);
    report.candidateManifests = state.images.map(
      ({ service, registryManifestDigest, configDigest, archiveSha256 }) => ({
        service,
        registryManifestDigest,
        configDigest,
        archiveSha256,
      }),
    );
  }
  const dockerInfo = JSON.parse(docker(['info', '--format', '{{json .}}']));
  report.dockerHost = Object.fromEntries(
    [
      'OSType',
      'OperatingSystem',
      'Architecture',
      'KernelVersion',
      'NCPU',
      'MemTotal',
      'ServerVersion',
      'Driver',
      'Name',
    ].map((key) => [key, dockerInfo[key]]),
  );
  assert.equal(report.dockerHost.OSType, 'linux');
  assert.ok(
    (process.arch === 'x64' ? ['x86_64', 'amd64'] : ['aarch64', 'arm64']).includes(report.dockerHost.Architecture),
  );
  for (const role of ['admin', 'gateway']) assert.notEqual(pairs[baseline][role].id, pairs[candidate][role].id);
  report.images = pairs;
  for (const [name, ref] of Object.entries({
    postgres: postgresRef,
    redis: 'redis:7.4',
    node: 'node:22-alpine',
  })) {
    const info = image(ref);
    report.fixtureImages[name] = {
      requested: ref,
      id: info.Id,
      repositoryDigests: info.RepoDigests,
      os: info.Os,
      architecture: info.Architecture,
    };
  }
  network = docker(['network', 'create', '--label', `conduit.phase2.owner=${owner}`, id]);
  save('owned-network.json', { id: network, name: id, owner });
  const pg = start('postgres', report.fixtureImages.postgres.id, null, {
    POSTGRES_USER: 'phase2',
    POSTGRES_PASSWORD: 'phase2-owned-only',
    POSTGRES_DB: 'phase2_rollback',
  });
  start(
    'redis',
    report.fixtureImages.redis.id,
    null,
    {},
    [],
    [
      'redis-server',
      '--appendonly',
      'yes',
      '--appendfsync',
      'always',
      '--save',
      '',
      '--maxmemory-policy',
      'noeviction',
    ],
  );
  const provider = start(
    'provider',
    report.fixtureImages.node.id,
    9099,
    {},
    ['--mount', `type=bind,src=${join(root, 'provider-fixture.cjs')},dst=/provider.cjs,readonly`],
    ['node', '/provider.cjs'],
  );
  await until('PostgreSQL ready', () =>
    docker(['exec', pg.id, 'pg_isready', '-U', 'phase2', '-d', 'phase2_rollback']).includes(
      'accepting connections',
    ),
  );
  await until('Redis ready', () => redis('PING') === 'PONG');
  await until('Provider ready', async () => (await api(provider.url, '/stats')).status === 200);
  let key, group, providerId, providerKeyId, mappingId, initialMigrations;
  let held, queued, originalHold;
  const ephemeral = [];
  for (let index = 0; index < 3; index++) {
    const cohort = index === 1 ? candidate : baseline;
    const stageName = ['before', 'candidate', 'rollback'][index];
    const app = pairs[cohort];
    const stage = { name: stageName, cohort, startedAtUtc: new Date().toISOString(), images: app };
    report.stages.push(stage);
    const migratorArgs = [
      '--network',
      id,
      '--cpus',
      '2',
      '--memory',
      '1536m',
      '--entrypoint',
      'dotnet',
      ...Object.entries(env).flatMap(([k, v]) => ['--env', `${k}=${v}`]),
      app.admin.id,
      '/app/migrator/ConduitLLM.Migrator.dll',
    ];
    writeFileSync(join(output, `${stageName}-migrator.log`), attached('migrator', migratorArgs));
    check(`${stageName} packaged migrator completed`, true);
    const admin = start('admin', app.admin.id, 8080, env);
    await until('Admin readiness', async () => (await api(admin.url, '/health/ready')).status === 200);
    const adminApi = async (path, method = 'GET', body) => {
      let headers = { 'X-Master-Key': master };
      if (method === 'PATCH') {
        const get = await api(admin.url, '/v1/admin' + path, 'GET', undefined, headers);
        assert.equal(get.status, 200);
        headers = {
          ...headers,
          'If-Match': get.headers.get('etag'),
          'content-type': 'application/merge-patch+json',
        };
      }
      const response = await api(admin.url, '/v1/admin' + path, method, body, headers);
      assert.ok(
        response.status >= 200 && response.status < 300,
        `${stageName}: ${method} ${path} ${response.status} ${JSON.stringify(response.data)}`,
      );
      return response.data;
    };
    if (index === 0) {
      const providerRecord = await adminApi('/providers', 'POST', {
        providerType: 'openAI',
        providerName: 'Phase2 rollback provider',
        baseUrl: 'http://provider:9099/v1',
        isEnabled: true,
      });
      providerId = providerRecord.id;
      const credential = await adminApi(`/providers/${providerId}/keys`, 'POST', {
        apiKey: 'phase2-provider-v10',
        isPrimary: true,
      });
      providerKeyId = credential.id;
      const author = await adminApi('/model-authors', 'POST', { name: 'Phase2 author' });
      const series = await adminApi('/model-series', 'POST', { name: 'Phase2 series', authorId: author.id });
      const model = await adminApi('/models', 'POST', {
        name: 'phase2-chat',
        modelSeriesId: series.id,
        supportsChat: true,
        supportsStreaming: true,
        inputModalities: ['text'],
        outputModalities: ['text'],
      });
      const identifier = await adminApi(`/models/${model.id}/identifiers`, 'POST', {
        identifier: 'phase2-chat',
        provider: 1,
        isPrimary: true,
      });
      await adminApi('/model-costs', 'POST', {
        costName: 'Phase2 exact pricing',
        pricingModel: 'standard',
        modelType: 'chat',
        inputCostPerMillionTokens: 2,
        outputCostPerMillionTokens: 4,
        modelProviderTypeAssociationIds: [identifier.id],
      });
      const mapping = await adminApi('/model-provider-mappings', 'POST', {
        modelAlias: 'phase2-chat',
        providerModelId: 'phase2-chat',
        providerId,
        modelProviderTypeAssociationId: identifier.id,
        priority: 0,
        weight: 1,
        isEnabled: true,
      });
      mappingId = mapping.id;
      group = await adminApi('/virtual-key-groups', 'POST', {
        groupName: 'Phase2 rollback group',
        initialBalance: 100,
      });
      key = await adminApi('/virtual-keys', 'POST', {
        keyName: 'Phase2 rollback key',
        virtualKeyGroupId: group.id,
      });
      key.id = key.keyInfo.id;
      const fixture = async (name) => {
        const group = await adminApi('/virtual-key-groups', 'POST', { groupName: name, initialBalance: 100 });
        const key = await adminApi('/virtual-keys', 'POST', { keyName: name, virtualKeyGroupId: group.id });
        return { group: group.id, id: key.keyInfo.id, token: key.virtualKey };
      };
      held = await fixture('Cancelled stream');
      queued = await fixture('Queued debit');
    }
    const gateway = start('gateway', app.gateway.id, 8080, env);
    await until('Gateway readiness', async () => (await api(gateway.url, '/health/ready')).status === 200);
    if (index === 0) await cancelAfterUsage(gateway.url, held.token);
    stage.hold = await until('Cancelled usage settles known cost and retains a hold', () =>
      verifyHold(held.group, sql, redis),
    );
    originalHold ??= stage.hold;
    assert.deepEqual(stage.hold, originalHold);
    if (index > 0) stage.queue = await until('Queued spend settled once', () => verifyQueue(queued.group, sql));
    check(
      `${stageName} missing/invalid authentication rejected`,
      (await api(gateway.url, '/v1/models')).status === 401 &&
        (await api(gateway.url, '/v1/models', 'GET', undefined, { Authorization: 'Bearer invalid-phase2' }))
          .status === 401,
    );
    const headers = { Authorization: `Bearer ${key.virtualKey}` };
    const models = await api(gateway.url, '/v1/models', 'GET', undefined, headers);
    check(
      `${stageName} preserved virtual key and discovery route`,
      models.status === 200 && models.data.data.some((m) => m.id === 'phase2-chat'),
    );
    const call = async (auth, stream = false) => {
      const response = await api(
        gateway.url,
        '/v1/chat/completions',
        'POST',
        {
          model: 'phase2-chat',
          messages: [{ role: 'user', content: `${stageName} rollback check` }],
          stream,
          ...(stream ? { stream_options: { include_usage: true } } : {}),
        },
        { Authorization: `Bearer ${auth}` },
      );
      assert.equal(response.status, 200, `${stageName} completion ${JSON.stringify(response.data)}`);
      if (stream) {
        assert.match(response.headers.get('content-type') ?? '', /^text\/event-stream(?:;|$)/i);
        const events = response.data
          .split(/\r?\n\r?\n/)
          .map((s) => s.trim())
          .filter(Boolean);
        assert.equal(events.at(-1), 'data: [DONE]');
        assert.equal(events.filter((s) => s === 'data: [DONE]').length, 1);
        assert.ok(events.every((s) => s.startsWith('data: ')));
        const values = events.filter((s) => s !== 'data: [DONE]').map((s) => JSON.parse(s.slice(6)));
        assert.equal(values.map((v) => v.choices?.[0]?.delta?.content ?? '').join(''), 'rollback ✓ 世界');
        assert.equal(values.filter((v) => v.usage).length, 1);
        assert.deepEqual(values.find((v) => v.usage).usage, {
          prompt_tokens: 100,
          completion_tokens: 50,
          total_tokens: 150,
        });
        assert.equal(values.filter((v) => v.choices?.[0]?.finish_reason === 'stop').length, 1);
      } else {
        assert.match(response.headers.get('content-type') ?? '', /^application\/json(?:;|$)/i);
        assert.equal(response.data.choices[0].message.content, 'rollback ✓ 世界');
        assert.deepEqual(response.data.usage, { prompt_tokens: 100, completion_tokens: 50, total_tokens: 150 });
        assert.equal(response.data.choices[0].finish_reason, 'stop');
      }
      successfulRequests++;
      report.executedRequests.push({
        stage: stageName,
        stream,
        status: response.status,
        wireRequestId: response.headers.get('x-request-id'),
        usage: { prompt: 100, completion: 50 },
        costUsd: '0.0004',
      });
    };
    await call(key.virtualKey);
    for (const previous of ephemeral) await call(previous);
    if (index > 0)
      check(`${stageName} Gateway used previous runtime's protected provider credential`, true, {
        expectedProviderCredentialSha256: hash(index === 1 ? 'phase2-provider-v10' : 'phase2-provider-v11'),
      });
    const generated = await api(gateway.url, '/v1/conduit/auth/ephemeral-key', 'POST', {}, headers);
    assert.equal(generated.status, 200);
    assert.ok(generated.data.ephemeral_key);
    ephemeral.push(generated.data.ephemeral_key);
    await call(ephemeral.at(-1));
    await call(key.virtualKey, true);
    check(`${stageName} Unicode JSON/SSE/final usage and persisted ephemeral keys`, true, {
      oldEphemeralKeysAccepted: ephemeral.length - 1,
    });
    if (index === 1) {
      await adminApi(`/virtual-keys/${key.id}`, 'PATCH', { isEnabled: false });
      await until(
        'Key cache invalidation',
        async () => (await api(gateway.url, '/v1/models', 'GET', undefined, headers)).status === 401,
      );
      await adminApi(`/virtual-keys/${key.id}`, 'PATCH', { isEnabled: true });
      await until(
        'Key cache recovery',
        async () => (await api(gateway.url, '/v1/models', 'GET', undefined, headers)).status === 200,
      );
      await adminApi('/model-provider-mappings/bulk/disable', 'POST', [mappingId]);
      await until(
        'Route invalidation',
        async () =>
          !(await api(gateway.url, '/v1/models', 'GET', undefined, headers)).data.data.some(
            (m) => m.id === 'phase2-chat',
          ),
      );
      await adminApi('/model-provider-mappings/bulk/enable', 'POST', [mappingId]);
      await until('Route recovery', async () =>
        (await api(gateway.url, '/v1/models', 'GET', undefined, headers)).data.data.some(
          (m) => m.id === 'phase2-chat',
        ),
      );
      check('Candidate cross-host key/route cache invalidation and recovery', true);
    }
    if (index > 0) {
      const probe = `rollback-${index}-${id}`;
      const patterns = [
        `Spend update request for non-existent virtual key 2147483647`,
        `Processing batch spend flush request static-codegen-batch-${probe}`,
        `Received cancellation request for image generation task static-codegen-image-${probe}`,
        `Received cancellation request for video generation task static-codegen-video-${probe}`,
      ];
      await until('Queued cross-version messages delivered', () => {
        const logs = docker(['logs', gateway.id]);
        return patterns.every((p) => logs.includes(p));
      });
      if (index === 2) {
        assert.match(docker(['logs', gateway.id]), /rollback-replayed-debit was already applied/);
      }
      check(`${stageName} queued cross-version spend/batch/image/video static adapters delivered`, true);
    }
    // Rotate only after this stage's Gateway requests have used the prior
    // runtime's ciphertext. The next runtime must read this new value directly;
    // Admin cannot accidentally decrypt/rewrite it before the Gateway proof.
    if (index > 0) {
      const credential = index === 1 ? 'phase2-provider-v11' : 'phase2-provider-v10-restored';
      await adminApi(`/providers/${providerId}/keys/${providerKeyId}`, 'PATCH', { apiKey: credential });
      assert.equal((await api(provider.url, '/control', 'POST', { credential })).status, 200);
      check(`${stageName} Admin read previous protected credential and wrote new ciphertext`, true, {
        nextCredentialSha256: hash(credential),
      });
    }
    const current = await until('Exact durable ledger and request-log drain', () =>
      checkpoint(stageName, key, group, providerKeyId),
    );
    assert.ok(current.migrations.length);
    if (index === 0) initialMigrations = current.migrations;
    else assert.deepEqual(current.migrations, initialMigrations);
    check(`${stageName} exact logs/ledger/spend/balance and unchanged migration history`, true, {
      successfulRequests,
    });
    {
      const web = await webadminQualification.execute({
        stageName,
        image: app.webadmin,
        start,
        admin,
        env,
        master,
      });
      await stopHost(web, stageName);
    }
    await stopHost(gateway, stageName);
    await stopHost(admin, stageName);
    checkpoint(`${stageName}-after-shutdown`, key, group, providerKeyId);
    if (index < 2) {
      const ring = redis('LRANGE', 'Conduit-DataProtection-Keys', '0', '-1');
      docker(['restart', `${id}-redis`]);
      await until('Redis restart ready', () => redis('PING') === 'PONG');
      assert.equal(hash(redis('LRANGE', 'Conduit-DataProtection-Keys', '0', '-1')), hash(ring));
      check(`${stageName} persisted Redis key ring survives restart`, true);
      publishQueued(`rollback-${index + 1}-${id}`, queued.id, app.admin.id, index === 0);
      // The real debit and the missing-key control must be durable before the next host starts.
      stage.queuedBeforeSwap = Number(sql(`SELECT count(*) FROM wolverine_queues.wolverine_queue_spend_update_events
        WHERE message_type='ConduitLLM.Core.Events.SpendUpdateRequested'`));
      assert.equal(stage.queuedBeforeSwap, 2);
    }
  }
  const providerStats = (await api(provider.url, '/stats')).data;
  assert.equal(providerStats.completed + providerStats.streamed, successfulRequests + 1);
  assert.equal(providerStats.rejectedCredentials, 0);
  save('provider-stats.json', providerStats);
  report.successfulRequests = successfulRequests;
  report.expectedCostUsd = formatUnits(BigInt(successfulRequests) * 40_000n);
  report.rollbackExercised = true;
  report.hosts = await verifyHosts({ start, docker, inspect, until, env, images: pairs[candidate], output });
  checkpoint('after-host-tests', key, group, providerKeyId);
  assert.deepEqual(verifyHold(held.group, sql, redis), originalHold);
  verifyQueue(queued.group, sql);
  report.status = 'passed';
} catch (error) {
  report.status = 'failed';
  report.failure = { message: error.message, stack: error.stack };
  throw error;
} finally {
  const cleanup = [];
  for (const owned of [...containers].reverse()) {
    if (owned.removed) continue;
    try {
      const config = inspect(owned.id);
      assert.equal(config.Id, owned.id);
      assert.equal(config.Name, `/${owned.name}`);
      assert.equal(config.Config.Labels['conduit.phase2.owner'], owner);
      assert.equal(config.Image, owned.imageId);
      try {
        const log = docker(['logs', owned.id]);
        writeFileSync(join(output, `${owned.role}-final.log`), log);
        // Retain only known lifecycle markers and exception types in the public receipt.
        save(`${owned.role}-diagnostics.json`, {
          exit: config.State.ExitCode, restarts: config.RestartCount, oom: config.State.OOMKilled,
          events: log.match(/host-probe (?:started [\w:]+=\d+ shutdown=\d+|stopped)|Intentional managed qualification worker failure|Application (?:started|is shutting down)|[\w.]+Exception\b/g)?.slice(-50) ?? []
        });
      } catch {}
      docker(['rm', '--force', '--volumes', owned.id]);
      cleanup.push({ id: owned.id, name: owned.name, removed: true });
    } catch (error) {
      cleanup.push({ id: owned.id, name: owned.name, removed: false, error: error.message });
    }
  }
  if (network) {
    try {
      const config = JSON.parse(docker(['network', 'inspect', network]))[0];
      assert.equal(config.Labels['conduit.phase2.owner'], owner);
      assert.equal(config.Name, id);
      docker(['network', 'rm', network]);
      cleanup.push({ network, removed: true });
    } catch (error) {
      cleanup.push({ network, removed: false, error: error.message });
    }
  }
  report.finishedAtUtc = new Date().toISOString();
  report.cleanupSucceeded = cleanup.every((c) => c.removed);
  save('cleanup.json', cleanup);
  save('report.json', report);
  console.log(
    JSON.stringify({
      status: report.status,
      successfulRequests: report.successfulRequests,
      rollbackExercised: report.rollbackExercised,
      cleanupSucceeded: report.cleanupSucceeded,
      output,
    }),
  );
  if (!report.cleanupSucceeded) process.exitCode = 1;
}
