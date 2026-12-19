'use client';

import { useState } from 'react';
import { Button, Group, Text } from '@mantine/core';
import type { VirtualKeyDto } from '@/lib/admin-api';
import { withAdminClient } from '@/lib/client/adminClient';
import { notify } from '@/lib/notifications';

export function WebAdminKeyAccess({ onEdit }: { onEdit: (key: VirtualKeyDto) => void }) {
  const [loading, setLoading] = useState(false);
  const editParent = async () => {
    setLoading(true);
    try {
      // Only the server can resolve the configured key. Names and group IDs are editable.
      const response = await fetch('/api/auth/ephemeral-key', { cache: 'no-store' });
      if (!response.ok) throw new Error('Could not verify the WebAdmin key. Check its configuration and balance.');
      const { virtualKeyId } = await response.json() as { virtualKeyId: unknown };
      if (virtualKeyId === null) {
        notify.warning('Open Chat to initialize the WebAdmin key, then return here to grant functions.');
        return;
      }
      if (typeof virtualKeyId !== 'number' || !Number.isSafeInteger(virtualKeyId) || virtualKeyId < 1) {
        throw new Error('Invalid WebAdmin key ID');
      }
      const key = await withAdminClient(client => client.virtualKeys.get(String(virtualKeyId)));
      onEdit(key);
    } catch (error) {
      notify.error(error, 'Could not open the WebAdmin key');
    } finally {
      setLoading(false);
    }
  };

  return (
    <Group justify="space-between">
      <Text size="sm" c="dimmed">Chat and Test Function use the WebAdmin key’s function grants.</Text>
      <Button variant="light" loading={loading} onClick={() => void editParent()}>Edit WebAdmin key</Button>
    </Group>
  );
}
