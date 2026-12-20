import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';

// Only use a dedicated, disabled test key. See docs/api-guides/admin-contract-migration.md.
const { ADMIN_ORIGIN, ADMIN_KEY, FIXTURE_ID } = process.env;
assert.ok(ADMIN_ORIGIN && ADMIN_KEY && /^[1-9]\d*$/.test(FIXTURE_ID),
  'Set ADMIN_ORIGIN, ADMIN_KEY and the numeric FIXTURE_ID of the disposable key.');
const origin = new URL(ADMIN_ORIGIN);
assert.ok(origin.pathname === '/' && !origin.search && !origin.hash && !origin.username && !origin.password,
  'Supply the Admin origin without a path, query, fragment or credentials.');
assert.ok(origin.protocol === 'https:' ||
  (origin.protocol === 'http:' && ['127.0.0.1', '[::1]', 'localhost'].includes(origin.hostname)),
  'Use HTTPS or a loopback HTTP origin.');
const keys = new URL('/v1/admin/virtual-keys', origin);
const item = `${keys}/${FIXTURE_ID}`;

async function check(url, expected, patch, tag) {
  const headers = { 'X-Master-Key': ADMIN_KEY };
  const method = patch ? 'PATCH' : 'GET';
  if (patch) headers['Content-Type'] = 'application/merge-patch+json';
  if (tag) headers['If-Match'] = tag;
  const res = await fetch(url, {
    method, headers, body: JSON.stringify(patch), redirect: 'error', signal: AbortSignal.timeout(15_000),
  });
  const requestId = res.headers.get('x-request-id');
  console.log(method, res.status, requestId);
  assert.equal(res.status, expected);
  assert.ok(requestId, 'Missing x-request-id.');
  if (!res.ok) assert.match(res.headers.get('content-type'), /^application\/problem\+json/i);
  return { data: await res.json(), etag: res.headers.get('etag') };
}

const { data: page } = await check(`${keys}?page=1&pageSize=1`, 200);
assert.ok(Array.isArray(page.data) && page.data.length === 1);
assert.equal(page.pagination.page, 1);
assert.equal(page.pagination.pageSize, 1);
assert.ok(Number.isInteger(page.pagination.totalItems) && page.pagination.totalItems >= 1);
assert.equal(page.pagination.totalPages, page.pagination.totalItems);

function isFixture(key) {
  return String(key?.id) === FIXTURE_ID && key.keyName === 'contract-soak-1903' && key.isEnabled === false;
}

// A competing run may have won the initial PATCH. Only remove our own marker.
const marker = randomUUID();
const strongTag = /^"[^",\s]+"$/;
async function restore(tag) {
  if (!tag) {
    const current = await check(item, 200);
    assert.ok(isFixture(current.data), 'The fixture has changed.');
    if (current.data.metadata?.contractProbe === undefined) return;
    assert.ok(current.data.metadata.contractProbe === marker, 'The probe belongs to another run.');
    assert.match(current.etag, strongTag);
    tag = current.etag;
  }
  const restored = await check(item, 200, { metadata: { contractProbe: null } }, tag);
  assert.equal(Object.keys(restored.data.metadata ?? {}).length, 0);
}

const { data: key, etag } = await check(item, 200);
assert.ok(isFixture(key) && Object.keys(key.metadata ?? {}).length === 0,
  'Expected the disabled contract-soak-1903 fixture with empty metadata. No PATCH sent.');
assert.match(etag, strongTag);
await check(item, 428, {});
let cleanupTag;
let passed = false;
try {
  const saved = await check(item, 200, { metadata: { contractProbe: marker } }, etag);
  assert.ok(strongTag.test(saved.etag), 'Missing or invalid PATCH ETag.');
  assert.notEqual(saved.etag, etag, 'PATCH returned the previous ETag.');
  assert.ok(isFixture(saved.data) && saved.data.metadata?.contractProbe === marker);
  cleanupTag = saved.etag;
  await check(item, 412, { metadata: { contractProbe: false } }, etag);
  passed = true;
} finally {
  try {
    await restore(cleanupTag);
  } catch (error) {
    if (passed) throw error;
    console.error('Could not confirm probe cleanup. Inspect the disposable fixture before reuse.');
  }
}
