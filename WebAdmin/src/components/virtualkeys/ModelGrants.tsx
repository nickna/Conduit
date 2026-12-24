'use client';

import { Alert, Button, MultiSelect, Radio, Stack } from '@mantine/core';
import { useQuery } from '@tanstack/react-query';
import { withAdminClient } from '@/lib/client/adminClient';

// null explicitly means unrestricted. An empty selection must never grant access.
export function validateModelGrants(value: string[] | null) {
  return value?.length === 0 ? 'Select at least one model or choose All models.' : null;
}

export function describeModelGrants(value?: string[] | null) {
  if (!value?.length) return 'All models';
  return value.map(alias => alias === '*' ? '* (literal, does not grant all models)' : alias).join(', ');
}

interface Props {
  value: string[] | null;
  onChange: (value: string[] | null) => void;
  error?: React.ReactNode;
}

export function ModelGrants({ value, onChange, error }: Props) {
  const mappings = useQuery({
    queryKey: ['virtual-key-model-options'],
    queryFn: ({ signal }) => withAdminClient(client => client.modelMappings.list({ signal })),
    enabled: value !== null,
    retry: false,
  });
  // Preserve existing grants, including prefix patterns and aliases no longer mapped.
  const aliases = (mappings.data ?? []).map(mapping => mapping.modelAlias)
    .filter(alias => alias.trim() && !alias.includes(',') && !alias.endsWith('*'));
  const options = [...new Set([...aliases, ...(value ?? [])])].sort();

  return (
    <Stack gap="xs">
      <Radio.Group label="Model access" value={value === null ? 'all' : 'selected'}
        onChange={mode => onChange(mode === 'all' ? null : [])}>
        <Stack gap="xs" mt="xs">
          <Radio value="all" label="All models" description="Includes future models." />
          <Radio value="selected" label="Selected models only" />
        </Stack>
      </Radio.Group>
      {value !== null && (
        <>
          {value.includes('*') && (
            <Alert color="yellow">
              The saved * is a literal value. It does not grant all models. Choose All models to
              remove restrictions, or remove * and select the intended aliases.
            </Alert>
          )}
          <MultiSelect
            label="Allowed models" placeholder="Select model aliases" searchable clearable
            data={options} value={value} onChange={onChange} error={error}
            nothingFoundMessage={mappings.isPending ? 'Loading models…' : 'No model aliases found'}
            disabled={mappings.isPending || mappings.isError}
          />
          {mappings.isError && (
            <Alert color="yellow">
              Could not load model aliases. Existing selections are preserved.{' '}
              <Button variant="subtle" size="xs" onClick={() => void mappings.refetch()}>Retry</Button>
            </Alert>
          )}
        </>
      )}
    </Stack>
  );
}
