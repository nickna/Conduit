import { useState } from 'react';
import { Alert, Button, Group, Modal, NumberInput, Stack, Text } from '@mantine/core';
import { useAdminClient } from '@/lib/client/adminClient';
import type { components } from '@/lib/admin-api';
import { notify } from '@/lib/notifications';

interface CleanupModalProps {
  functionConfigurationId?: number;
  configurationName?: string;
  state?: string;
  close: () => void;
  refresh: () => Promise<unknown>;
}

export function CleanupModal({ functionConfigurationId, configurationName, state, close, refresh }: CleanupModalProps) {
  const { executeWithAdmin } = useAdminClient();
  const [days, setDays] = useState<number | string>(30);
  const [preview, setPreview] = useState<components['schemas']['FunctionExecutionCleanupPreviewDto']>();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const valid = typeof days === 'number' && Number.isSafeInteger(days) && days > 0;

  async function submit() {
    if (!valid || busy) return;
    const scope = { olderThanDays: days, functionConfigurationId, state };
    setBusy(true);
    setError('');
    try {
      if (!preview) {
        setPreview(await executeWithAdmin(client => client.functionExecutions.previewCleanup(scope)));
        return;
      }
      if (!preview.cutoff || !preview.affectedCount) return;
      const result = await executeWithAdmin(client => client.functionExecutions.cleanup({
        ...scope, cutoff: preview.cutoff, expectedCount: preview.affectedCount,
      }));
      notify.success(result.message);
      close();
      await refresh();
    } catch {
      setError(preview ? 'Cleanup could not be confirmed. Refresh the history and review a new preview.'
        : 'Could not count eligible executions. Check the cutoff and try again.');
      setPreview(undefined);
    } finally {
      setBusy(false);
    }
  }

  return (
    <Modal opened title="Clean up old executions" onClose={() => { if (!busy) close(); }}>
      <Stack>
        <Text>{functionConfigurationId ? `${configurationName} (#${functionConfigurationId})` : 'All configurations'}
          {' · '}{state ?? 'All terminal states'}</Text>
        <Text size="sm">Only finished executions without leases or scheduled retries are eligible. Cleanup permanently deletes their execution history.</Text>
        <NumberInput label="Older than (days)" value={days} disabled={busy} allowDecimal={false}
          error={valid ? undefined : 'Enter a positive whole number of days.'}
          onChange={value => { setDays(value); setPreview(undefined); setError(''); }} />
        {error && <Alert color="red">{error}</Alert>}
        {preview && <Alert color={preview.affectedCount ? 'orange' : 'blue'}>
          {preview.affectedCount} eligible {preview.affectedCount === 1 ? 'execution' : 'executions'}.
          {' '}Only requests submitted before {new Date(preview.cutoff).toLocaleString()} are included.
        </Alert>}
        <Group justify="flex-end">
          <Button variant="default" disabled={busy} onClick={close}>Cancel</Button>
          <Button color={preview ? 'red' : 'blue'} loading={busy} disabled={!valid || (!!preview && !preview.affectedCount)}
            onClick={() => void submit()}>{preview ? 'Delete eligible executions' : 'Preview cleanup'}</Button>
        </Group>
      </Stack>
    </Modal>
  );
}
