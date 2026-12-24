'use client';

import {
  Stack,
  Title,
  Text,
  Card,
  Group,
  Button,
  TextInput,
  Table,
  Badge,
  ActionIcon,
  Menu,
  rem,
  LoadingOverlay,
  Alert,
} from '@mantine/core';
import {
  IconPlus,
  IconSearch,
  IconCreditCard,
  IconAlertCircle,
  IconEye,
  IconDotsVertical,
  IconCash,
  IconLayersLinked,
  IconHistory,
  IconPencil,
} from '@tabler/icons-react';
import { TablePagination } from '@/components/common/TablePagination';
import { usePaginatedData } from '@/hooks/usePaginatedData';
import { StatCardGrid } from '@/components/common/StatCardGrid';
import { useState, useEffect, useRef } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useDisclosure } from '@mantine/hooks';
import { useSearchParams } from 'next/navigation';
import { formatters } from '@/lib/utils/formatters';
import { getBalanceColor, getBalanceBadgeVariant } from '@/lib/utils/badge-helpers';
import type { VirtualKeyGroupDto } from '@/lib/admin-api';
import { withAdminClient } from '@/lib/client/adminClient';

// Import modals lazily
import { 
  LazyCreateVirtualKeyGroupModal as CreateVirtualKeyGroupModal,
  LazyViewVirtualKeyGroupModal as ViewVirtualKeyGroupModal,
  LazyEditVirtualKeyGroupModal as EditVirtualKeyGroupModal,
  LazyAddCreditsModal as AddCreditsModal,
  LazyTransactionHistoryModal as TransactionHistoryModal,
} from '@/components/lazy/LazyModals';

