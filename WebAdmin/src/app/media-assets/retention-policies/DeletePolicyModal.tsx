'use client';

import { useCallback, useEffect, useState } from 'react';
import { Alert, Button, Group, Loader, Modal, NativeSelect, Stack, Text } from '@mantine/core';
import type { MediaRetentionPolicy } from '@/lib/admin-api';
import { withAdminClient } from '@/lib/client/adminClient';
import { notify } from '@/lib/notifications';

interface DeletePolicyModalProps {
  policy: MediaRetentionPolicy;
  policies: MediaRetentionPolicy[];
  onClose: () => void;
}

export function DeletePolicyModal({ policy, policies, onClose }: DeletePolicyModalProps) {
  const [groups, setGroups] = useState<number[] | null>(null);
  const [replacementId, setReplacementId] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState(false);
  const candidates = policies.filter(item => item.isActive && item.id !== policy.id);
  const replacement = candidates.find(item => String(item.id) === replacementId);

  const loadGroups = useCallback(async () => {
    setGroups(null);
    setError(false);
    try {
      const detail = await withAdminClient(client => client.media.getRetentionPolicy(policy.id));
      if (detail.isDefault || !Array.isArray(detail.virtualKeyGroups)) {
        setError(true);
        return;
      }
      const ids = detail.virtualKeyGroups.map(group => group.id);
      const validIds = ids.filter((id): id is number => typeof id === 'number' && Number.isInteger(id) && id > 0);
      if (validIds.length !== ids.length) setError(true);
      else setGroups(validIds);
    } catch {
      setError(true);
    }
  }, [policy.id]);

  useEffect(() => { void loadGroups(); }, [loadGroups]);

  const reassign = async (groupId: number) => {
    if (!replacement || busy) return;
    setBusy(true);
    try {
      await withAdminClient(client => client.media.assignRetentionPolicyToGroup(replacement.id, groupId));
      notify.success(`Group #${groupId} now uses ${replacement.name}`);
    } catch (cause) {
      notify.error(cause, 'Unable to confirm reassignment');
    } finally {
      await loadGroups();
      setBusy(false);
    }
  };

  const remove = async () => {
    if (busy || groups?.length !== 0 || policy.isDefault) return;
    setBusy(true);
    try {
      await withAdminClient(client => client.media.deleteRetentionPolicy(policy.id));
      notify.success(`Policy "${policy.name}" deleted`);
      onClose();
    } catch (cause) {
      notify.error(cause, 'Unable to delete policy');
      await loadGroups();
      setBusy(false);
    }
  };

  return (
    <Modal opened onClose={() => { if (!busy) onClose(); }} title={`Delete policy “${policy.name}”`}>
      <Stack>
        {error && <Alert color="red">Unable to verify that this policy can be deleted. Refresh the policy list.</Alert>}
        {!groups && !error && <Loader aria-label="Checking assigned groups" />}
        {groups && groups.length > 0 && (
          <>
            <Text>Move each assigned group before deleting this policy. Reassignment changes retention and quotas immediately.</Text>
            {candidates.length === 0 ? (
              <Alert color="yellow">Create or activate another policy first.</Alert>
            ) : (
              <NativeSelect
                label="Replacement policy"
                value={replacementId}
                onChange={event => setReplacementId(event.currentTarget.value)}
                disabled={busy}
                data={[
                  { value: '', label: 'Select an active policy' },
                  ...candidates.map(item => ({ value: String(item.id), label: item.name })),
                ]}
              />
            )}
            {groups.map(id => (
              <Group key={id} justify="space-between">
                <Text>Group #{id}</Text>
                <Button size="xs" variant="light" disabled={!replacement || busy} onClick={() => void reassign(id)}>
                  Move group #{id}{replacement && ` to ${replacement.name}`}
                </Button>
              </Group>
            ))}
          </>
        )}
        {groups?.length === 0 && <Text>No groups are assigned. Deleting this policy cannot be undone.</Text>}
        <Group justify="flex-end">
          <Button variant="default" onClick={onClose} disabled={busy}>Close</Button>
          <Button color="red" disabled={busy || groups?.length !== 0 || policy.isDefault} onClick={() => void remove()}>
            Delete policy
          </Button>
        </Group>
      </Stack>
    </Modal>
  );
}
