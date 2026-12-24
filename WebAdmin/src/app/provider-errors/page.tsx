'use client';

import {
  Stack,
  Title,
  Text,
  Group,
  Card,
  LoadingOverlay,
  Alert,
  Select,
  ActionIcon,
  Tooltip,
} from '@mantine/core';
import {
  IconAlertCircle,
  IconRefresh,
  IconAlertTriangle,
  IconCircleX,
} from '@tabler/icons-react';
import { useState } from 'react';
import { notify } from '@/lib/notifications';
import { ProviderErrorDashboard } from '@/components/provider-errors/ProviderErrorDashboard';
import { ProviderErrorTable } from '@/components/provider-errors/ProviderErrorTable';
import { RecentErrorsList } from '@/components/provider-errors/RecentErrorsList';
import { useProviderErrors } from '@/hooks/useProviderErrors';

const TIME_WINDOWS = [
  { value: '1', label: 'Last 1 hour' },
  { value: '6', label: 'Last 6 hours' },
  { value: '24', label: 'Last 24 hours' },
  { value: '168', label: 'Last 7 days' },
];

export default function ProviderErrorsPage() {
  const [timeWindow, setTimeWindow] = useState('24');
  const [isRefreshing, setIsRefreshing] = useState(false);
  
  const {
    stats,
    summaries,
    recentErrors,
    isLoading,
    error,
    refetch,
  } = useProviderErrors(parseInt(timeWindow));

  const handleRefresh = async () => {
    setIsRefreshing(true);
    const loaded = await refetch();
    setIsRefreshing(false);
    if (loaded) notify.success('Provider error data has been refreshed', 'Refreshed');
  };

  return (
    <Stack>
      <LoadingOverlay visible={isLoading} />
      
      <Group justify="space-between" align="flex-end">
        <div>
          <Title order={2}>Provider Error Monitoring</Title>
          <Text size="sm" c="dimmed" mt={4}>
            Monitor and manage API provider errors and key health
          </Text>
        </div>
        
        <Group>
          <Select
            label="Statistics window"
            value={timeWindow}
            onChange={(value) => setTimeWindow(value ?? '24')}
            data={TIME_WINDOWS}
            style={{ width: 160 }}
          />
          
          <Tooltip label="Refresh data">
            <ActionIcon
              variant="light"
              size="lg"
              onClick={() => {
                void handleRefresh();
              }}
              loading={isRefreshing}
              mt={24}
            >
              <IconRefresh size={20} />
            </ActionIcon>
          </Tooltip>
        </Group>
      </Group>

      {error && (
        <Alert
          icon={<IconAlertCircle size={16} />}
          title="Error loading data"
          color="red"
        >
          {error}
        </Alert>
      )}

      {(!error || stats) && (
        <>
          <ProviderErrorDashboard stats={stats} hours={Number(timeWindow)} />
          
          <Card>
            <Stack>
              <Group>
                <IconAlertTriangle size={20} />
                <Text fw={500}>Provider Summary</Text>
              </Group>
              <Text size="sm" c="dimmed">Stored totals and current key state across all time windows.</Text>
              <ProviderErrorTable summaries={summaries} onRefresh={refetch} />
            </Stack>
          </Card>

          <Card>
            <Stack>
              <Group>
                <IconCircleX size={20} />
                <Text fw={500}>Latest 100 errors across all time windows</Text>
              </Group>
              <RecentErrorsList errors={recentErrors} />
            </Stack>
          </Card>
        </>
      )}
    </Stack>
  );
}
