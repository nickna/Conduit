// Run after "npm run build". All listeners bind to loopback and all credentials are made for this run.
import assert from 'node:assert/strict';
import { randomBytes, generateKeyPairSync, sign } from 'node:crypto';
import { createServer } from 'node:http';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { access, cp, mkdir } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { setTimeout as delay } from 'node:timers/promises';

const serverPath = fileURLToPath(new URL('../.next/standalone/server.js', import.meta.url));
await access(serverPath);
const browserMode = process.argv.includes('--browser');
if (browserMode) {
  // Match the production image's standalone layout, including builds without public assets.
  const copy = (source, target) => cp(new URL(source, import.meta.url), new URL(target, import.meta.url), { recursive: true });
  await copy('../.next/static', '../.next/standalone/.next/static');
  await mkdir(new URL('../.next/standalone/public', import.meta.url), { recursive: true });
  try {
    await copy('../public', '../.next/standalone/public');
  } catch (error) {
    if (error.code !== 'ENOENT') throw error;
  }
}
const bind = async server => {
  server.listen(0, '127.0.0.1');
  await once(server, 'listening');
  return server.address().port;
};
const close = server => new Promise((resolve, reject) => {
  server.close(error => error ? reject(error) : resolve());
  server.closeAllConnections();
});
const master = randomBytes(32).toString('hex');
const { publicKey, privateKey } = generateKeyPairSync('rsa', { modulusLength: 2048 });
const publishableKey = 'pk_test_' + Buffer.from('clerk.localhost$').toString('base64');
const adminId = 'user_fixture_admin', batchId = 'batch_fixture';
const auth = (siteadmin, origin) => {
  const now = Math.floor(Date.now() / 1000);
  const claims = { iss: 'https://clerk.localhost', sub: siteadmin ? adminId : 'user_fixture_viewer',
    sid: 'sess_fixture', azp: origin, nbf: now - 10, iat: now, exp: now + 300, metadata: { siteadmin } };
  const part = value => Buffer.from(JSON.stringify(value)).toString('base64url');
  // Clerk's session-token JWT category distinguishes signed user sessions from machine tokens.
  const unsigned = part({ alg: 'RS256', typ: 'JWT', kid: 'fixture', cat: 'cl_B7d4PD111AAA' }) + '.' + part(claims);
  return 'Bearer ' + unsigned + '.' + sign('RSA-SHA256', Buffer.from(unsigned), privateKey).toString('base64url');
};
const calls = [];
let cancelled = false;
const api = createServer((req, res) => {
  const url = new URL(req.url, 'http://127.0.0.1');
  calls.push([req.method, url.pathname, url.searchParams.toString(), req.headers['x-admin-user-id']]);
  if (req.headers['x-master-key'] !== master || req.headers['x-admin-user-id'] !== adminId) {
    res.writeHead(403).end();
    return;
  }
  const root = '/v1/admin/batches';
  const reply = (code, json) => res.writeHead(code, { 'Content-Type': 'application/json' }).end(JSON.stringify(json));
  const job = { id: batchId, status: 'Processing', settlement: 'Reserved', model: 'fixture-chat',
    cancellationRequestedAt: cancelled ? '2026-01-01T00:00:00Z' : null };
  if (req.method === 'GET' && url.pathname === root) return reply(200, { items: [job], page: 1, pageSize: 25, totalCount: 1 });
  if (req.method === 'GET' && url.pathname === root + '/' + batchId) return reply(200, { job });
  if (req.method === 'GET' && ['input', 'output'].some(kind => url.pathname === root + '/' + batchId + '/files/' + kind)) {
    res.writeHead(200, { 'Content-Type': 'application/octet-stream' }).end('{"custom_id":"fixture"}\n');
    return;
  }
  if (req.method === 'POST' && url.pathname === root + '/' + batchId + '/cancel') {
    cancelled = true;
    return reply(202, { id: batchId, cancellationRequested: true });
  }
  reply(404, { error: 'fixture upstream detail must remain private' });
});
const backend = 'http://127.0.0.1:' + await bind(api);
let child;
try {
  const probe = createServer();
  const port = await bind(probe);
  await close(probe);
  // NextURL canonicalizes loopback names to localhost. Match that origin for Clerk's internal rewrite.
  const web = 'http://localhost:' + port;
  const env = Object.fromEntries(Object.entries(process.env).filter(([name]) =>
    /^(path|systemroot|windir|temp|tmp|tmpdir|home|userprofile)$/i.test(name)));
  child = spawn(process.execPath, [serverPath], { windowsHide: true, stdio: ['ignore', 'inherit', 'inherit'], env: {
    ...env, HOSTNAME: 'localhost', PORT: String(port), NODE_ENV: 'production', NEXT_TELEMETRY_DISABLED: '1',
    CONDUIT_ADMIN_API_BASE_URL: backend, CONDUIT_API_TO_API_BACKEND_AUTH_KEY: master,
    // The development bypass must remain ineffective in this standalone production process.
    CLERK_AUTH_ENABLED: 'false', NEXT_PUBLIC_CLERK_PUBLISHABLE_KEY: publishableKey, CLERK_SECRET_KEY: 'sk_test_fixture',
    CLERK_API_URL: backend, CLERK_TELEMETRY_DISABLED: 'true', CLERK_JWT_KEY: publicKey.export({ type: 'spki', format: 'pem' }),
  } });
  const get = (path, headers = {}, method = 'GET') => fetch(web + path,
    { method, headers, redirect: 'manual', signal: AbortSignal.timeout(15000) });
  let ready = false;
  for (let i = 0; i < 100 && child.exitCode === null; i++) {
    try { if ((await (await get('/api/health')).json()).status === 'ok') { ready = true; break; } } catch { /* startup */ }
    await delay(100);
  }
  assert.ok(ready, 'Standalone server failed to start');
  const headers = { authorization: auth(true, web) }, batch = '/api/batches/' + batchId;
  const viewer = { authorization: auth(false, web) };
  for (const [method, path] of [
    ['GET', '/api/batches'],
    ['GET', '/api/auth/ephemeral-key'],
    ['POST', '/api/auth/ephemeral-key'],
    ['POST', '/api/auth/ephemeral-master-key'],
  ]) {
    assert.equal((await get(path, {}, method)).status, 401, 'anonymous ' + method + ' ' + path);
    const denied = await get(path, viewer, method);
    assert.equal(denied.status, 403, 'non-siteadmin ' + method + ' ' + path + ' (' + (denied.headers.get('x-clerk-auth-reason') ?? 'no auth reason') + ')');
  }
  assert.equal(calls.length, 0, 'denied requests reached the backend');

  let res = await get('/api/batches?needsAttention=true&providerId=1&page=1', headers);
  assert.equal(res.status, 200, 'siteadmin list');
  assert.equal((await res.json()).items[0].id, batchId);
  assert.equal((await (await get(batch, headers)).json()).job.cancellationRequestedAt, null);
  for (const kind of ['input', 'output']) {
    res = await get(batch + '/files/' + kind, headers);
    assert.equal(res.status, 200);
    assert.match(res.headers.get('cache-control') ?? '', /no-store/);
    assert.equal(res.headers.get('x-content-type-options'), 'nosniff');
    assert.equal(res.headers.get('content-disposition'), `attachment; filename="${batchId}-${kind}.jsonl"`);
    assert.equal(await res.text(), '{"custom_id":"fixture"}\n');
  }
  res = await get(batch + '/files/error', headers);
  assert.equal(res.status, 404);
  assert.equal(await res.text(), 'This file has expired or is unavailable.');

  const before = calls.length;
  assert.equal((await get(batch + '/cancel', { ...headers, 'x-conduit-batch-action': 'cancel' }, 'POST')).status, 403);
  assert.equal((await get('/api/batches?unknown=1', headers)).status, 400);
  assert.equal(calls.length, before);
  res = await get(batch + '/cancel', { ...headers, 'x-conduit-batch-action': 'cancel', 'sec-fetch-site': 'same-origin' }, 'POST');
  assert.equal(res.status, 202);
  assert.equal(await res.text(), '');
  assert.ok((await (await get(batch, headers)).json()).job.cancellationRequestedAt);
  assert.equal(calls.length, 7);
  assert.ok(calls.every(c => c[3] === adminId));
  assert.equal(calls[0][1], '/v1/admin/batches');
  assert.deepEqual(Object.fromEntries(new URLSearchParams(calls[0][2])), { needsAttention: 'true', providerId: '1', page: '1' });
  for (const path of ['/batches', '/batches/' + batchId]) {
    res = await get(path, { ...headers, accept: 'text/html' });
    assert.equal(res.status, 200, 'siteadmin HTML ' + path);
    assert.match(res.headers.get('content-type') ?? '', /text\/html/);
    const html = await res.text();
    assert.ok(!html.includes('id="__next_error__"'), 'HTML error page');
    assert.ok(!html.includes(master), 'server credential in HTML');
  }
  console.log('Standalone WebAdmin passed production authorization, batch HTML, list/detail, file download/error, and cancel checks.');
  if (browserMode) {
    const { chromium } = await import('../../tools/ci/node_modules/playwright/index.mjs');
    const { runSyntheticWorkflows } = await import('../../scripts/ci/managed-qualification/webadmin-workflows.mjs');
    const browser = await chromium.launch({
      headless: true,
      channel: process.env.QUALIFICATION_BROWSER_CHANNEL,
      args: ['--no-proxy-server', '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE localhost, EXCLUDE 127.0.0.1'],
    });
    try {
      const context = await browser.newContext({
        viewport: { width: 1440, height: 900 }, locale: 'en-US', timezoneId: 'UTC', serviceWorkers: 'block',
      });
      const beforeWorkflows = calls.length;
      await runSyntheticWorkflows(context, web, headers.authorization);
      assert.equal(calls.length, beforeWorkflows, 'Synthetic workflows reached the backend');
    } finally {
      await browser.close();
    }
    console.log('Standalone Chromium passed paged key search, function grant and revocation, CSV pricing import and video cancellation.');
  }
} catch (error) {
  console.error('Requests received by the local Admin fixture:', calls.map(c => c[0] + ' ' + c[1]));
  throw error;
} finally {
  if (child && child.exitCode === null && child.signalCode === null) {
    const exited = once(child, 'exit');
    child.kill();
    await exited;
  }
  await close(api);
}
