'use client';

import { keyStatus } from '@/components/virtualkeys/keyStatus';

import {
  Modal,
  Stack,
  Group,
  Text,
  Badge,
  Alert,
  Button,
  Card,
  Code,
} from '@mantine/core';
import {
  IconKey,
  IconAlertCircle,
} from '@tabler/icons-react';
import type { VirtualKeyDto, VirtualKeyGroupDto } from '@/lib/admin-api';
import { describeModelGrants } from './ModelGrants';
import { TimeDisplay } from '@/components/common/TimeDisplay';

interface ViewVirtualKeyModalProps {
  opened: boolean;
  onClose: () => void;
  virtualKey: VirtualKeyDto | null;
  virtualKeyGroup?: VirtualKeyGroupDto;
}

function formatMetadata(metadata: Record<string, unknown>): string {
  return JSON.stringify(metadata, null, 2);
}

export function ViewVirtualKeyModal({
  opened,
  onClose,
  virtualKey,
  virtualKeyGroup,
}: ViewVirtualKeyModalProps) {
  if (!virtualKey) {
    return null;
  }

  return (
    <Modal
      opened={opened}
      onClose={onClose}
      title={
        <Group gap="sm">
          <IconKey size={20} />
          <Text fw={500}>Virtual Key Details</Text>
        </Group>
      }
      size="lg"
      centered
    >
      <Stack gap="lg">
        {/* Key Information */}
        <Card withBorder>
          <Stack gap="sm">
            <Group justify="space-between">
              <Text size="sm" c="dimmed">Key Name</Text>
              <Text fw={500}>{virtualKey.keyName}</Text>
            </Group>

            {virtualKey.description && (
              <Group justify="space-between">
                <Text size="sm" c="dimmed">Description</Text>
                <Text size="sm" ta="right">{virtualKey.description}</Text>
              </Group>
            )}

            <Group justify="space-between">
              <Text size="sm" c="dimmed">Key ID</Text>
              <Text size="sm">{virtualKey.id}</Text>
            </Group>

            <Group justify="space-between">
              <Text size="sm" c="dimmed">Key Prefix</Text>
              <Text size="sm" ff="monospace">{virtualKey.keyPrefix ?? 'N/A'}</Text>
            </Group>

            <Group justify="space-between">
              <Text size="sm" c="dimmed">Customer</Text>
              <Text size="sm" ta="right">
                {virtualKeyGroup?.groupName ?? `Group #${virtualKey.virtualKeyGroupId}`}
              </Text>
            </Group>

            {virtualKeyGroup?.externalGroupId && (
              <Group justify="space-between">
                <Text size="sm" c="dimmed">External Customer ID</Text>
                <Text size="sm" ff="monospace">{virtualKeyGroup.externalGroupId}</Text>
              </Group>
            )}

            <Group justify="space-between">
              <Text size="sm" c="dimmed">Status</Text>
              <Badge color={keyStatus(virtualKey) === 'Active' ? 'green' : 'red'}>
                {keyStatus(virtualKey)}
              </Badge>
            </Group>

            <Group justify="space-between">
              <Text size="sm" c="dimmed">Created</Text>
              <Text size="sm"><TimeDisplay date={virtualKey.createdAt} format="datetime" /></Text>
            </Group>

            <Group justify="space-between">
              <Text size="sm" c="dimmed">Enabled</Text>
              <Text size="sm">{virtualKey.isEnabled ? 'Yes' : 'No'}</Text>
            </Group>

            {virtualKey.expiresAt && (
              <Group justify="space-between">
                <Text size="sm" c="dimmed">Expires</Text>
                <Text size="sm"><TimeDisplay date={virtualKey.expiresAt} format="datetime" /></Text>
              </Group>
            )}
          </Stack>
        </Card>

        {/* Rate Limits */}
        {(virtualKey.rateLimitRpm ?? virtualKey.rateLimitRpd ?? virtualKey.rateLimitTpm ?? virtualKey.maxParallelRequests) && (
          <Card withBorder>
            <Stack gap="sm">
              <Text size="sm" fw={500}>Rate Limits</Text>
              {virtualKey.rateLimitRpm && (
                <Group justify="space-between">
                  <Text size="sm" c="dimmed">Requests per minute</Text>
                  <Text size="sm">{virtualKey.rateLimitRpm}</Text>
                </Group>
              )}
              {virtualKey.rateLimitRpd && (
                <Group justify="space-between">
                  <Text size="sm" c="dimmed">Requests per day</Text>
                  <Text size="sm">{virtualKey.rateLimitRpd}</Text>
                </Group>
              )}
              {virtualKey.rateLimitTpm && (
                <Group justify="space-between">
                  <Text size="sm" c="dimmed">Tokens per minute</Text>
                  <Text size="sm">{virtualKey.rateLimitTpm}</Text>
                </Group>
              )}
              {virtualKey.maxParallelRequests && (
                <Group justify="space-between">
                  <Text size="sm" c="dimmed">Max parallel requests</Text>
                  <Text size="sm">{virtualKey.maxParallelRequests}</Text>
                </Group>
              )}
              {virtualKey.modelRateLimits && Object.entries(virtualKey.modelRateLimits).map(([model, limit]) => (
                <Group justify="space-between" key={model}>
                  <Text size="sm" c="dimmed">{model}</Text>
                  <Text size="sm">
                    {[
                      limit.rpm ? `${limit.rpm}/min` : null,
                      limit.tpm ? `${limit.tpm} tokens/min` : null,
                    ].filter(Boolean).join(' · ')}
                  </Text>
                </Group>
              ))}
            </Stack>
          </Card>
        )}

        <Card withBorder>
          <Text size="sm" fw={500}>Allowed functions</Text>
          <Text size="sm" c="dimmed">
            {virtualKey.functionConfigurationIds?.length
              ? virtualKey.functionConfigurationIds.map(id => `#${id}`).join(', ')
              : 'No functions granted'}
          </Text>
        </Card>

        {/* Allowed Models */}
        <Card withBorder>
          <Stack gap="sm">
            <Text size="sm" fw={500}>Allowed Models</Text>
            <Text size="sm" c="dimmed">{describeModelGrants(virtualKey.allowedModels)}</Text>
          </Stack>
        </Card>

        {virtualKey.metadata && (
          <Card withBorder>
            <Stack gap="sm">
              <Text size="sm" fw={500}>Metadata</Text>
              <Code block style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>
                {formatMetadata(virtualKey.metadata)}
              </Code>
            </Stack>
          </Card>
        )}

        {/* Info about group-based billing */}
        <Alert icon={<IconAlertCircle size={16} />} color="blue" variant="light">
          <Text size="sm">
            This key belongs to {virtualKeyGroup?.groupName ?? `Virtual Key Group #${virtualKey.virtualKeyGroupId}`}.
            Balance and usage are tracked at the group level.
          </Text>
        </Alert>

        <Group justify="flex-end">
          <Button onClick={onClose}>Close</Button>
        </Group>
      </Stack>
    </Modal>
  );
}
