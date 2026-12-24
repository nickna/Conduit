import { useState } from 'react';
import { Alert, Button, Group, Modal, Stack, Text } from '@mantine/core';
import { useQuery } from '@tanstack/react-query';
import { useAdminClient } from '@/lib/client/adminClient';
import { notify } from '@/lib/notifications';
import type { FunctionConfigurationDto, FunctionCredentialDto } from './types';

type Target = { configuration: FunctionConfigurationDto } | { credential: FunctionCredentialDto };

export function FunctionDeletionModal({ target, close, reload }: {
  target: Target;
  close: () => void;
  reload: () => Promise<unknown>;
}) {
  const { executeWithAdmin } = useAdminClient();
  const [busy, setBusy] = useState(false);
  const config = 'configuration' in target ? target.configuration : null;
  const id = 'credential' in target ? target.credential.id : target.configuration.id;
  const kind = config ? 'configuration' : 'credential';
  const preview = useQuery({
    queryKey: ['function-deletion-preview', id],
    queryFn: ({ signal }) => executeWithAdmin(client => client.functionConfigurations.previewDeletion(id, { signal })),
    enabled: !!config, retry: false, gcTime: 0,
  });
  const impact = preview.data;
  const name = 'credential' in target ? target.credential.keyName : impact?.configurationName ?? target.configuration.configurationName;
  const complete = [impact?.executions, impact?.callAudits, impact?.scopedCredentials, impact?.costMappings]
    .every(count => typeof count === 'number' && Number.isSafeInteger(count) && count >= 0);
  const hasHistory = !!impact && (!!impact.executions || !!impact.callAudits);
  const ready = !config || (complete && !preview.isFetching && !preview.isError);

  async function confirm() {
    if (busy || !ready) return;
    setBusy(true);
    try {
      if ('credential' in target) {
        await executeWithAdmin(client => client.functionCredentials.deleteById(id));
      } else if (hasHistory) {
        await executeWithAdmin(client => client.functionConfigurations.update(id, { isEnabled: false }));
      } else {
        await executeWithAdmin(client => client.functionConfigurations.deleteById(id));
      }
      notify.success(hasHistory ? 'Configuration disabled' : `Function ${kind} deleted`);
      close();
      await reload();
    } catch (error) {
      notify.error(error, `Could not change this ${kind}. Refresh and review it before trying again.`);
      if (config) void preview.refetch();
    } finally {
      setBusy(false);
    }
  }

  return (
    <Modal opened onClose={() => { if (!busy) close(); }} title={`Review function ${kind}`}>
      <Stack>
        <Text fw={600}>{name} (#{id})</Text>
        {config && preview.isFetching && <Text>Checking dependent records…</Text>}
        {config && !preview.isFetching && !ready && <Alert color="red">Could not verify dependent records. Refresh before deleting.</Alert>}
        {config && ready && impact && (
          <Text>Scoped credentials {impact.scopedCredentials} · Price associations {impact.costMappings} · Executions {impact.executions} · Call audits {impact.callAudits}</Text>
        )}
        {ready && (hasHistory
          ? <Alert color="yellow">History prevents deletion. {config?.isEnabled ? 'Disable this function to stop new calls while preserving its history.' : 'This function is already disabled.'}</Alert>
          : <Text>{config
            ? 'Deleting this configuration permanently removes its scoped credentials and price associations.'
            : 'Deleting this credential permanently removes it and may interrupt function calls.'}</Text>)}
        <Group justify="flex-end">
          <Button variant="default" onClick={close} disabled={busy}>Cancel</Button>
          {ready && (!hasHistory || config?.isEnabled) && (
            <Button color={hasHistory ? 'orange' : 'red'} loading={busy} onClick={() => void confirm()}>
              {hasHistory ? 'Disable configuration' : `Delete ${kind}`}
            </Button>
          )}
        </Group>
      </Stack>
    </Modal>
  );
}
