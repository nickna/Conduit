'use client';

import { useEffect, useState } from 'react';
import { Alert, Button, Checkbox, Group, Loader, Modal, NativeSelect, Stack, Text } from '@mantine/core';
import type { components } from '@/lib/admin-api';
import { withAdminClient } from '@/lib/client/adminClient';

type Summary = components['schemas']['ProviderErrorSummaryDto'];
interface RecoveryKey {
  id: number;
  account: number;
  errorType?: string;
}
interface KeyRecoveryModalProps {
  summary: Summary;
  onClose: () => void;
  onRefresh: () => Promise<boolean>;
}

async function loadKeys(summary: Summary): Promise<RecoveryKey[]> {
  const credentials = await withAdminClient(client => client.providers.listKeys(summary.providerId));
  const selected = credentials.filter(key => summary.disabledKeyIds.includes(key.id));
  if (selected.length !== summary.disabledKeyIds.length) throw new Error('Key list changed');
  const accounts = new Set(selected.map(key => key.providerAccountGroup).filter(group => group > 0));
  const relevant = credentials.filter(key => selected.includes(key) || accounts.has(key.providerAccountGroup));
  return Promise.all(relevant.map(async key => {
    const details = await withAdminClient(client => client.providerErrors.getKeyErrors(key.id));
    if (details.keyId !== key.id || (selected.includes(key) && !details.isDisabled)) {
      throw new Error('Key status changed');
    }
    return { id: key.id, account: key.providerAccountGroup, errorType: details.fatalError?.errorType };
  }));
}

// Admin handles a shared-account balance failure in one call for the whole affected group.
function recoveryPlan(keys: RecoveryKey[], selected: number[], reenable: boolean) {
  const covered = new Set<number>();
  const plan: RecoveryKey[][] = [];
  for (const id of selected) {
    const key = keys.find(item => item.id === id);
    if (!key || covered.has(id)) continue;
    const affected = [key];
    if (reenable && key.account > 0 && key.errorType === 'InsufficientBalance') {
      affected.push(...keys.filter(other => other.id !== id && other.account === key.account &&
        other.errorType === 'InsufficientBalance'));
    }
    affected.forEach(item => covered.add(item.id));
    plan.push(affected);
  }
  return plan;
}

export function KeyRecoveryModal({ summary, onClose, onRefresh }: KeyRecoveryModalProps) {
  const [keys, setKeys] = useState<RecoveryKey[] | null>(null);
  const [choice, setChoice] = useState(String(summary.disabledKeyIds[0]));
  const [reenable, setReenable] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [results, setResults] = useState<string[]>([]);

  useEffect(() => {
    let active = true;
    void loadKeys(summary).then(loaded => {
      if (active) setKeys(loaded);
    }).catch(() => {
      if (active) setError('Cannot verify the disabled keys. Refresh Provider Errors before continuing.');
    });
    return () => { active = false; };
  }, [summary]);

  const selected = choice === 'all' ? summary.disabledKeyIds : [Number(choice)];
  const plan = recoveryPlan(keys ?? [], selected, reenable);

  const confirm = async () => {
    if (busy || !plan.length) return;
    setBusy(true);
    try {
      const current = recoveryPlan(await loadKeys(summary), selected, reenable);
      if (JSON.stringify(plan) !== JSON.stringify(current)) {
        setError('The affected keys have changed. Review them again.');
        return;
      }
      const outcomes: string[] = [];
      for (const affected of plan) {
        try {
          const result = await withAdminClient(client => client.providerErrors.clearKeyErrors(affected[0].id, {
            reenableKey: reenable,
            confirmReenable: reenable,
            reason: 'Manual clear from Provider Errors',
          }));
          if (result.keyId !== affected[0].id || result.reenabled !== reenable) throw new Error('Unexpected result');
        } catch {
          for (const key of affected) outcomes.push(`Key #${key.id} — outcome unconfirmed`);
          continue;
        }
        // The clear response only identifies the requested key. Verify each
        // account member before reporting that the group was restored.
        for (const key of affected) {
          try {
            const after = await withAdminClient(client => client.providerErrors.getKeyErrors(key.id));
            if (after.keyId !== key.id || after.fatalError || after.recentWarnings.length || (reenable && after.isDisabled)) {
              outcomes.push(`Key #${key.id} — still needs attention`);
            } else {
              outcomes.push(`Key #${key.id} — ${reenable ? 'cleared and re-enabled' : 'error state cleared'}`);
            }
          } catch {
            outcomes.push(`Key #${key.id} — outcome unconfirmed`);
          }
        }
      }
      setResults(outcomes);
    } catch {
      setError('Could not verify the affected keys. No changes were submitted.');
    } finally {
      if (!await onRefresh()) setError('The dashboard could not be refreshed. Verify key state before taking further action.');
      setBusy(false);
    }
  };

  return (
    <Modal opened onClose={() => { if (!busy) onClose(); }} title={`Review keys for ${summary.providerName}`}>
      <Stack>
        {error && <Alert color="red">{error}</Alert>}
        {!keys && !error && <Loader aria-label="Checking affected keys" />}
        {results.map(message => <Text key={message}>{message}</Text>)}
        {!error && keys && !results.length && (
          <>
            <NativeSelect label="Disabled key" value={choice} disabled={busy}
              onChange={event => setChoice(event.currentTarget.value)}
              data={[
                ...summary.disabledKeyIds.map(id => ({ value: String(id), label: `Key #${id}` })),
                ...(summary.disabledKeyIds.length > 1 ? [{ value: 'all', label: 'All listed disabled keys' }] : []),
              ]} />
            <Checkbox label="Also re-enable affected keys" checked={reenable} disabled={busy}
              onChange={event => setReenable(event.currentTarget.checked)} />
            <Alert color="yellow" title="Affected keys">
              {plan.flat().map(key => (
                <Text size="sm" key={key.id}>
                  Key #{key.id} · {key.account > 0 ? `Account group ${key.account}` : 'Ungrouped'} · {key.errorType ?? 'No fatal error'}
                </Text>
              ))}
            </Alert>
            <Text size="sm">
              This clears per-key error state. Provider totals and the recent error feed remain.
              {reenable
                ? ' Shared balance failures recover together. Admin can also restore a provider automatically disabled after all keys failed.'
                : ' Keys stay disabled and can be enabled later in Manage Keys.'}
            </Text>
          </>
        )}
        <Group justify="flex-end">
          <Button variant="default" disabled={busy} onClick={onClose}>Close</Button>
          {keys && !error && !results.length && (
            <Button loading={busy} disabled={!plan.length} onClick={() => void confirm()}>
              {reenable ? 'Confirm clear and re-enable' : 'Confirm clear only'}
            </Button>
          )}
        </Group>
      </Stack>
    </Modal>
  );
}
