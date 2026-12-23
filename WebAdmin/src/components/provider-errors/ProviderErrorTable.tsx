import { useState } from 'react';
import { Table, Badge, Text, Button } from '@mantine/core';
import type { components } from '@/lib/admin-api';
import { TimeDisplay } from '@/components/common/TimeDisplay';
import { KeyRecoveryModal } from './KeyRecoveryModal';

type ProviderErrorSummaryDto = components['schemas']['ProviderErrorSummaryDto'];

interface ProviderErrorTableProps {
  summaries: ProviderErrorSummaryDto[];
  onRefresh: () => Promise<boolean>;
}

export function ProviderErrorTable({ summaries, onRefresh }: ProviderErrorTableProps) {
  const [selected, setSelected] = useState<ProviderErrorSummaryDto | null>(null);
  return (
    <>
      {summaries.length === 0 ? (
        <Text c="dimmed" ta="center" py="lg">No provider errors to display</Text>
      ) : (
        <Table>
          <Table.Thead>
            <Table.Tr>
              <Table.Th>Provider</Table.Th>
              <Table.Th>Total errors</Table.Th>
              <Table.Th>Fatal</Table.Th>
              <Table.Th>Warnings</Table.Th>
              <Table.Th>Disabled by errors</Table.Th>
              <Table.Th>Last error</Table.Th>
              <Table.Th>Actions</Table.Th>
            </Table.Tr>
          </Table.Thead>
          <Table.Tbody>
            {summaries.map(summary => (
              <Table.Tr key={summary.providerId}>
                <Table.Td><Text fw={500}>{summary.providerName}</Text></Table.Td>
                <Table.Td>{summary.totalErrors}</Table.Td>
                <Table.Td><Badge color={summary.fatalErrors ? 'red' : 'gray'}>{summary.fatalErrors}</Badge></Table.Td>
                <Table.Td><Badge color={summary.warnings ? 'yellow' : 'gray'}>{summary.warnings}</Badge></Table.Td>
                <Table.Td>{summary.disabledKeyIds.length}</Table.Td>
                <Table.Td>{summary.lastError ? <TimeDisplay date={summary.lastError} format="relative" /> : 'N/A'}</Table.Td>
                <Table.Td>
                  {summary.disabledKeyIds.length > 0 && (
                    <Button size="xs" variant="light" onClick={() => setSelected(summary)}>
                      Review keys
                    </Button>
                  )}
                </Table.Td>
              </Table.Tr>
            ))}
          </Table.Tbody>
        </Table>
      )}
      {selected && (
        <KeyRecoveryModal summary={selected} onClose={() => setSelected(null)} onRefresh={onRefresh} />
      )}
    </>
  );
}