export default function VirtualKeyGroupsPage() {
  const { data: groups, isLoading, error, refetch: fetchGroups } = useQuery({
    queryKey: ['virtual-key-groups', 'all'],
    queryFn: ({ signal }) => withAdminClient(client => client.virtualKeyGroups.listAll({ signal })),
  });
  const [searchQuery, setSearchQuery] = useState('');
  const [dialog, setDialog] = useState<{
    kind: 'view' | 'edit' | 'credits' | 'history';
    group: VirtualKeyGroupDto;
  } | null>(null);
  const [createModalOpened, { open: openCreateModal, close: closeCreateModal }] = useDisclosure(false);
  const linkedId = useSearchParams().get('groupId');
  const consumedLink = useRef<string | null>(null);

  // A background list refresh must never retarget an open operation.
  useEffect(() => {
    if (!linkedId) {
      consumedLink.current = null;
      return;
    }
    if (consumedLink.current === linkedId || dialog || createModalOpened) return;
    const group = groups?.find(g => String(g.id) === linkedId);
    if (group) {
      consumedLink.current = linkedId;
      setDialog({ kind: 'view', group });
    }
  }, [linkedId, groups, dialog, createModalOpened]);

  const closeDialog = () => setDialog(null);

  // Filter groups based on search
  const filteredGroups = (groups ?? []).filter((group) => {
    if (!searchQuery) return true;
    
    const query = searchQuery.toLowerCase();
    return (
      group.groupName.toLowerCase().includes(query) ||
      group.id.toString().includes(query) ||
      (group.externalGroupId?.toLowerCase().includes(query) ?? false)
    );
  });

  const paging = usePaginatedData(filteredGroups);

  // Calculate statistics
  const stats = {
    totalGroups: filteredGroups.length,
    totalBalance: filteredGroups.reduce((sum, g) => sum + g.balance, 0),
    zeroBalanceGroups: filteredGroups.filter(g => g.balance <= 0).length,
  };

  const statCards = [
    {
      title: 'Total Groups',
      value: stats.totalGroups,
      icon: IconLayersLinked,
      color: 'blue',
    },
    {
      title: 'Total Balance',
      value: formatters.currency(stats.totalBalance, { precision: 2 }),
      icon: IconCreditCard,
      color: 'green',
    },
    {
      title: 'Zero Balance Groups',
      value: stats.zeroBalanceGroups,
      icon: IconAlertCircle,
      color: 'red',
    },
  ];

  if (error && !groups) {
    return (
      <Stack gap="xl">
        <div>
          <Title order={1}>Virtual Key Groups</Title>
          <Text c="dimmed">Manage balance and credits for virtual key groups</Text>
        </div>
        
        <Alert 
          icon={<IconAlertCircle size={16} />} 
          title="Error loading virtual key groups"
          color="red"
        >
          <Button variant="light" onClick={() => void fetchGroups()}>Retry</Button>
        </Alert>
      </Stack>
    );
  }

  return (
    <Stack gap="xl">
      {error && (
        <Alert color="orange" title="Could not refresh group balances">
          <Button variant="light" onClick={() => void fetchGroups()}>Retry</Button>
        </Alert>
      )}
      <Group justify="space-between">
        <div>
          <Title order={1}>Virtual Key Groups</Title>
          <Text c="dimmed">Manage balance and credits for virtual key groups</Text>
        </div>

        <Button
          leftSection={<IconPlus size={16} />}
          onClick={openCreateModal}
        >
          Create Group
        </Button>
      </Group>

      {/* Statistics Cards */}
      <StatCardGrid items={statCards} cols={{ base: 1, sm: 3 }} />

      {/* Groups Table */}
      <Card>
        <Card.Section p="md" withBorder>
          <Group justify="space-between">
            <Text fw={600}>Groups</Text>
            <TextInput
              placeholder="Search by name or ID..."
              leftSection={<IconSearch size={16} />}
              value={searchQuery}
              onChange={(e) => { setSearchQuery(e.currentTarget.value); paging.handlePageChange(1); }}
              w={300}
            />
          </Group>
        </Card.Section>

        <Card.Section p="md" pt={0} style={{ position: 'relative' }}>
          <LoadingOverlay visible={isLoading} overlayProps={{ radius: 'sm', blur: 2 }} />
          
          <Table verticalSpacing="sm">
            <Table.Thead>
              <Table.Tr>
                <Table.Th>Group Name</Table.Th>
                <Table.Th>Group ID</Table.Th>
                <Table.Th>Current Balance</Table.Th>
                <Table.Th>Lifetime Credits</Table.Th>
                <Table.Th>Lifetime Spent</Table.Th>
                <Table.Th>Keys</Table.Th>
                <Table.Th />
              </Table.Tr>
            </Table.Thead>
            <Table.Tbody>
              {filteredGroups.length > 0 ? (
                paging.paginatedData.map((group) => (
                  <Table.Tr key={group.id}>
                    <Table.Td fw={500}>{group.groupName}</Table.Td>
                    <Table.Td>
                      <Stack gap={2}>
                        <Text size="sm">#{group.id}</Text>
                        {group.externalGroupId && (
                          <Text size="xs" c="dimmed">
                            Ext: {group.externalGroupId}
                          </Text>
                        )}
                      </Stack>
                    </Table.Td>
                    <Table.Td>
                      <Badge 
                        color={getBalanceColor(group.balance)} 
                        variant={getBalanceBadgeVariant(group.balance)}
                      >
                        {formatters.currency(group.balance)}
                      </Badge>
                    </Table.Td>
                    <Table.Td>{formatters.currency(group.lifetimeCreditsAdded)}</Table.Td>
                    <Table.Td>{formatters.currency(group.lifetimeSpent)}</Table.Td>
                    <Table.Td>
                      <Badge color="gray" variant="light">
                        {group.virtualKeyCount} {group.virtualKeyCount === 1 ? 'key' : 'keys'}
                      </Badge>
                    </Table.Td>
                    <Table.Td>
                      <Group gap={0} justify="flex-end">
                        <Menu position="bottom-end" withinPortal>
                          <Menu.Target>
                            <ActionIcon variant="subtle" color="gray" size="sm">
                              <IconDotsVertical style={{ width: rem(16), height: rem(16) }} />
                            </ActionIcon>
                          </Menu.Target>
                          <Menu.Dropdown>
                            <Menu.Item
                              leftSection={<IconEye style={{ width: rem(14), height: rem(14) }} />}
                              onClick={() => setDialog({ kind: 'view', group })}
                            >
                              View Details
                            </Menu.Item>
                            <Menu.Item
                              leftSection={<IconPencil style={{ width: rem(14), height: rem(14) }} />}
                              onClick={() => setDialog({ kind: 'edit', group })}
                            >
                              Edit Group &amp; Limits
                            </Menu.Item>
                            <Menu.Item
                              leftSection={<IconHistory style={{ width: rem(14), height: rem(14) }} />}
                              onClick={() => setDialog({ kind: 'history', group })}
                            >
                              Transaction History
                            </Menu.Item>
                            <Menu.Item
                              leftSection={<IconCash style={{ width: rem(14), height: rem(14) }} />}
                              onClick={() => setDialog({ kind: 'credits', group })}
                              color={group.balance <= 0 ? 'red' : undefined}
                            >
                              Add Credits
                            </Menu.Item>
                          </Menu.Dropdown>
                        </Menu>
                      </Group>
                    </Table.Td>
                  </Table.Tr>
                ))
              ) : (
                <Table.Tr>
                  <Table.Td colSpan={7}>
                    <Text ta="center" py="xl" c="dimmed">
                      {searchQuery ? 'No groups found matching your search' : 'No virtual key groups found'}
                    </Text>
                  </Table.Td>
                </Table.Tr>
              )}
            </Table.Tbody>
          </Table>
          {paging.totalItems > 0 && (
            <TablePagination total={paging.totalItems} page={paging.page} pageSize={paging.pageSize}
              onPageChange={paging.handlePageChange} onPageSizeChange={paging.handlePageSizeChange} />
          )}
        </Card.Section>
      </Card>

      {/* Modals */}
      <CreateVirtualKeyGroupModal
        opened={createModalOpened}
        onClose={closeCreateModal}
        onSuccess={() => void fetchGroups()}
      />

      {dialog?.kind === 'view' && (
        <ViewVirtualKeyGroupModal opened onClose={closeDialog} group={dialog.group} />
      )}
      {dialog?.kind === 'edit' && (
        <EditVirtualKeyGroupModal opened onClose={closeDialog} group={dialog.group} onSuccess={() => void fetchGroups()} />
      )}
      {dialog?.kind === 'credits' && (
        <AddCreditsModal
          opened
          onClose={closeDialog}
          group={groups?.find(group => group.id === dialog.group.id) ?? dialog.group}
          onSuccess={() => void fetchGroups()}
        />
      )}
      {dialog?.kind === 'history' && (
        <TransactionHistoryModal opened onClose={closeDialog} group={dialog.group} />
      )}
    </Stack>
  );
}
