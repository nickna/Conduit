'use client';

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
  IconServer,
  IconPlus,
  IconCircleCheck,
  IconRefresh,
  IconAlertCircle,
  IconDownload,
  IconFileTypeCsv,
  IconJson,
  IconSearch,
} from '@tabler/icons-react';
import { StatCardGrid } from '@/components/common/StatCardGrid';
import { useState } from 'react';
import { useProviders } from '@/hooks/useProviderApi';
import { ProvidersTable } from '@/components/providers/ProvidersTable';
import { notify } from '@/lib/notifications';
import { useRouter } from 'next/navigation';
import { exportToCSV, exportToJSON, formatDateForExport } from '@/lib/utils/export';
import { TablePagination } from '@/components/common/TablePagination';
import { usePaginatedData } from '@/hooks/usePaginatedData';
import { ApiKeyTestResult, type ProviderDto } from '@/lib/admin-api';
import { withAdminClient } from '@/lib/client/adminClient';
import { getProviderDisplayName } from '@/lib/utils/providerTypeUtils';

export default function ProvidersPage() {
  const router = useRouter();
  const [searchQuery, setSearchQuery] = useState('');
  const { providers, isLoading, error, refetch: fetchProviders } = useProviders();
  const [testingProviders, setTestingProviders] = useState<Set<number>>(new Set());

  const handleTestProvider = async (providerId: number) => {
    setTestingProviders(prev => new Set(prev).add(providerId));
    try {
      const result = await withAdminClient(client => 
        client.providers.testConnectionById(providerId)
      );
      
      if (result.result === ApiKeyTestResult.SUCCESS) {
        notify.success(result.message ?? 'Provider is working correctly', 'Connection Successful');
      } else {
        notify.error(new Error(result.message ?? 'Failed to connect to provider'), 'Connection Failed');
      }
    } catch {
      notify.error(new Error('Failed to test provider connection'));
    } finally {
      setTestingProviders(prev => {
        const newSet = new Set(prev);
        newSet.delete(providerId);
        return newSet;
      });
    }
  };

  const handleDelete = async (providerId: number) => {
    try {
      await withAdminClient(client => 
        client.providers.deleteById(providerId)
      );
      notify.success('Provider deleted successfully');
      void fetchProviders();
    } catch {
      notify.error(new Error('Failed to delete provider'));
    }
  };

  // Filter providers based on search query
  const filteredProviders = providers.filter((provider) => {
    if (!searchQuery) return true;
    
    const query = searchQuery.toLowerCase();
    const displayName = provider.providerType ? getProviderDisplayName(provider.providerType) : 'Unknown Provider';
    
    return (
      displayName.toLowerCase().includes(query) ||
      (provider.providerName?.toLowerCase().includes(query) ?? false) ||
      (provider.id?.toString().toLowerCase().includes(query) ?? false) ||
      (provider.baseUrl?.toLowerCase().includes(query) ?? false)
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
  } = usePaginatedData(filteredProviders);

  const stats = {
    totalProviders: filteredProviders.length,
    activeProviders: filteredProviders.filter((p) => p.isEnabled).length,
  };

  const handleEdit = (provider: ProviderDto) => {
    router.push(`/llm-providers/edit/${provider.id}`);
  };


  const handleExportCSV = () => {
    if (filteredProviders.length === 0) {
      notify.warning('There are no providers to export', 'No data to export');
      return;
    }

    const exportData = filteredProviders.map((provider) => {
      const displayName = provider.providerType ? getProviderDisplayName(provider.providerType) : 'Unknown Provider';

      return {
        name: provider.providerName ?? displayName,
        type: displayName,
        status: provider.isEnabled ? 'Enabled' : 'Disabled',
        endpoint: provider.baseUrl ?? '',
        createdAt: formatDateForExport(provider.createdAt),
      };
    });

    exportToCSV(
      exportData,
      `providers-${new Date().toISOString().split('T')[0]}`,
      [
        { key: 'name', label: 'Provider Name' },
        { key: 'type', label: 'Type' },
        { key: 'status', label: 'Status' },
        { key: 'endpoint', label: 'Endpoint' },
        { key: 'createdAt', label: 'Created At' },
      ]
    );

    notify.success(`Exported ${filteredProviders.length} providers`, 'Export successful');
  };

  const handleExportJSON = () => {
    if (filteredProviders.length === 0) {
      notify.warning('There are no providers to export', 'No data to export');
      return;
    }

    exportToJSON(
      filteredProviders,
      `providers-${new Date().toISOString().split('T')[0]}`
    );

    notify.success(`Exported ${filteredProviders.length} providers`, 'Export successful');
  };

  // Note: per-provider health is not continuously monitored, so there are no
  // "Healthy"/"Unhealthy" cards here — use Test Connection for an on-demand check
  const statCards = [
    {
      title: 'Total Providers',
      value: stats.totalProviders,
      icon: IconServer,
      color: 'blue',
    },
    {
      title: 'Active',
      value: stats.activeProviders,
      icon: IconCircleCheck,
      color: 'green',
    },
  ];

  if (error) {
    return (
      <Stack gap="xl">
        <div>
          <Title order={1}>LLM Providers</Title>
          <Text c="dimmed">Manage provider configurations and connections</Text>
        </div>
        
        <Alert 
          icon={<IconAlertCircle size={16} />} 
          title="Error loading providers"
          color="red"
        >
          {error.message}
        </Alert>
      </Stack>
    );
  }

  return (
    <Stack gap="xl">
      <Group justify="space-between">
        <div>
          <Title order={1}>LLM Providers</Title>
          <Text c="dimmed">Manage provider configurations and connections</Text>
        </div>

        <Group>
          <Button
            variant="light"
            leftSection={<IconRefresh size={16} />}
            onClick={() => void fetchProviders()}
            loading={isLoading}
          >
            Refresh
          </Button>

          <Menu shadow="md" width={200}>
            <Menu.Target>
              <Button variant="light" leftSection={<IconDownload size={16} />}>
                Export
              </Button>
            </Menu.Target>

            <Menu.Dropdown>
              <Menu.Item
                leftSection={<IconFileTypeCsv style={{ width: rem(14), height: rem(14) }} />}
                onClick={() => void handleExportCSV()}
              >
                Export as CSV
              </Menu.Item>
              <Menu.Item
                leftSection={<IconJson style={{ width: rem(14), height: rem(14) }} />}
                onClick={() => void handleExportJSON()}
              >
                Export as JSON
              </Menu.Item>
            </Menu.Dropdown>
          </Menu>

          <Button
            leftSection={<IconPlus size={16} />}
            onClick={() => router.push('/llm-providers/add')}
          >
            Add Provider
          </Button>
        </Group>
      </Group>

      {/* Statistics Cards */}
      <StatCardGrid items={statCards} cols={{ base: 1, sm: 2 }} />

      {/* Providers Table */}
      <Card>
        <Card.Section p="md" withBorder>
          <Group justify="space-between">
            <Text fw={600}>Configured Providers</Text>
            <Text size="sm" c="dimmed">
              {stats.totalProviders} provider{stats.totalProviders !== 1 ? 's' : ''} total
              {searchQuery && providers && ` (${providers.length} total)`}
            </Text>
          </Group>
        </Card.Section>

        <Card.Section p="md">
          <TextInput
            placeholder="Search by name, type, endpoint..."
            leftSection={<IconSearch size={16} />}
            value={searchQuery}
            onChange={(e) => setSearchQuery(e.currentTarget.value)}
            mb="md"
          />
        </Card.Section>

        <Card.Section p="md" pt={0} style={{ position: 'relative' }}>
          <LoadingOverlay visible={isLoading} overlayProps={{ radius: 'sm', blur: 2 }} />
          <ProvidersTable 
            data={paginatedData}
            onEdit={handleEdit}
            onTest={(providerId: number) => void handleTestProvider(providerId)}
            onDelete={(providerId: number) => void handleDelete(providerId)}
            testingProviders={testingProviders}
          />
          {filteredProviders.length > 0 && (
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

    </Stack>
  );
}
