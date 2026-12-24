'use client';

import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Table, Badge, Group, Text, ActionIcon, Alert, LoadingOverlay } from '@mantine/core';
import { IconEdit, IconTrash } from '@tabler/icons-react';
import { notify } from '@/lib/notifications';
import { useAdminClient } from '@/lib/client/adminClient';
import { ProviderToolFormModal } from './ProviderToolFormModal';
import { modals } from '@mantine/modals';
import type { ProviderTool } from '@/lib/admin-api';

interface ProviderToolsTableProps {
  onRefresh: () => void;
}

export function ProviderToolsTable({ onRefresh }: ProviderToolsTableProps) {
  const { executeWithAdmin } = useAdminClient();
  const [editingTool, setEditingTool] = useState<ProviderTool | null>(null);
  const { data: tools = [], isPending: loading, isError } = useQuery({
    queryKey: ['provider-tools'],
    queryFn: () => executeWithAdmin(client => client.providerTools.getProviderTools()),
  });

  const handleDelete = (tool: ProviderTool) => {
    modals.openConfirmModal({
      title: 'Delete Provider Tool',
      children: (
        <Text size="sm">
          Are you sure you want to delete the tool &quot;{tool.toolName}&quot; for {tool.providerName ?? 'Unknown Provider'}?
        </Text>
      ),
      labels: { confirm: 'Delete', cancel: 'Cancel' },
      confirmProps: { color: 'red' },
      onConfirm: () => {
        void (async () => {
          try {
            await executeWithAdmin(client =>
              client.providerTools.deleteProviderTool(tool.id)
            );
            notify.success(`Successfully deleted ${tool.toolName}`);
            onRefresh();
          } catch (error) {
            notify.error(error, 'Failed to delete provider tool');
          }
        })();
      },
    });
  };

  const formatCostPerUnit = (costPerUnit?: number | null, billingUnit?: string | null) => {
    if (typeof costPerUnit !== 'number') return 'Not configured';
    return `$${costPerUnit}${billingUnit ? ` per ${billingUnit}` : ''}`;
  };

  const rows = tools.map((tool) => (
    <Table.Tr key={tool.id}>
      <Table.Td>{tool.providerName ?? 'Unknown'}</Table.Td>
      <Table.Td>{tool.toolName}</Table.Td>
      <Table.Td>{formatCostPerUnit(tool.costPerUnit, tool.billingUnit)}</Table.Td>
      <Table.Td>{tool.costDescription ?? '-'}</Table.Td>
      <Table.Td>
        <Badge color={tool.isActive ? 'green' : 'gray'}>
          {tool.isActive ? 'Active' : 'Inactive'}
        </Badge>
      </Table.Td>
      <Table.Td>
        <Text size="xs" c="dimmed">
          {new Date(tool.updatedAt).toLocaleDateString()}
        </Text>
      </Table.Td>
      <Table.Td>
        <Group gap="xs">
          <ActionIcon
            variant="subtle"
            aria-label={`Edit ${tool.toolName}`}
            onClick={() => setEditingTool(tool)}
          >
            <IconEdit size={16} />
          </ActionIcon>
          <ActionIcon
            variant="subtle"
            color="red"
            aria-label={`Delete ${tool.toolName}`}
            onClick={() => handleDelete(tool)}
          >
            <IconTrash size={16} />
          </ActionIcon>
        </Group>
      </Table.Td>
    </Table.Tr>
  ));

  return (
    <>
      <div style={{ position: 'relative', minHeight: 200 }}>
        <LoadingOverlay visible={loading} />
        {isError && (
          <Alert color="red">Could not load provider tools. Select Refresh to try again.</Alert>
        )}
        {!isError && !loading && tools.length === 0 && (
          <Text ta="center" py="xl" c="dimmed">
            No provider tools configured yet
          </Text>
        )}
        {!isError && tools.length > 0 && (
          <Table striped highlightOnHover>
            <Table.Thead>
              <Table.Tr>
                <Table.Th>Provider</Table.Th>
                <Table.Th>Tool Name</Table.Th>
                <Table.Th>Cost</Table.Th>
                <Table.Th>Description</Table.Th>
                <Table.Th>Status</Table.Th>
                <Table.Th>Updated</Table.Th>
                <Table.Th>Actions</Table.Th>
              </Table.Tr>
            </Table.Thead>
            <Table.Tbody>{rows}</Table.Tbody>
          </Table>
        )}
      </div>

      {editingTool && (
        <ProviderToolFormModal
          key={editingTool.id}
          tool={editingTool}
          onClose={() => setEditingTool(null)}
          onSuccess={onRefresh}
        />
      )}
    </>
  );
}
