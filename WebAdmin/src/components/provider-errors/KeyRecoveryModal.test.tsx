import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MantineProvider } from '@mantine/core';
import { withAdminClient } from '@/lib/client/adminClient';
import { KeyRecoveryModal } from './KeyRecoveryModal';

jest.mock('@/lib/client/adminClient', () => ({ withAdminClient: jest.fn() }));

async function setup() {
  const onRefresh = jest.fn().mockResolvedValue(true);
  const restored = new Set<number>();
  const getKeyErrors = jest.fn(async (id: number) => ({
    keyId: id, isDisabled: !restored.has(id),
    fatalError: restored.has(id) ? null : { errorType: id === 3 ? 'InvalidKey' : 'InsufficientBalance' },
    recentWarnings: [],
  }));
  const clearKeyErrors = jest.fn(async (keyId: number, body: { reenableKey: boolean }) => {
    restored.add(keyId);
    if (body.reenableKey && keyId === 1) restored.add(2);
    return { keyId, reenabled: body.reenableKey };
  });
  jest.mocked(withAdminClient).mockImplementation(callback => callback({
    providerErrors: { getKeyErrors, clearKeyErrors },
    providers: { listKeys: async () => [1, 2, 3, 4].map(id => ({ id, providerAccountGroup: id === 4 ? 0 : 8 })) },
  } as never));
  render(
    <MantineProvider env="test">
      <KeyRecoveryModal summary={{
        providerId: 9, providerName: 'Sample', disabledKeyIds: [1, 2, 3, 4], totalErrors: 4, fatalErrors: 4,
        warnings: 0, disabledKeyCount: 4, lastError: null, providerDisabledAt: null, providerDisableReason: null,
      }} onClose={jest.fn()} onRefresh={onRefresh} />
    </MantineProvider>
  );
  await screen.findByText(/Key #1 · Account group 8/);
  return { clearKeyErrors, getKeyErrors, onRefresh };
}

it('clears one key without re-enabling any keys by default', async () => {
  const { clearKeyErrors, onRefresh } = await setup();
  fireEvent.click(screen.getByRole('button', { name: 'Confirm clear only' }));
  expect(await screen.findByText('Key #1 — error state cleared')).toBeVisible();
  expect(clearKeyErrors).toHaveBeenCalledWith(1, expect.objectContaining({ reenableKey: false, confirmReenable: false }));
  expect(clearKeyErrors).toHaveBeenCalledTimes(1);
  expect(onRefresh).toHaveBeenCalledTimes(1);
});

it('previews only affected account members and verifies a shared recovery after one write', async () => {
  const { clearKeyErrors, onRefresh } = await setup();
  fireEvent.click(screen.getByLabelText('Also re-enable affected keys'));
  expect(screen.getByText(/Key #2 · Account group 8/)).toBeVisible();
  expect(screen.queryByText(/Key #3 · Account group 8/)).toBeNull();
  expect(screen.queryByText(/Key #4 · Ungrouped/)).toBeNull();
  expect(clearKeyErrors).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Confirm clear and re-enable' }));
  expect(await screen.findByText('Key #1 — cleared and re-enabled')).toBeVisible();
  expect(screen.getByText('Key #2 — cleared and re-enabled')).toBeVisible();
  expect(clearKeyErrors).toHaveBeenCalledWith(1, expect.objectContaining({ reenableKey: true, confirmReenable: true }));
  expect(clearKeyErrors).toHaveBeenCalledTimes(1);
  expect(onRefresh).toHaveBeenCalledTimes(1);
});

it('deduplicates account members in bulk and refreshes once even when another request fails', async () => {
  const { clearKeyErrors, onRefresh } = await setup();
  clearKeyErrors.mockRejectedValueOnce(new Error('timeout'));
  fireEvent.change(screen.getByLabelText('Disabled key'), { target: { value: 'all' } });
  fireEvent.click(screen.getByLabelText('Also re-enable affected keys'));
  fireEvent.click(screen.getByRole('button', { name: 'Confirm clear and re-enable' }));
  expect(await screen.findByText('Key #1 — outcome unconfirmed')).toBeVisible();
  expect(screen.getByText('Key #2 — outcome unconfirmed')).toBeVisible();
  expect(screen.getByText('Key #3 — cleared and re-enabled')).toBeVisible();
  expect(clearKeyErrors.mock.calls.map(([id]) => id)).toEqual([1, 3, 4]);
  await waitFor(() => expect(onRefresh).toHaveBeenCalledTimes(1));
});
