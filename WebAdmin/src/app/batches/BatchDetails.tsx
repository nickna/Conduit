'use client';

import { useState } from 'react';
import Link from 'next/link';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Alert, Anchor, Badge, Button, Card, Group, Modal, SimpleGrid, Stack, Text, Title } from '@mantine/core';
import { batchDetail, cost, requestCancellation, stateLabel, when } from './batch-client';

const guide = '/batches/recovery';

function Value({ label, value }: { label: string; value: string }) {
  return <div><Text size="sm" c="dimmed">{label}</Text><Text fw={500}>{value}</Text></div>;
}

export default function BatchDetails({ id }: { id: string }) {
  const queryClient = useQueryClient();
  const query = useQuery({ queryKey: ['batch-detail', id], queryFn: ({ signal }) => batchDetail(id, signal), retry: false });
  const [confirm, setConfirm] = useState(false);
  const [busy, setBusy] = useState(false);
  const [actionError, setActionError] = useState('');
  const [accepted, setAccepted] = useState(false);

  async function cancel() {
    if (busy) return;
    setBusy(true); setActionError('');
    try {
      await requestCancellation(id);
      setAccepted(true);
      await queryClient.invalidateQueries({ queryKey: ['batch-history'] });
    } catch (error) {
      setActionError(error instanceof Error ? error.message : 'Cancellation could not be requested.');
    } finally {
      setConfirm(false); setBusy(false); await query.refetch();
    }
  }

  const detail = query.isError ? undefined : query.data;
  const job = detail?.job;
  const canCancel = job && !job.completedAt && !['Completed', 'Cancelled', 'Expired', 'Failed'].includes(job.status) &&
    !job.cancellationRequestedAt && !accepted;
  return <Stack gap="lg">
    <Anchor component={Link} href="/batches">Back to batch jobs</Anchor>
    <Group justify="space-between">
      <div><Title order={1}>Batch details</Title><Text ff="monospace" style={{ overflowWrap: 'anywhere' }}>{id}</Text></div>
      <Group><Button variant="default" onClick={() => void query.refetch()} loading={query.isFetching}>Refresh status</Button>
        {canCancel && <Button color="red" variant="light" onClick={() => setConfirm(true)}>Request cancellation</Button>}</Group>
    </Group>
    {query.isPending && <Text role="status">Loading batch details…</Text>}
    {query.isError && <Alert color="red" title="Could not load batch">{query.error.message}</Alert>}
    {accepted && <Alert color="blue">Cancellation was requested. Refresh to see the provider outcome. Completed work can still incur charges.</Alert>}
    {actionError && <Alert color="red">{actionError}</Alert>}
    {job && detail && <>
      {job.alerts.length > 0 && <Alert color="orange" title="Operator attention">
        <ul>{job.alerts.map(message => <li key={message}>{message}</li>)}</ul>
        <Anchor component={Link} href={guide}>Open the batch reconciliation procedure</Anchor>
      </Alert>}
      <Card withBorder><Stack><Group justify="space-between"><Title order={2} size="h3">Execution</Title><Badge variant="light">{stateLabel(job.status)}</Badge></Group>
        <SimpleGrid cols={{ base: 2, md: 4 }}>
          <Value label="Model alias" value={job.model} /><Value label="Provider" value={`${job.providerType} #${job.providerId}`} />
          <Value label="Virtual key" value={String(job.virtualKeyId)} /><Value label="Original billing group" value={String(job.virtualKeyGroupId)} />
          <Value label="Requests" value={String(job.totalCount)} /><Value label="Completion window" value={job.completionWindow} />
          <Value label="Created" value={when(job.createdAt)} /><Value label="In progress" value={when(detail.inProgressAt)} />
          <Value label="Finalizing" value={when(detail.finalizingAt)} /><Value label="Completed" value={when(job.completedAt)} />
          <Value label="Updated" value={when(job.updatedAt)} /><Value label="Next action" value={when(detail.nextActionAt)} />
          <Value label="Expires" value={when(detail.expiresAt)} /><Value label="Cancellation requested" value={when(job.cancellationRequestedAt)} />
          <Value label="Cancellation sent" value={detail.cancellationSent ? 'Yes' : 'No'} /><Value label="Provider cancelling" value={when(detail.cancellingAt)} />
        </SimpleGrid>
        {!job.completedAt && <Text size="sm">Current progress includes {job.completedCount} completed and {job.failedCount} unsuccessful rows. Provider progress can precede local result processing.</Text>}
        <Title order={3} size="h4">Recorded row outcomes</Title>
        <SimpleGrid cols={{ base: 2, md: 5 }}>
          <Value label="Succeeded" value={String(detail.outcomes.succeeded)} /><Value label="Failed" value={String(detail.outcomes.failed)} />
          <Value label="Cancelled" value={String(detail.outcomes.cancelled)} /><Value label="Expired rows" value={String(detail.outcomes.expired)} />
          <Value label="Pending" value={String(detail.outcomes.pending)} />
        </SimpleGrid>
      </Stack></Card>
      <Card withBorder><Stack><Group justify="space-between"><Title order={2} size="h3">Billing</Title><Badge color="teal" variant="light">{stateLabel(job.settlement)}</Badge></Group>
        <SimpleGrid cols={{ base: 2, md: 3 }}>
          <Value label="Reserved maximum" value={cost(job.reservedAmount)} /><Value label="Confirmed row charges" value={cost(detail.confirmedCost)} />
          <Value label="Actual settled cost" value={cost(job.actualCost, 'Unsettled')} /><Value label="Estimated standard cost" value={cost(detail.standardCost)} />
          <Value label="Estimated savings" value={cost(detail.savings)} /><Value label="Billing timestamp" value={when(detail.billedAt)} />
        </SimpleGrid><Text size="sm" c="dimmed">{detail.comparisonNote}</Text>
      </Stack></Card>
      <Card withBorder><Stack><Title order={2} size="h3">Private files</Title>
        <Text size="sm" c="dimmed">Downloads require site administrator access and are available during file retention.</Text>
        {detail.files.map(file => <Group key={file.kind} justify="space-between">
          <div><Text tt="capitalize" fw={500}>{file.kind} file</Text>
            {file.expiresAt && <Text size="sm" c="dimmed">Retention ends {when(file.expiresAt)}</Text>}</div>
          {file.available ? <Button component="a" href={`/api/batches/${encodeURIComponent(id)}/files/${encodeURIComponent(file.kind)}`} target="_blank" rel="noopener noreferrer" variant="light" size="xs">Download {file.kind}</Button> : <Text size="sm" c="dimmed">Unavailable</Text>}
        </Group>)}
      </Stack></Card>
      <Card withBorder><Stack gap="xs"><Title order={2} size="h3">Errors</Title>
        {detail.errors.length ? detail.errors.map((error, index) => <Text size="sm" key={index}><strong>{error.code}</strong> {error.message}</Text>) : <Text size="sm" c="dimmed">No errors recorded.</Text>}
      </Stack></Card>
      <Anchor component={Link} href={guide}>Batch billing and reconciliation guide</Anchor>
    </>}
    <Modal opened={confirm} onClose={() => { if (!busy) setConfirm(false); }} title="Request cancellation?" centered>
      <Stack><Text>The provider may finish work already in progress. Confirmed rows will still be billed to the original virtual key group.</Text>
        {job?.status === 'NeedsReconciliation' && <Text>A suspended job stays suspended. An operator must verify the original submission before cancellation can proceed.</Text>}
        <Group justify="flex-end"><Button variant="default" disabled={busy} onClick={() => setConfirm(false)}>Keep running</Button>
          <Button color="red" loading={busy} onClick={() => void cancel()}>Confirm cancellation</Button></Group>
      </Stack>
    </Modal>
  </Stack>;
}
