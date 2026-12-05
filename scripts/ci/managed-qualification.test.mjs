import assert from 'node:assert/strict';
import { test } from 'node:test';
import { units, verifyDrained, verifyHold, verifyQueue } from './managed-qualification/accounting.mjs';

test('every group must drain pending totals and in-flight claims even when a hold remains', () => {
  const claim = 'processing_spend_window_units:group:7:hour';
  const check = (values) =>
    verifyDrained(7, (command, key, pattern) =>
      command === '--scan'
        ? pattern === 'processing_spend_window_units:group:7:*'
          ? claim
          : ''
        : (values[key] ?? ''),
    );
  assert.equal(check({}).windows.length, 1);
  for (const key of [
    'pending_spend:group:7',
    'pending_spend_units:group:7',
    'pending_spend_window_total_units:group:7',
    claim,
  ])
    assert.throws(() => check({ [key]: '1' }));
});

test('rehearsal compares exact spend units and rejects missing or overprecise evidence', () => {
  assert.equal(units('-0.00000001'), -1n);
  assert.equal(units('90071992.54740993'), 9007199254740993n);
  assert.equal(units('0.01601000'), units('0.01601'));
  for (const bad of ['', 'NaN', '0.016010001', '1e-8', null]) assert.throws(() => units(bad));
});

test('an unresolved hold must still belong to the billed key and match both Redis balances', () => {
  function check(change = {}, overrides = {}, sql = () => 't') {
    const record = {
      virtualKeyId: '7',
      resolved: false,
      knownUnits: '40000',
      heldAmount: '0.01601',
      ...change,
    };
    const answers = {
      HGETALL: 'request-id\n' + JSON.stringify(record),
      HLEN: '1',
      HGET: '0.01601',
      GET: '0.01601000',
      ...overrides,
    };
    return verifyHold(2, 7, sql, (command) => answers[command]);
  }
  assert.equal(check().held, '0.01601');
  assert.notEqual(check({ reason: 'changed' }).sha256, check().sha256);
  for (const bad of [{ resolved: true }, { virtualKeyId: '8' }, { knownUnits: '39999' }, { heldAmount: '0' }])
    assert.throws(() => check(bad));
  for (const bad of [{ HLEN: '0' }, { HGETALL: '' }, { HGET: '' }, { GET: '0.01601001' }])
    assert.throws(() => check({}, bad));
  assert.throws(() => check({}, {}, () => 'f'));
});

test('replay fails on pending spend, a wrong balance, duplicate debit or changed billing hour', () => {
  const read = (answers) => verifyQueue(3, () => answers.shift());
  const valid = ['0', 't', 't', 't'];
  assert.equal(read([...valid]).ledgerRows, 1);
  for (let i = 0; i < valid.length; i++) {
    const invalid = [...valid];
    invalid[i] = i ? 'f' : '1';
    assert.throws(() => read(invalid));
  }
});
