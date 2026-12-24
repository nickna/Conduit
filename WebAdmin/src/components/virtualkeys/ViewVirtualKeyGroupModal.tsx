'use client';

import { keyStatus } from '@/components/virtualkeys/keyStatus';

import {
  Modal,
  Stack,
  Group,
  Text,
  Badge,
  Button,
  Card,
  Table,
  LoadingOverlay,
  Alert,
} from '@mantine/core';
import {
  IconLayersLinked,
  IconKey,
  IconAlertCircle,
} from '@tabler/icons-react';
import { useQuery } from '@tanstack/react-query';
import { formatters } from '@/lib/utils/formatters';
import { getBalanceColor, getBalanceBadgeVariant } from '@/lib/utils/badge-helpers';
import type { VirtualKeyGroupDto } from '@/lib/admin-api';
import { withAdminClient } from '@/lib/client/adminClient';

interface ViewVirtualKeyGroupModalProps {
  opened: boolean;
  onClose: () => void;
  group: VirtualKeyGroupDto | null;
}

export function ViewVirtualKeyGroupModal({ opened, onClose, group }: ViewVirtualKeyGroupModalProps) {
  const groupId = group?.id;
  const { data: keys = [], isLoading: isLoadingKeys, error, refetch } = useQuery({
    queryKey: ['virtual-key-group-keys', groupId],
    gcTime: 0,
    enabled: opened && groupId !== undefined,
    queryFn: ({ signal }) => {
      if (groupId === undefined) throw new Error('Select a group.');
      return withAdminClient(client => client.virtualKeyGroups.getKeys(groupId, { signal }));
    },
  });

  if (!group) return null;

  return (
    <Modal
      opened={opened}
      onClose={onClose}
      title={
        <Group gap="sm">
          <IconLayersLinked size={20} />
          <Text fw={500}>Virtual Key Group Details</Text>
        </Group>
      }
      size="lg"
    >
      <Stack gap="lg">
        {/* Group Information */}
        <Card withBorder>
          <Stack gap="sm">
            <Group justify="space-between">
              <Text size="sm" c="dimmed">Group Name</Text>
              <Text fw={500}>{group.groupName}</Text>
            </Group>

            <Group justify="space-between">
              <Text size="sm" c="dimmed">Group ID</Text>
              <Text size="sm">#{group.id}</Text>
            </Group>

            {group.externalGroupId && (
              <Group justify="space-between">
                <Text size="sm" c="dimmed">External ID</Text>
                <Text size="sm">{group.externalGroupId}</Text>
              </Group>
            )}

            <Group justify="space-between">
              <Text size="sm" c="dimmed">Current Balance</Text>
              <Badge 
                color={getBalanceColor(group.balance)} 
                variant={getBalanceBadgeVariant(group.balance)}
                size="lg"
              >
                {formatters.currency(group.balance)}
              </Badge>
            </Group>

            <Group justify="space-between">
              <Text size="sm" c="dimmed">Lifetime Credits Added</Text>
              <Text size="sm">{formatters.currency(group.lifetimeCreditsAdded)}</Text>
            </Group>

            <Group justify="space-between">
              <Text size="sm" c="dimmed">Lifetime Spent</Text>
              <Text size="sm">{formatters.currency(group.lifetimeSpent)}</Text>
            </Group>

            <Group justify="space-between">
              <Text size="sm" c="dimmed">Created</Text>
              <Text size="sm">{formatters.date(group.createdAt)}</Text>
            </Group>
          </Stack>
        </Card>

        {/* Virtual Keys in Group */}
        <Card withBorder>
          <Stack gap="md">
            <Group justify="space-between">
              <Group gap="xs">
                <IconKey size={16} />
                <Text fw={500}>Virtual Keys</Text>
              </Group>
              <Badge color="gray" variant="light">
                {group.virtualKeyCount} {group.virtualKeyCount === 1 ? 'key' : 'keys'}
              </Badge>
            </Group>

            <div style={{ position: 'relative' }}>
              <LoadingOverlay visible={isLoadingKeys} />
              
              {error && (
                <Alert color="red" title="Unable to load this group’s keys">
                  <Button variant="light" onClick={() => void refetch()}>Retry</Button>
                </Alert>
              )}
              {!error && !isLoadingKeys && keys.length > 0 && (
                <Table>
                  <Table.Thead>
                    <Table.Tr>
                      <Table.Th>Key Name</Table.Th>
                      <Table.Th>Status</Table.Th>
                      <Table.Th>Created</Table.Th>
                    </Table.Tr>
                  </Table.Thead>
                  <Table.Tbody>
                    {keys.map((key) => (
                      <Table.Tr key={key.id}>
                        <Table.Td>{key.keyName}</Table.Td>
                        <Table.Td>
                          <Badge color={keyStatus(key) === 'Active' ? 'green' : 'red'} variant="light" size="sm">
                            {keyStatus(key)}
                          </Badge>
                        </Table.Td>
                        <Table.Td>
                          <Text size="sm" c="dimmed">
                            {formatters.date(key.createdAt)}
                          </Text>
                        </Table.Td>
                      </Table.Tr>
                    ))}
                  </Table.Tbody>
                </Table>
              )}
              {!error && !isLoadingKeys && !keys.length && (
                <Text c="dimmed" ta="center" py="md">
                  No virtual keys in this group
                </Text>
              )}
            </div>
          </Stack>
        </Card>

        {/* Balance Warning */}
        {group.balance <= 0 && (
          <Alert icon={<IconAlertCircle size={16} />} color="red" variant="light">
            <Text size="sm">
              This group has insufficient balance. Virtual keys in this group may not function properly.
              Please add credits to restore functionality.
            </Text>
          </Alert>
        )}

        <Group justify="flex-end">
          <Button onClick={onClose}>Close</Button>
        </Group>
      </Stack>
    </Modal>
  );
}
