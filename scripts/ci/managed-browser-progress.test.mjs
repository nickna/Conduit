import assert from 'node:assert/strict';
import { EventEmitter } from 'node:events';
import test from 'node:test';

import { observeNavigation } from './managed-qualification/browser-progress.mjs';

test('failed navigation keeps script outcomes on their original visit without session data', () => {
  const page = new EventEmitter();
  const origin = 'https://example.test';
  const trace = observeNavigation(page, origin);
  const script = (host) => ({
    resourceType: () => 'script',
    url: () => host + '/private.js?token=secret',
  });
  const local = script(origin);
  const external = script('https://other.test');
  trace.begin();
  const resumed = trace.paused();
  page.emit('request', local);
  page.emit('response', { request: () => local, status: () => 200 });
  page.emit('domcontentloaded');
  page.emit('load');
  trace.begin();
  resumed(true);
  trace.paused()(false);
  trace.paused();
  page.emit('request', {
    resourceType: () => 'fetch',
    url: () => origin + '/api/auth/ephemeral-master-key?secret=private',
    method: () => 'POST',
  });
  page.emit('requestfinished', local);
  page.emit('request', external);
  page.emit('requestfailed', external);
  page.emit('request', script(origin));
  page.emit('pageerror', new Error('private message'));
  page.emit('crash');
  assert.deepEqual(trace.visits, [
    {
      domContentLoaded: true, loaded: true, crashed: false, pageErrors: 0,
      scripts: [{ local: true, state: 'finished', status: 200 }],
      issuance: [],
      intercepted: { started: 1, continued: 1, failed: 0 },
    },
    {
      domContentLoaded: false, loaded: false, crashed: true, pageErrors: 1,
      scripts: [{ local: false, state: 'failed' }, { local: true, state: 'pending' }],
      issuance: [{ local: true, state: 'pending' }],
      intercepted: { started: 2, continued: 0, failed: 1 },
    },
  ]);
});
