import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';

// Keep the cancelled stream and the synthetic durable debit in separate groups.
// Neither can mask a mismatch in the normal request ledger.
export async function cancelAfterUsage(gateway, key) {
  const controller = new AbortController();
  const response = await fetch(gateway + '/v1/conduit/chat/completions', {
    method: 'POST',
    headers: { Authorization: 'Bearer ' + key, 'Content-Type': 'application/json' },
    body: JSON.stringify({
      model: 'phase2-chat',
      stream: true,
      enable_agentic_mode: false,
      stream_options: { include_usage: true },
      messages: [{ role: 'user', content: 'cancel after usage' }],
    }),
    signal: AbortSignal.any([controller.signal, AbortSignal.timeout(30000)]),
  });
  assert.equal(response.status, 200);
  let wire = '';
  const reader = response.body.getReader();
  while (true) {
    const { done, value: chunk } = await reader.read();
    if (done) break;
    wire += Buffer.from(chunk).toString();
    assert.ok(!wire.includes('[DONE]'), 'Missed the cancellation window');
    if (/"total_tokens"\s*:\s*150/.test(wire)) {
      controller.abort();
      return;
    }
  }
  throw new Error('Stream ended before usage');
}

export function verifyHold(group, sql, redis) {
  const raw = redis('HGETALL', 'spend_reservations_indeterminate:group:' + group);
  const [id, json] = raw.split('\n');
  assert.ok(json && id);
  assert.equal(redis('HLEN', 'spend_reservations_indeterminate:group:' + group), '1');
  const record = JSON.parse(json);
  assert.equal(record.resolved, false);
  assert.equal(record.knownUnits, '40000');
  assert.ok(Number(record.heldAmount) > 0);
  assert.equal(redis('HGET', 'spend_reservations_started:group:' + group, id), record.heldAmount);
  assert.equal(Number(redis('GET', 'reserved_spend:group:' + group)), Number(record.heldAmount));
  assert.equal(
    sql('SELECT "Balance"=99.9996 AND "LifetimeSpent"=0.0004 FROM "VirtualKeyGroups" WHERE "Id"=' + group),
    't',
  );
  assert.equal(
    sql(
      'SELECT sum("Amount")=0.0004 FROM "VirtualKeyGroupTransactions" WHERE "TransactionType"=2 AND NOT "IsDeleted" AND "VirtualKeyGroupId"=' +
        group,
    ),
    't',
  );
  return {
    sha256: createHash('sha256').update(raw).digest('hex'),
    held: record.heldAmount,
    knownUnits: record.knownUnits,
  };
}

export function verifyQueue(group, sql) {
  const spend = "message_type='ConduitLLM.Core.Events.SpendUpdateRequested'";
  const pending = [
    'wolverine_queues.wolverine_queue_spend_update_events',
    'wolverine_queues.wolverine_queue_spend_update_events_scheduled',
    'wolverine_conduit_gateway.wolverine_outgoing_envelopes',
    'wolverine_conduit_gateway.wolverine_dead_letters',
    'wolverine_conduit_gateway.wolverine_incoming_envelopes',
  ].map(
    (table) =>
      'SELECT count(*) AS n FROM ' +
      table +
      ' WHERE ' +
      spend +
      (table.endsWith('incoming_envelopes') ? " AND status<>'Handled'" : ''),
  );
  assert.equal(sql('SELECT sum(n) FROM (' + pending.join(' UNION ALL ') + ') q'), '0');
  assert.equal(
    sql('SELECT "Balance"=99.999999 AND "LifetimeSpent"=0.000001 FROM "VirtualKeyGroups" WHERE "Id"=' + group),
    't',
  );
  assert.equal(
    sql(
      'SELECT count(*)=1 AND sum("Amount")=0.000001 AND bool_and("IdempotencyKey"=\'spend:rollback-replayed-debit\') FROM "VirtualKeyGroupTransactions" WHERE "TransactionType"=2 AND NOT "IsDeleted" AND "VirtualKeyGroupId"=' +
        group,
    ),
    't',
  );
  assert.equal(
    sql(`SELECT "BillingWindowStartUtc" = TIMESTAMPTZ '2026-10-10 01:00:00+00'
    FROM "VirtualKeyGroupTransactions" WHERE "VirtualKeyGroupId"=${group}
    AND "IdempotencyKey"='spend:rollback-replayed-debit'`),
    't',
  );
  return {
    pending: 0,
    ledgerRows: 1,
    debit: '0.00000100',
    balance: '99.99999900',
    window: '2026-10-10T01:00:00Z',
  };
}
