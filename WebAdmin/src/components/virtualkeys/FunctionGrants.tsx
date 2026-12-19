'use client';

import { Alert, Button, MultiSelect } from '@mantine/core';
import { useQuery } from '@tanstack/react-query';
import { withAdminClient } from '@/lib/client/adminClient';

interface FunctionGrantsProps {
  value: number[];
  onChange: (ids: number[]) => void;
}

export function FunctionGrants({ value, onChange }: FunctionGrantsProps) {
  const catalog = useQuery({
    queryKey: ['function-grant-options'],
    queryFn: ({ signal }) => withAdminClient(client => client.functionConfigurations.list({ signal })),
    retry: false,
  });
  const options = new Map<string, string>();
  for (const item of catalog.data ?? []) {
    // Existing disabled or missing grants can be removed but never newly selected.
    if (item.isEnabled || value.includes(item.id)) {
      options.set(String(item.id), `${item.configurationName} (#${item.id})${item.isEnabled ? '' : ' · disabled'}`);
    }
  }
  for (const id of value) {
    if (!options.has(String(id))) options.set(String(id), `#${id} · unavailable`);
  }

  return (
    <>
      <MultiSelect
        label="Allowed functions"
        description="Only selected functions can be discovered or executed. An empty list grants no access."
        placeholder={catalog.isPending ? 'Loading functions…' : 'No functions granted'}
        data={Array.from(options, ([id, label]) => ({ value: id, label }))}
        value={value.map(String)}
        onChange={ids => onChange(ids.map(Number))}
        disabled={catalog.isPending || catalog.isError}
        nothingFoundMessage="No enabled functions found"
        searchable
        clearable
        clearButtonProps={{ ['aria-label']: 'Revoke all functions', ['aria-hidden']: false, tabIndex: 0 }}
      />
      {catalog.isError && (
        <Alert color="yellow">
          Could not load function configurations. Existing selections are preserved.{' '}
          <Button variant="subtle" size="xs" onClick={() => void catalog.refetch()}>Retry</Button>
        </Alert>
      )}
    </>
  );
}
