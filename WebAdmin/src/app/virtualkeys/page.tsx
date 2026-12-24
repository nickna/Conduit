'use client';

import { keyStatus } from '@/components/virtualkeys/keyStatus';

import {
  Stack,
  Title,
  Text,
  Group,
  Button,
  Card,
  LoadingOverlay,
  Alert,
  Menu,
  rem,
  TextInput,
} from '@mantine/core';
import {
  IconKey,
  IconPlus,
  IconUsers,
  IconAlertCircle,
  IconDownload,
  IconFileTypeCsv,
  IconJson,
  IconSearch,
  IconLayersLinked,
} from '@tabler/icons-react';
import { StatCardGrid } from '@/components/common/StatCardGrid';
import { useState, useCallback, useMemo } from 'react';
import { useQuery } from '@tanstack/react-query';
import { WebAdminKeyAccess } from '@/components/virtualkeys/WebAdminKeyAccess';
import { useDisclosure } from '@mantine/hooks';
import { VirtualKeysTable } from '@/components/virtualkeys/VirtualKeysTable';
import { 
  LazyCreateVirtualKeyModal as CreateVirtualKeyModal,
  LazyEditVirtualKeyModal as EditVirtualKeyModal,
  LazyViewVirtualKeyModal as ViewVirtualKeyModal
} from '@/components/lazy/LazyModals';
import { exportToCSV, exportToJSON, formatDateForExport } from '@/lib/utils/export';
import { notify } from '@/lib/notifications';
import { TablePagination } from '@/components/common/TablePagination';
import { usePaginatedData } from '@/hooks/usePaginatedData';
import type { VirtualKeyDto } from '@/lib/admin-api';
import { withAdminClient } from '@/lib/client/adminClient';

