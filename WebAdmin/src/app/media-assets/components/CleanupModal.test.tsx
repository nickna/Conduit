import { MantineProvider } from '@mantine/core';
import { fireEvent, render, screen } from '@testing-library/react';
import { withAdminClient } from '@/lib/client/adminClient';
import CleanupModal from './CleanupModal';

jest.mock('@/lib/client/adminClient', () => ({ withAdminClient: jest.fn() }));

function setup(isDryRunMode?: boolean) {
  const cleanupMedia = jest.fn();
  const onSuccess = jest.fn();
  const getCleanupServiceStatus = jest.fn();
  if (isDryRunMode === undefined) getCleanupServiceStatus.mockRejectedValue(new Error('offline'));
  else getCleanupServiceStatus.mockResolvedValue({ isDryRunMode });
  const previewPruneMedia = jest.fn().mockResolvedValue({ fileCount: 3, sizeBytes: 15, confirmationPhrase: 'DELETE 3' });
  jest.mocked(withAdminClient).mockImplementation(callback => callback({
    media: { cleanupMedia, previewPruneMedia, getCleanupServiceStatus },
  } as never));
  render(<MantineProvider env="test"><CleanupModal opened onSuccess={onSuccess} onClose={jest.fn()} /></MantineProvider>);
  return { cleanupMedia, onSuccess };
}

it('blocks every operation if the cleanup mode is unavailable', async () => {
  const { cleanupMedia } = setup();
  expect(await screen.findByText(/Unable to verify cleanup mode/)).toBeVisible();
  expect(screen.queryByRole('button', { name: /Review|Confirm|Start/ })).toBeNull();
  expect(cleanupMedia).not.toHaveBeenCalled();
});

it('requires confirmation for storage-wide deletion and reports partial failure', async () => {
  const { cleanupMedia, onSuccess } = setup(false);
  cleanupMedia.mockResolvedValue({ deletedCount: 3, tombstonedCount: 0, failedCount: 2, isDryRun: false });
  fireEvent.click(await screen.findByRole('button', { name: 'Review reconcile storage' }));
  expect(cleanupMedia).not.toHaveBeenCalled();
  expect(screen.getByText(/permanently deletes/)).toBeVisible();
  fireEvent.click(screen.getByRole('button', { name: 'Confirm live deletion' }));
  expect(await screen.findByText('2 failed')).toBeVisible();
  expect(screen.getByText('3 permanently deleted')).toBeVisible();
  expect(cleanupMedia).toHaveBeenCalledWith({ type: 'reconciliation', force: false, expectedDryRun: false });
  expect(onSuccess).toHaveBeenCalledTimes(1);
});

it('sends the expected mode and reports dry-run counts for expired media', async () => {
  const { cleanupMedia } = setup(true);
  cleanupMedia.mockResolvedValue({ wouldDeleteCount: 4, wouldTombstoneCount: 5, failedCount: 0, isDryRun: true });
  fireEvent.click(await screen.findByRole('button', { name: 'Review clean expired media' }));
  fireEvent.click(screen.getByRole('button', { name: 'Start dry run' }));
  expect(await screen.findByText('4 would be permanently deleted')).toBeVisible();
  expect(screen.getByText('5 would be marked for deletion')).toBeVisible();
  expect(cleanupMedia).toHaveBeenCalledWith({ type: 'expired', force: false, expectedDryRun: true });
});

it('requires the preview phrase for a forced prune and never retries a failed submission', async () => {
  const { cleanupMedia } = setup(true);
  cleanupMedia.mockRejectedValueOnce(new Error('Cleanup mode has changed'));
  fireEvent.click(await screen.findByRole('button', { name: 'Review prune old media' }));
  fireEvent.click(screen.getByLabelText('Override dry run and delete matching media'));
  const input = await screen.findByLabelText('Type DELETE 3 to confirm');
  const submit = screen.getByRole('button', { name: 'Confirm live deletion' });
  expect(submit).toBeDisabled();
  fireEvent.change(input, { target: { value: 'DELETE 3' } });
  fireEvent.click(submit);
  expect(await screen.findByText(/Check Media Cleanup/)).toBeVisible();
  expect(cleanupMedia).toHaveBeenCalledTimes(1);
  expect(cleanupMedia).toHaveBeenCalledWith({ type: 'prune', force: true, daysToKeep: 90, expectedDryRun: false });
});
