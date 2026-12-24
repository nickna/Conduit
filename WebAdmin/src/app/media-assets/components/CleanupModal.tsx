'use client';

import { useEffect, useState } from 'react';
import { Alert, Button, Checkbox, Group, Loader, Modal, NumberInput, Stack, Text, TextInput } from '@mantine/core';
import { withAdminClient } from '@/lib/client/adminClient';
import type { MediaCleanupPreview, MediaCleanupRequest, MediaCleanupResponse, MediaCleanupStatus } from '@/lib/admin-api/models/media';
import { formatters } from '@/lib/utils/formatters';
import { getErrorMessage } from '@/lib/utils/error-utils';

interface CleanupModalProps {
  opened: boolean;
  onClose: () => void;
  onSuccess: () => void;
}

const operations = [
  { type: 'expired', title: 'Clean expired media', scope: 'All tracked media past its expiration date.' },
  { type: 'reconciliation', title: 'Reconcile storage', scope: 'All untracked storage objects older than the safety window. Live reconciliation permanently deletes these objects.' },
  { type: 'prune', title: 'Prune old media', scope: 'All tracked media older than the selected age, subject to recent access policies.' },
] as const;

function CleanupResult({ result }: { result: MediaCleanupResponse }) {
  const { isDryRun, failedCount } = result;
  const deleted = isDryRun ? result.wouldDeleteCount : result.deletedCount;
  const marked = isDryRun ? result.wouldTombstoneCount : result.tombstonedCount;
  if (typeof isDryRun !== 'boolean' || [deleted, marked, failedCount].some(count => !Number.isInteger(count))) {
    return <Alert color="orange">Incomplete result. Check Media Cleanup before starting another run.</Alert>;
  }
  return (
    <Alert color={failedCount ? 'orange' : 'blue'} title={isDryRun ? 'Dry run results' : 'Live cleanup results'}>
      <Text size="sm">{deleted} {isDryRun ? 'would be permanently deleted' : 'permanently deleted'}</Text>
      <Text size="sm">{marked} {isDryRun ? 'would be marked for deletion' : 'marked for deletion'}</Text>
      <Text size="sm">{failedCount} failed</Text>
    </Alert>
  );
}

export default function CleanupModal(props: CleanupModalProps) {
  // A new session must load its own mode and discard any previous confirmation.
  return props.opened ? <CleanupSession {...props} /> : null;
}

