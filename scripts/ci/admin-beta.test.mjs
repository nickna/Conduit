import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import { once } from 'node:events';
import { createServer } from 'node:http';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const script = fileURLToPath(new URL('../../tools/openapi/sdk-smoke/admin-beta.mjs', import.meta.url));

async function runProbe(t, { responseTag, beforeRefetch, rejectCleanup } = {}) {
  const key = { id: 1, keyName: 'contract-soak-1903', isEnabled: false, metadata: {} };
  const requests = [];
  let version = '"initial"';
  const server = createServer(async (req, res) => {
    const tag = req.headers['if-match'];
    requests.push([req.method, tag]);
    const send = (status, data, etag) => {
      res.writeHead(status, {
        'x-request-id': String(requests.length),
        'content-type': status === 200 ? 'application/json' : 'application/problem+json',
        ...(etag && { etag }),
      });
      res.end(JSON.stringify(data));
    };
    if (req.url === '/v1/admin/virtual-keys?page=1&pageSize=1') {
      return send(200, { data: [key], pagination: { page: 1, pageSize: 1, totalItems: 1, totalPages: 1 } });
    }
    if (req.method === 'GET') {
      if (version !== '"initial"') beforeRefetch?.(key);
      return send(200, key, version);
    }
    let body = '';
    for await (const chunk of req) body += chunk;
    if (!tag) return send(428, { status: 428 });
    if (tag !== version) return send(412, { status: 412 });
    const { contractProbe } = JSON.parse(body).metadata;
    if (contractProbe === null) {
      if (rejectCleanup) return send(412, { status: 412 });
      delete key.metadata.contractProbe;
      return send(200, key, '"restored"');
    }
    key.metadata.contractProbe = contractProbe;
    version = '"saved"';
    return send(200, key, responseTag === undefined ? version : responseTag);
  });
  server.listen(0, '127.0.0.1');
  await once(server, 'listening');
  t.after(() => server.close());
  const env = { ADMIN_ORIGIN: `http://127.0.0.1:${server.address().port}`, ADMIN_KEY: 'fixture', FIXTURE_ID: '1' };
  return new Promise(resolve => {
    execFile(process.execPath, [script], { env, timeout: 10_000 }, (error, stdout, stderr) =>
      resolve({ error, stderr, requests, key }));
  });
}

test('normal probe checks stale writes and cleans up with the new ETag', async t => {
  const { error, stderr, requests, key } = await runProbe(t);
  assert.equal(error, null, stderr);
  assert.deepEqual(requests.slice(2), [
    ['PATCH', undefined], ['PATCH', '"initial"'], ['PATCH', '"initial"'], ['PATCH', '"saved"'],
  ]);
  assert.deepEqual(key.metadata, {});
});

for (const [name, responseTag, failure] of [
  ['missing', null, /Missing or invalid PATCH ETag/],
  ['weak', 'W/"saved"', /Missing or invalid PATCH ETag/],
  ['unchanged', '"initial"', /PATCH returned the previous ETag/],
]) {
  test(`${name} PATCH ETag fails the probe but restores the fixture using a fresh GET`, async t => {
    const { error, stderr, requests, key } = await runProbe(t, { responseTag });
    assert.equal(error?.code, 1);
    assert.match(stderr, failure);
    assert.deepEqual(requests.slice(4), [['GET', undefined], ['PATCH', '"saved"']]);
    assert.deepEqual(key.metadata, {});
  });
}

for (const [name, beforeRefetch] of [
  ['enabled fixture', key => { key.isEnabled = true; }],
  ['another run', key => { key.metadata.contractProbe = 'other'; }],
]) {
  test(`cleanup refuses to modify ${name} and preserves the original failure`, async t => {
    const { error, stderr, requests } = await runProbe(t, { responseTag: null, beforeRefetch });
    assert.equal(error?.code, 1);
    assert.match(stderr, /Missing or invalid PATCH ETag/);
    assert.match(stderr, /Could not confirm probe cleanup/);
    assert.deepEqual(requests.slice(4), [['GET', undefined]]);
  });
}

test('cleanup conflict fails an otherwise successful probe without retrying', async t => {
  const { error, stderr, requests } = await runProbe(t, { rejectCleanup: true });
  assert.equal(error?.code, 1);
  assert.match(stderr, /412 !== 200/);
  assert.equal(requests.length, 6);
});
