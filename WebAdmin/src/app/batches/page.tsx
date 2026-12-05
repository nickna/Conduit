'use client';

import { useState, type FormEvent } from 'react';
import Link from 'next/link';
import { useQuery } from '@tanstack/react-query';
import { Alert, Anchor, Badge, Button, Card, Checkbox, Group, Pagination, Select, SimpleGrid, Stack, Table, Text, TextInput, Title } from '@mantine/core';
import { batchHistory, batchStates, cost, stateLabel, when } from './batch-client';

const empty = { status: '', model: '', virtualKeyId: '', providerId: '', from: '', to: '', needsAttention: false };
const pageSize = 25;

export default function BatchHistoryPage() {
  const [draft, setDraft] = useState(empty);
  const [filters, setFilters] = useState(empty);
  const [page, setPage] = useState(1);
  const [inputError, setInputError] = useState('');
  const query = useQuery({
    queryKey: ['batch-history', filters, page],
    queryFn: ({ signal }) => batchHistory({
      status: filters.status || undefined, model: filters.model || undefined,
      providerId: filters.providerId ? Number(filters.providerId) : undefined,
      virtualKeyId: filters.virtualKeyId ? Number(filters.virtualKeyId) : undefined,
      from: filters.from || undefined, to: filters.to || undefined, page, pageSize,
      needsAttention: filters.needsAttention || undefined,
    }, signal), retry: false,
  });
  function change(field: Exclude<keyof typeof empty, 'needsAttention'>, value: string) { setDraft(current => ({ ...current, [field]: value })); }
  function apply(event: FormEvent) {
    event.preventDefault();
    const from = draft.from ? new Date(draft.from) : null;
    const to = draft.to ? new Date(draft.to) : null;
    if ((from && Number.isNaN(from.valueOf())) || (to && Number.isNaN(to.valueOf())) || (from && to && from >= to)) {
      setInputError('Choose an end time after the start time.'); return;
    }
    for (const value of [draft.virtualKeyId, draft.providerId]) {
      if (value && (!/^[1-9]\d*$/.test(value) || Number(value) > 2147483647)) {
        setInputError('Enter a positive numeric provider or virtual key ID.'); return;
      }
    }
    setInputError(''); setPage(1);
    setFilters({ ...draft, model: draft.model.trim(), from: from?.toISOString() ?? '', to: to?.toISOString() ?? '' });
  }

  return <Stack gap="lg">
    <Group justify="space-between">
      <div><Title order={1}>Batch jobs</Title><Text c="dimmed">Inspect asynchronous inference, settlement and retained files.</Text></div>
      <Button variant="default" onClick={() => void query.refetch()} loading={query.isFetching}>Refresh</Button>
    </Group>
    <Card withBorder>
      <form onSubmit={apply}>
        <Stack gap="sm">
          <SimpleGrid cols={{ base: 1, sm: 2, lg: 3 }}>
            <Select label="Job status" placeholder="All statuses" clearable data={batchStates.map(value => ({ value, label: stateLabel(value) }))} value={draft.status || null} onChange={value => change('status', value ?? '')} />
            <TextInput label="Model alias" placeholder="Exact alias" value={draft.model} onChange={e => change('model', e.currentTarget.value)} />
            <TextInput label="Provider ID" inputMode="numeric" value={draft.providerId} onChange={e => change('providerId', e.currentTarget.value)} />
            <TextInput label="Virtual key ID" inputMode="numeric" value={draft.virtualKeyId} onChange={e => change('virtualKeyId', e.currentTarget.value)} />
            <TextInput type="datetime-local" label="Created from (local time)" value={draft.from} onChange={e => change('from', e.currentTarget.value)} />
            <TextInput type="datetime-local" label="Created before (local time)" value={draft.to} onChange={e => change('to', e.currentTarget.value)} />
          </SimpleGrid>
          <Checkbox label="Only jobs needing attention" checked={draft.needsAttention} onChange={event => {
            const checked = event.currentTarget.checked; setDraft(current => ({ ...current, needsAttention: checked }));
          }} />
          {inputError && <Alert color="red">{inputError}</Alert>}
          <Group><Button type="submit">Apply filters</Button><Button variant="subtle" onClick={() => { setDraft(empty); setFilters(empty); setPage(1); setInputError(''); }}>Clear</Button></Group>
        </Stack>
      </form>
    </Card>
    {query.isPending && <Text role="status">Loading batch jobs…</Text>}
    {query.isError && <Alert color="red" title="Could not load batch history">{query.error.message}</Alert>}
    {!query.isError && query.data && <Stack gap="sm">
      <Group justify="space-between"><Text fw={600}>{query.data.totalCount} {query.data.totalCount === 1 ? 'job' : 'jobs'}</Text><Text size="sm" c="dimmed">Newest first · All amounts in USD</Text></Group>
      {query.data.items.length === 0 ? <Text>No batch jobs match these filters.</Text> :
        <Table.ScrollContainer minWidth={950}><Table striped highlightOnHover>
          <Table.Thead><Table.Tr>{['Batch', 'Model / provider', 'Job status', 'Settlement', 'Requests', 'Actual cost', 'Created'].map(label => <Table.Th key={label}>{label}</Table.Th>)}</Table.Tr></Table.Thead>
          <Table.Tbody>{query.data.items.map(job => <Table.Tr key={job.id}>
            <Table.Td><Anchor component={Link} href={`/batches/${encodeURIComponent(job.id)}`}>{job.id}</Anchor><Text c="dimmed" size="xs">Key {job.virtualKeyId}</Text></Table.Td>
            <Table.Td>{job.model}<Text c="dimmed" size="xs">{job.providerType} #{job.providerId}</Text></Table.Td>
            <Table.Td>{stateLabel(job.status)}{job.cancellationRequestedAt && <Text size="xs">Cancellation requested</Text>}</Table.Td>
            <Table.Td>{stateLabel(job.settlement)}{job.alerts.length > 0 && <div><Badge color="orange" size="sm">Needs attention</Badge></div>}</Table.Td>
            <Table.Td>{job.totalCount}<Text size="xs" c="dimmed">{job.completedAt ? 'Recorded' : 'Current progress'} · {job.completedCount} completed · {job.failedCount} unsuccessful</Text></Table.Td>
            <Table.Td>{cost(job.actualCost, 'Unsettled')}</Table.Td><Table.Td>{when(job.createdAt)}</Table.Td>
          </Table.Tr>)}</Table.Tbody>
        </Table></Table.ScrollContainer>}
      {query.data.totalCount > pageSize && <Pagination aria-label="Batch history pages" total={Math.ceil(query.data.totalCount / pageSize)} value={page} onChange={setPage} />}
    </Stack>}
  </Stack>;
}