export default function VirtualKeysPage() {
  const [createModalOpened, { open: openCreateModal, close: closeCreateModal }] = useDisclosure(false);
  const [editModalOpened, { open: openEditModal, close: closeEditModal }] = useDisclosure(false);
  const [viewModalOpened, { open: openViewModal, close: closeViewModal }] = useDisclosure(false);
  const [selectedKey, setSelectedKey] = useState<VirtualKeyDto | null>(null);
  const [searchQuery, setSearchQuery] = useState('');
  // Search, aggregate counts and exports operate on the entire collection.
  const keys = useQuery({
    queryKey: ['virtual-keys', 'all'],
    queryFn: ({ signal }) => withAdminClient(client => client.virtualKeys.listAll({ signal })),
  });
  const groups = useQuery({
    queryKey: ['virtual-key-groups', 'all'],
    queryFn: ({ signal }) => withAdminClient(client => client.virtualKeyGroups.listAll({ signal })),
  });
  const { data: virtualKeys = [], refetch: fetchVirtualKeys } = keys;
  const { data: virtualKeyGroups = [], refetch: fetchVirtualKeyGroups } = groups;
  const isLoading = keys.isLoading || groups.isLoading;
  const error = keys.error ?? groups.error;

  // Filter virtual keys based on search query
  const filteredKeys = virtualKeys.filter((key) => {
    if (!searchQuery) return true;
    
    const query = searchQuery.toLowerCase();
    return (
      key.keyName.toLowerCase().includes(query) ||
      (key.keyPrefix?.toLowerCase().includes(query) ?? false) ||
      key.id.toString().toLowerCase().includes(query) ||
      key.virtualKeyGroupId.toString().includes(query) ||
      (key.metadata && JSON.stringify(key.metadata).toLowerCase().includes(query))
    );
  });

  // Use pagination hook
  const {
    paginatedData,
    page,
    pageSize,
    totalItems,
    handlePageChange,
    handlePageSizeChange,
  } = usePaginatedData(filteredKeys);

  // Calculate statistics based on filtered data (not paginated)
  const stats = useMemo(() => filteredKeys ? {
    totalKeys: filteredKeys.length,
    activeKeys: filteredKeys.filter((k) => keyStatus(k) === 'Active').length,
    totalGroups: new Set(filteredKeys.map((k) => k.virtualKeyGroupId)).size,
  } : null, [filteredKeys]);

  const handleEdit = useCallback((key: VirtualKeyDto) => {
    setSelectedKey(key);
    openEditModal();
  }, [openEditModal]);

  const handleView = useCallback((key: VirtualKeyDto) => {
    setSelectedKey(key);
    openViewModal();
  }, [openViewModal]);

  const handleDelete = useCallback(async (keyId: string) => {
    try {
      await withAdminClient(client => 
        client.virtualKeys.delete(keyId)
      );
      
      notify.success('Virtual key deleted successfully');
      void fetchVirtualKeys();
    } catch {
      notify.error(new Error('Failed to delete virtual key'));
    }
  }, [fetchVirtualKeys]);


  const handleExportCSV = useCallback(() => {
    if (!filteredKeys || filteredKeys.length === 0) {
      notify.warning('There are no virtual keys to export', 'No data to export');
      return;
    }

    // Create a map for quick balance lookup
    const groupBalanceMap = new Map<number, number>();
    virtualKeyGroups?.forEach(group => {
      groupBalanceMap.set(group.id, group.balance);
    });

    const exportData = filteredKeys.map((key) => ({
      name: key.keyName,
      keyPrefix: key.keyPrefix ?? 'N/A',
      virtualKeyGroupId: key.virtualKeyGroupId,
      currentBalance: groupBalanceMap.get(key.virtualKeyGroupId) ?? null,
      status: keyStatus(key),
      createdAt: formatDateForExport(key.createdAt),
      allowedModels: key.allowedModels?.join(',') ?? '',
      expirationDate: key.expiresAt ? formatDateForExport(key.expiresAt) : '',
      rateLimitRpm: key.rateLimitRpm ?? '',
      rateLimitRpd: key.rateLimitRpd ?? '',
    }));

    exportToCSV(
      exportData,
      `virtual-keys-${new Date().toISOString().split('T')[0]}`,
      [
        { key: 'name', label: 'Name' },
        { key: 'keyPrefix', label: 'Key Prefix' },
        { key: 'virtualKeyGroupId', label: 'Group ID' },
        { key: 'currentBalance', label: 'Current Balance' },
        { key: 'status', label: 'Status' },
        { key: 'createdAt', label: 'Created At' },
        { key: 'allowedModels', label: 'Allowed Models' },
        { key: 'expirationDate', label: 'Expiration Date' },
        { key: 'rateLimitRpm', label: 'Rate Limit (RPM)' },
        { key: 'rateLimitRpd', label: 'Rate Limit (RPD)' },
      ]
    );

    notify.success(`Exported ${filteredKeys.length} virtual keys`, 'Export successful');
  }, [filteredKeys, virtualKeyGroups]);

  const handleExportJSON = useCallback(() => {
    if (!filteredKeys || filteredKeys.length === 0) {
      notify.warning('There are no virtual keys to export', 'No data to export');
      return;
    }

    // Create a map for quick balance lookup
    const groupBalanceMap = new Map<number, number>();
    virtualKeyGroups?.forEach(group => {
      groupBalanceMap.set(group.id, group.balance);
    });

    // Enrich the keys data with balance information
    const enrichedKeys = filteredKeys.map(key => ({
      ...key,
      currentBalance: groupBalanceMap.get(key.virtualKeyGroupId) ?? null
    }));

    exportToJSON(
      enrichedKeys,
      `virtual-keys-${new Date().toISOString().split('T')[0]}`
    );

    notify.success(`Exported ${filteredKeys.length} virtual keys`, 'Export successful');
  }, [filteredKeys, virtualKeyGroups]);

  const statCards = useMemo(() => stats ? [
    {
      title: 'Total Keys',
      value: stats.totalKeys,
      icon: IconKey,
      color: 'blue',
    },
    {
      title: 'Active Keys',
      value: stats.activeKeys,
      icon: IconUsers,
      color: 'green',
    },
    {
      title: 'Total Groups',
      value: stats.totalGroups,
      icon: IconLayersLinked,
      color: 'orange',
    },
  ] : [], [stats]);

  if (error) {
    return (
      <Stack gap="xl">
        <div>
          <Title order={1}>Virtual Keys</Title>
          <Text c="dimmed">Manage API keys and access control</Text>
        </div>
        
        <Alert 
          icon={<IconAlertCircle size={16} />} 
          title="Error loading virtual keys"
          color="red"
        >
          {error instanceof Error ? error.message : 'Failed to load virtual keys. Please try again.'}
        </Alert>
      </Stack>
    );
  }

  return (
    <Stack gap="xl">
        <Group justify="space-between">
          <div>
            <Title order={1}>Virtual Keys</Title>
            <Text c="dimmed">Manage API keys and access control</Text>
          </div>

        <Group>
          <Menu shadow="md" width={200}>
            <Menu.Target>
              <Button disabled={isLoading} variant="light" leftSection={<IconDownload size={16} />}>
                Export
              </Button>
            </Menu.Target>

            <Menu.Dropdown>
              <Menu.Item
                leftSection={<IconFileTypeCsv style={{ width: rem(14), height: rem(14) }} />}
                onClick={handleExportCSV}
              >
                Export as CSV
              </Menu.Item>
              <Menu.Item
                leftSection={<IconJson style={{ width: rem(14), height: rem(14) }} />}
                onClick={handleExportJSON}
              >
                Export as JSON
              </Menu.Item>
            </Menu.Dropdown>
          </Menu>

          <Button
            leftSection={<IconPlus size={16} />}
            onClick={openCreateModal}
          >
            Create Virtual Key
          </Button>
        </Group>
      </Group>

      {/* Statistics Cards */}
      <StatCardGrid items={statCards} />

      <WebAdminKeyAccess onEdit={handleEdit} />

      {/* Virtual Keys Table */}
      <Card>
        <Card.Section p="md" withBorder>
          <Group justify="space-between">
            <Text fw={600}>Virtual Keys</Text>
            <Text size="sm" c="dimmed">
              {stats && `${stats.totalKeys} key${stats.totalKeys !== 1 ? 's' : ''} total`}
              {searchQuery && virtualKeys && ` (${virtualKeys.length} total)`}
            </Text>
          </Group>
        </Card.Section>

        <Card.Section p="md">
          <TextInput
            placeholder="Search by name, key prefix, group ID, or metadata..."
            leftSection={<IconSearch size={16} />}
            value={searchQuery}
            onChange={(e) => setSearchQuery(e.currentTarget.value)}
            mb="md"
          />
        </Card.Section>

        <Card.Section p="md" pt={0} style={{ position: 'relative' }}>
          <LoadingOverlay visible={isLoading} overlayProps={{ radius: 'sm', blur: 2 }} />
          <VirtualKeysTable 
            onEdit={handleEdit} 
            onView={handleView} 
            data={paginatedData} 
            groups={virtualKeyGroups}
            onDelete={(id: string) => { void handleDelete(id); }} 
          />
          {filteredKeys.length > 0 && (
            <TablePagination
              total={totalItems}
              page={page}
              pageSize={pageSize}
              onPageChange={handlePageChange}
              onPageSizeChange={handlePageSizeChange}
            />
          )}
        </Card.Section>
      </Card>

      {/* Create Virtual Key Modal */}
      <CreateVirtualKeyModal
        opened={createModalOpened}
        onClose={closeCreateModal}
        onSuccess={() => {
          void fetchVirtualKeys();
          void fetchVirtualKeyGroups();
        }}
      />

      <EditVirtualKeyModal
        opened={editModalOpened}
        onClose={closeEditModal}
        virtualKey={selectedKey}
        onSuccess={() => void fetchVirtualKeys()}
      />

      <ViewVirtualKeyModal
        opened={viewModalOpened}
        onClose={closeViewModal}
        virtualKey={selectedKey}
        virtualKeyGroup={virtualKeyGroups.find((group) => group.id === selectedKey?.virtualKeyGroupId)}
      />
    </Stack>
  );
}
