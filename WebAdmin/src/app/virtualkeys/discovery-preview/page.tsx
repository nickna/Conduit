'use client';

import { keyStatus } from '@/components/virtualkeys/keyStatus';

import {
  Stack,
  Title,
  Text,
  Group,
  Button,
  Card,
  SimpleGrid,
  LoadingOverlay,
  Alert,
  Select,
  Badge,
  Tabs,
  JsonInput,
  ScrollArea,
  ActionIcon,
  Tooltip,
  Paper,
  Divider,
  Box,
} from '@mantine/core';
import {
  IconKey,
  IconEye,
  IconAlertCircle,
  IconCode,
  IconFilter,
  IconApi,
  IconCopy,
  IconCheck,
} from '@tabler/icons-react';
import { useState, useEffect, useCallback } from 'react';
import { notify } from '@/lib/notifications';
import type { components, VirtualKeyDto } from '@/lib/admin-api';
import { describeModelGrants } from '@/components/virtualkeys/ModelGrants';
import { withAdminClient } from '@/lib/client/adminClient';
import { ModelCapability } from '@/lib/gateway-api/types';
import { useClipboard } from '@mantine/hooks';

type DiscoveryPreviewResponse = components['schemas']['DiscoveryModelsResponse'];
type DiscoveryCapabilityValue =
  components['schemas']['DiscoveryModelCapabilitiesDto'][keyof components['schemas']['DiscoveryModelCapabilitiesDto']];

const CAPABILITY_FILTERS = [
  { value: '', label: 'All capabilities' },
  ...Object.values(ModelCapability)
    .filter(capability => capability !== ModelCapability.ToolUse)
    .map(value => ({
      value,
      label: value.split('_').map(part => part === 'pdf' ? 'PDF' : part[0].toUpperCase() + part.slice(1)).join(' '),
    })),
];

