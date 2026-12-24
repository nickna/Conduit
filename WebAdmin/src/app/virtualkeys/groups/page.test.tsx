import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MantineProvider } from '@mantine/core';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import Groups from './page';

const mockParams = new URLSearchParams('groupId=1');
const groups = ['Alpha', 'Beta'].map((groupName, i) => ({
  id: i + 1, groupName, balance: 100 + i, lifetimeSpent: 0, lifetimeCreditsAdded: 100 + i,
  virtualKeyCount: 1, createdAt: '2026-01-01T00:00:00Z',
}));
const mockGroups = { listAll: jest.fn(), getKeys: jest.fn(), getTransactionHistory: jest.fn(), adjustBalance: jest.fn() };
jest.mock('next/navigation', () => ({ useSearchParams: () => mockParams }));
jest.mock('@/lib/client/adminClient', () => ({
  withAdminClient: (callback: (client: {virtualKeyGroups: typeof mockGroups}) => unknown) =>
    callback({ virtualKeyGroups: mockGroups }),
}));
jest.mock('@/lib/notifications', () => ({ notify: { success: jest.fn(), error: jest.fn() } }));
jest.mock('@/components/lazy/LazyModals', () => ({
  LazyViewVirtualKeyGroupModal: jest.requireActual<typeof import('@/components/virtualkeys/ViewVirtualKeyGroupModal')>('@/components/virtualkeys/ViewVirtualKeyGroupModal').ViewVirtualKeyGroupModal,
  LazyAddCreditsModal: jest.requireActual<typeof import('@/components/virtualkeys/AddCreditsModal')>('@/components/virtualkeys/AddCreditsModal').AddCreditsModal,
  LazyTransactionHistoryModal: jest.requireActual<typeof import('@/components/virtualkeys/TransactionHistoryModal')>(
    '@/components/virtualkeys/TransactionHistoryModal',
  ).TransactionHistoryModal,
  LazyCreateVirtualKeyGroupModal: () => null,
}));

async function openGroupMenu() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  mockGroups.listAll.mockResolvedValue(groups);
  mockGroups.getKeys.mockResolvedValue([{ id: 7, keyName: 'Alpha key', createdAt: groups[0].createdAt, isEnabled: true }]);
  render(<MantineProvider env="test"><QueryClientProvider client={client}><Groups /></QueryClientProvider></MantineProvider>);
  const details = await screen.findByRole('dialog', { name: 'Virtual Key Group Details' });
  expect(await within(details).findByText('Alpha key')).toBeInTheDocument();
  fireEvent.click(within(details).getByText('Close'));
  await waitFor(() => expect(details).not.toBeInTheDocument());
  fireEvent.click(within(screen.getByRole('row', { name: /Beta/ })).getByRole('button'));
  return client;
}

it('keeps the credit recipient and amount when the deep-linked list refreshes', async () => {
  const client = await openGroupMenu();
  fireEvent.click(await screen.findByRole('menuitem', { name: 'Add Credits' }));
  const credit = await screen.findByRole('dialog', { name: 'Add Credits' });
  const amount = within(credit).getByPlaceholderText('0.00');
  fireEvent.change(amount, { target: { value: '10.25' } });
  fireEvent.blur(amount);
  await act(async () => {
    client.setQueryData(['virtual-key-groups', 'all'], groups.map(g => ({ ...g, balance: g.balance + 1 })));
  });
  expect(await within(credit).findByText('$102.0000')).toBeInTheDocument();
  expect(within(credit).getByText('$112.2500')).toBeInTheDocument();
  expect(screen.queryByRole('dialog', { name: 'Virtual Key Group Details' })).not.toBeInTheDocument();
  expect(within(credit).getByText('Beta')).toBeInTheDocument();
  fireEvent.click(within(credit).getByRole('button', { name: 'Add Credits' }));
  await waitFor(() => expect(mockGroups.adjustBalance).toHaveBeenCalledWith(2, expect.objectContaining({ amount: 10.25 })));
  expect(mockGroups.adjustBalance).toHaveBeenCalledTimes(1);
});

it('shows a failed lookup instead of keys from the previous group', async () => {
  await openGroupMenu();
  mockGroups.getKeys.mockRejectedValueOnce(new Error('Forbidden'));
  fireEvent.click(await screen.findByRole('menuitem', { name: 'View Details' }));
  expect(await screen.findByText(/Unable to load this group/)).toBeInTheDocument();
  expect(screen.queryByText('Alpha key')).not.toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Retry' })).toBeEnabled();
});

it('ignores late history for a closed group and offers retry for the current group', async () => {
  let resolvePrevious!: (value: object) => void;
  const previous = new Promise<object>(resolve => { resolvePrevious = resolve; });
  mockGroups.getTransactionHistory.mockReturnValueOnce(previous).mockRejectedValueOnce(new Error('offline'));
  await openGroupMenu();
  fireEvent.click(await screen.findByRole('menuitem', { name: 'Transaction History' }));
  const history = await screen.findByRole('dialog', { name: 'Transaction History' });
  await waitFor(() => expect(mockGroups.getTransactionHistory).toHaveBeenCalledWith(
    2, { page: 1, pageSize: 50 }, expect.objectContaining({ signal: expect.any(AbortSignal) as AbortSignal }),
  ));
  fireEvent.keyDown(history, { key: 'Escape' });
  await waitFor(() => expect(history).not.toBeInTheDocument());
  fireEvent.click(within(screen.getByRole('row', { name: /Alpha/ })).getByRole('button'));
  fireEvent.click(await screen.findByRole('menuitem', { name: 'Transaction History' }));
  expect(await screen.findByText(/Unable to load this group’s transactions/)).toBeInTheDocument();
  await act(async () => resolvePrevious({
    data: [{ id: 42, description: 'Other group transaction', createdAt: groups[0].createdAt, amount: 1, balanceAfter: 100 }],
    pagination: { page: 1, totalItems: 1, totalPages: 1 },
  }));
  expect(screen.queryByText('Other group transaction')).toBeNull();
  expect(screen.getByRole('button', { name: 'Retry' })).toBeEnabled();
});