function CleanupSession({ onClose, onSuccess }: CleanupModalProps) {
  const [status, setStatus] = useState<MediaCleanupStatus | null>(null);
  const [operation, setOperation] = useState<MediaCleanupRequest['type'] | null>(null);
  const [days, setDays] = useState<number | string>(90);
  const [force, setForce] = useState(false);
  const [confirmation, setConfirmation] = useState('');
  const [preview, setPreview] = useState<MediaCleanupPreview | null>(null);
  const [previewFailed, setPreviewFailed] = useState(false);
  const [running, setRunning] = useState(false);
  const [result, setResult] = useState<MediaCleanupResponse | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let active = true;
    void withAdminClient(client => client.media.getCleanupServiceStatus()).then(next => {
      if (!active) return;
      if (typeof next.isDryRunMode === 'boolean') setStatus(next);
      else setError('Cleanup mode is unknown. Close and reopen to check again.');
    }).catch(() => {
      if (active) setError('Unable to verify cleanup mode. Close and reopen to check again.');
    });
    return () => { active = false; };
  }, []);

  const validDays = typeof days === 'number' && Number.isInteger(days) && days >= 1 && days <= 365;
  useEffect(() => {
    if (operation !== 'prune' || !validDays) return;
    let active = true;
    void withAdminClient(client => client.media.previewPruneMedia(days)).then(next => {
      if (!active) return;
      if (Number.isInteger(next.fileCount) && next.confirmationPhrase) setPreview(next);
      else setPreviewFailed(true);
    }).catch(() => {
      if (active) setPreviewFailed(true);
    });
    return () => { active = false; };
  }, [days, validDays, operation]);

  const selected = operations.find(item => item.type === operation);
  const dryRun = status?.isDryRunMode && !force;
  const pruneConfirmed = validDays && preview !== null &&
    (dryRun === true || (Boolean(preview.confirmationPhrase) && confirmation === preview.confirmationPhrase));
  const canSubmit = status && selected && !running && !error && !result &&
    (operation !== 'prune' || pruneConfirmed);

  const submit = async () => {
    if (!canSubmit || !operation || dryRun === undefined) return;
    setRunning(true);
    try {
      const response = await withAdminClient(client => client.media.cleanupMedia({
        type: operation,
        force,
        expectedDryRun: dryRun,
        ...(operation === 'prune' && validDays && { daysToKeep: days }),
      }));
      setResult(response);
      onSuccess();
    } catch (cause) {
      setError(`${getErrorMessage(cause)} Check Media Cleanup before starting another run.`);
    } finally {
      setRunning(false);
    }
  };

  return (
    <Modal opened onClose={() => { if (!running) onClose(); }} title="Media cleanup" size="md" withCloseButton={!running}>
      <Stack>
        {error && <Alert color="red">{error}</Alert>}
        {result && <CleanupResult result={result} />}
        {!error && !result && !status && <Loader aria-label="Checking cleanup mode" />}
        {!error && !result && status && (
          <>
            <Alert color={dryRun ? 'blue' : 'red'} title={dryRun ? 'Dry run' : 'Live deletion'}>
              These actions apply across all virtual keys. Gallery filters do not limit their scope.
              {dryRun ? ' This run will leave files unchanged.' : ' Permanent deletions cannot be undone.'}
            </Alert>
            {operations.filter(item => !operation || item.type === operation).map(item => (
              <Stack gap="xs" key={item.type}>
                <Text fw={600}>{item.title}</Text>
                <Text size="sm">{item.scope}</Text>
                {!operation && (
                  <Button
                    variant="light"
                    aria-label={`Review ${item.title.toLowerCase()}`}
                    disabled={item.type === 'reconciliation' && status.testScopeActive}
                    onClick={() => setOperation(item.type)}
                  >
                    Review
                  </Button>
                )}
                {item.type === 'reconciliation' && status.testScopeActive && (
                  <Text size="sm">Reconciliation is unavailable while test groups are configured.</Text>
                )}
              </Stack>
            ))}
            {operation === 'prune' && (
              <>
                <NumberInput label="Days to keep" value={days} disabled={running} clampBehavior="none"
                  error={!validDays && 'Enter a whole number from 1 to 365.'}
                  onChange={value => {
                    setDays(value);
                    setPreview(null);
                    setPreviewFailed(false);
                    setConfirmation('');
                  }} />
                {status.isDryRunMode && (
                  <Checkbox label="Override dry run and delete matching media" checked={force} disabled={running}
                    onChange={event => {
                      setForce(event.currentTarget.checked);
                      setConfirmation('');
                    }} />
                )}
                {previewFailed && <Alert color="red">Could not load the prune preview.</Alert>}
                {validDays && !previewFailed && !preview && <Text>Calculating preview…</Text>}
                {preview && (
                  <Text size="sm">
                    {preview.fileCount.toLocaleString()} files ({formatters.fileSize(preview.sizeBytes)}) currently match.
                  </Text>
                )}
                {!dryRun && preview && (
                  <TextInput label={`Type ${preview.confirmationPhrase} to confirm`} value={confirmation} disabled={running}
                    onChange={event => setConfirmation(event.currentTarget.value)} />
                )}
              </>
            )}
            {selected && !dryRun && operation !== 'reconciliation' && (
              <Text size="sm">{status.isSoftDeleteEnabled
                ? 'Matching media will be marked for deletion during the recovery window.'
                : 'Matching files will be permanently deleted.'}</Text>
            )}
          </>
        )}
        <Group justify="flex-end">
          <Button variant="default" onClick={onClose} disabled={running}>{error || result ? 'Close' : 'Cancel'}</Button>
          {selected && !error && !result && (
            <Button color={dryRun ? 'blue' : 'red'} loading={running} disabled={!canSubmit} onClick={() => void submit()}>
              {dryRun ? 'Start dry run' : 'Confirm live deletion'}
            </Button>
          )}
        </Group>
      </Stack>
    </Modal>
  );
}