export default function VirtualKeyDiscoveryPreviewPage() {
  const [virtualKeys, setVirtualKeys] = useState<VirtualKeyDto[]>([]);
  const [selectedKeyId, setSelectedKeyId] = useState<string>('');
  const [selectedCapability, setSelectedCapability] = useState<string>('');
  const [discoveryData, setDiscoveryData] = useState<DiscoveryPreviewResponse | null>(null);
  const [isLoadingKeys, setIsLoadingKeys] = useState(true);
  const [isLoadingDiscovery, setIsLoadingDiscovery] = useState(false);
  const [error, setError] = useState<Error | null>(null);
  const [activeTab, setActiveTab] = useState<string | null>('formatted');
  const clipboard = useClipboard({ timeout: 2000 });

  // Fetch virtual keys on mount
  useEffect(() => {
    const controller = new AbortController();
    void fetchVirtualKeys(controller.signal);
    return () => controller.abort();
  }, []);

  const fetchVirtualKeys = async (signal?: AbortSignal) => {
    try {
      setIsLoadingKeys(true);
      setError(null);
      
      const keys = await withAdminClient(client => client.virtualKeys.listAll({ signal }));
      setVirtualKeys(keys);
    } catch (err) {
      if (signal?.aborted) return;
      console.error('Error fetching virtual keys:', err);
      setError(err as Error);
      notify.error(new Error('Failed to load virtual keys'));
    } finally {
      if (!signal?.aborted) setIsLoadingKeys(false);
    }
  };

  const fetchDiscoveryPreview = useCallback(async () => {
    if (!selectedKeyId) {
      notify.warning('Please select a virtual key first', 'No key selected');
      return;
    }

    try {
      setIsLoadingDiscovery(true);
      setError(null);
      
      const data = await withAdminClient(client =>
        client.virtualKeys.previewDiscovery(
          selectedKeyId,
          selectedCapability || undefined
        )
      );
      
      setDiscoveryData(data);
    } catch (err) {
      console.error('Error fetching discovery preview:', err);
      setError(err as Error);
      notify.error(new Error('Failed to load discovery preview'));
    } finally {
      setIsLoadingDiscovery(false);
    }
  }, [selectedKeyId, selectedCapability]);

  const handleKeyChange = (value: string | null) => {
    setSelectedKeyId(value ?? '');
    setDiscoveryData(null); // Clear previous data
  };

  const handleCapabilityChange = (value: string | null) => {
    setSelectedCapability(value ?? '');
  };

  const selectedKey = virtualKeys.find(k => k.id?.toString() === selectedKeyId);

  const copyJson = () => {
    if (discoveryData) {
      clipboard.copy(JSON.stringify(discoveryData, null, 2));
      notify.success('JSON response copied to clipboard', 'Copied');
    }
  };

  const renderCapability = (name: string, capability: DiscoveryCapabilityValue) => {
    if (capability !== true) return null;

    const label = name
      .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
      .replace(/_/g, ' ')
      .toLowerCase();

    return (
      <Box key={name}>
        <Group gap="xs" mb="xs">
          <Badge color="blue" variant="light" size="sm">
            {label}
          </Badge>
        </Group>
      </Box>
    );
  };

  return (
    <Stack>
      <Group justify="space-between" align="flex-start">
        <div>
          <Title order={2}>Virtual Key Discovery Preview</Title>
          <Text c="dimmed" size="sm" mt="xs">
            Preview what models and capabilities a virtual key would see when calling the discovery endpoint
          </Text>
        </div>
      </Group>

      {error && (
        <Alert icon={<IconAlertCircle size="1rem" />} color="red" variant="light">
          {error.message}
        </Alert>
      )}

      <Card shadow="sm" p="lg" radius="md" withBorder>
        <LoadingOverlay visible={isLoadingKeys} />
        
        <Stack gap="md">
          <Group align="flex-end">
            <Select
              label="Select Virtual Key"
              placeholder="Choose a virtual key"
              data={virtualKeys.map(key => ({
                value: key.id?.toString() ?? '',
                label: `${key.keyName} ${keyStatus(key) === 'Active' ? '' : `(${keyStatus(key)})`}`,
                disabled: keyStatus(key) !== 'Active',
              }))}
              value={selectedKeyId}
              onChange={handleKeyChange}
              searchable
              nothingFoundMessage="No virtual keys found"
              leftSection={<IconKey size="1rem" />}
              style={{ flex: 1 }}
            />
            
            <Select
              label="Filter by Capability"
              placeholder="All capabilities"
              data={CAPABILITY_FILTERS}
              value={selectedCapability}
              onChange={handleCapabilityChange}
              clearable
              leftSection={<IconFilter size="1rem" />}
              style={{ flex: 1 }}
            />
            
            <Button
              onClick={() => void fetchDiscoveryPreview()}
              leftSection={<IconEye size="1rem" />}
              disabled={!selectedKeyId}
              loading={isLoadingDiscovery}
            >
              Preview Discovery
            </Button>
          </Group>

          {selectedKey && (
            <Paper p="md" radius="md" withBorder>
              <Group justify="space-between">
                <div>
                  <Text size="sm" fw={500}>Selected Key Details</Text>
                  <Text size="xs" c="dimmed" mt="xs">
                    Name: {selectedKey.keyName}
                  </Text>
                  <Text size="xs" c="dimmed">
                    Allowed Models: {describeModelGrants(selectedKey.allowedModels)}
                  </Text>
                </div>
                <Badge color={keyStatus(selectedKey) === 'Active' ? 'green' : 'red'}>
                  {keyStatus(selectedKey)}
                </Badge>
              </Group>
            </Paper>
          )}
        </Stack>
      </Card>

      {discoveryData && (
        <Card shadow="sm" p="lg" radius="md" withBorder>
          <Stack gap="md">
            <Group justify="space-between">
              <Group>
                <Title order={4}>Discovery Results</Title>
                <Badge size="lg" variant="filled">
                  {discoveryData.count} models
                </Badge>
              </Group>
              
              <Tooltip label={clipboard.copied ? 'Copied!' : 'Copy JSON'}>
                <ActionIcon
                  variant="light"
                  onClick={copyJson}
                  color={clipboard.copied ? 'green' : 'blue'}
                >
                  {clipboard.copied ? <IconCheck size="1rem" /> : <IconCopy size="1rem" />}
                </ActionIcon>
              </Tooltip>
            </Group>

            <Tabs value={activeTab} onChange={setActiveTab}>
              <Tabs.List>
                <Tabs.Tab value="formatted" leftSection={<IconApi size="1rem" />}>
                  Formatted View
                </Tabs.Tab>
                <Tabs.Tab value="json" leftSection={<IconCode size="1rem" />}>
                  Raw JSON
                </Tabs.Tab>
              </Tabs.List>

              <Tabs.Panel value="formatted" pt="md">
                <SimpleGrid cols={{ base: 1, md: 2, lg: 3 }} spacing="md">
                  {discoveryData.data.map((model) => (
                    <Card key={model.id} shadow="sm" p="md" radius="md" withBorder>
                      <Stack gap="sm">
                        <div>
                          <Text fw={500} size="sm">{model.displayName}</Text>
                          <Group gap="xs" mt="xs">
                            <Badge size="xs" variant="dot">
                              {model.id}
                            </Badge>
                            {model.provider && (
                              <Badge size="xs" color="gray" variant="light">
                                {model.provider}
                              </Badge>
                            )}
                          </Group>
                        </div>
                        
                        <Divider />
                        
                        <div>
                          <Text size="xs" fw={500} mb="xs">Capabilities:</Text>
                          <Stack gap="xs">
                            {Object.entries(model.capabilities).map(([name, capability]) => 
                              renderCapability(name, capability)
                            )}
                          </Stack>
                        </div>
                      </Stack>
                    </Card>
                  ))}
                </SimpleGrid>
              </Tabs.Panel>

              <Tabs.Panel value="json" pt="md">
                <ScrollArea h={500}>
                  <JsonInput
                    value={JSON.stringify(discoveryData, null, 2)}
                    readOnly
                    autosize
                    minRows={10}
                    maxRows={30}
                  />
                </ScrollArea>
              </Tabs.Panel>
            </Tabs>
          </Stack>
        </Card>
      )}
    </Stack>
  );
}
