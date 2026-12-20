import assert from 'node:assert/strict';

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

const { data: key, etag } = await check(item, 200);
assert.ok(String(key.id) === FIXTURE_ID && key.keyName === 'contract-soak-1903' &&
  key.isEnabled === false && Object.keys(key.metadata ?? {}).length === 0,
  'Expected the disabled contract-soak-1903 fixture with empty metadata. No PATCH sent.');
assert.match(etag, /^".+"$/);
await check(item, 428, {});
const saved = await check(item, 200, { metadata: { contractProbe: true } }, etag);
assert.match(saved.etag, /^".+"$/);
assert.notEqual(saved.etag, etag);
try {
  assert.equal(saved.data.metadata.contractProbe, true);
  await check(item, 412, { metadata: { contractProbe: false } }, etag);
} finally {
  const restored = await check(item, 200, { metadata: { contractProbe: null } }, saved.etag);
  assert.equal(Object.keys(restored.data.metadata ?? {}).length, 0);
}
