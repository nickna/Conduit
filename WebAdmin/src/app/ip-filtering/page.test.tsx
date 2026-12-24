import { MantineProvider } from '@mantine/core';
import { ModalsProvider } from '@mantine/modals';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { withAdminClient } from '@/lib/client/adminClient';
import IpFilteringPage from './page';
import VirtualKeyIpFiltersPage from '../virtualkeys/[id]/ip-filters/page';

jest.mock('@/lib/client/adminClient', () => ({ withAdminClient: jest.fn() }));
jest.mock('next/navigation', () => ({ useParams: () => ({ id: '7' }) }));
jest.mock('@/lib/notifications', () => ({ notify: { success: jest.fn(), warning: jest.fn(), error: jest.fn() } }));

const settings = {
  isEnabled: false, defaultAllow: false, bypassForAdminUi: true, excludedEndpoints: ['/live'],
  filterMode: 'restrictive', whitelistFilters: [], blacklistFilters: [],
};
const rule = {
  id: 1, name: 'Office', ipAddressOrCidr: '192.0.2.1', filterType: 'whitelist',
  isEnabled: true, updatedAt: '2026-01-20T00:00:00Z', createdAt: '2026-01-20T00:00:00Z',
};

function setup(getSettings = jest.fn().mockResolvedValue(settings), rules = [rule]) {
  const updateSettings = jest.fn().mockResolvedValue(undefined);
  const checkIp = jest.fn().mockRejectedValue(new Error('unavailable'));
  jest.mocked(withAdminClient).mockImplementation(callback => callback({
    ipFilters: { getSettings, checkIp, updateSettings, list: async () => rules },
  } as never));
  render(<MantineProvider env="test"><ModalsProvider><IpFilteringPage /></ModalsProvider></MantineProvider>);
  return { updateSettings, getSettings, checkIp };
}

it('shows saved disabled enforcement even with allow rules and confirms the complete replacement', async () => {
  const { updateSettings, getSettings } = setup();
  expect(await screen.findByText(/IP filtering is disabled/)).toBeVisible();
  fireEvent.click(screen.getByLabelText('Enable IP filtering'));
  fireEvent.click(screen.getByRole('button', { name: 'Save IP policy' }));
  expect(updateSettings).not.toHaveBeenCalled();
  getSettings.mockResolvedValueOnce(settings).mockResolvedValue({ ...settings, isEnabled: true });
  fireEvent.click(await screen.findByRole('button', { name: 'Apply IP policy' }));
  await waitFor(() => expect(updateSettings).toHaveBeenCalledWith({ ...settings, isEnabled: true }));
  expect(await screen.findByText(/Only IPs matching/)).toBeVisible();
});

it('displays default deny when enabled without allow rules', async () => {
  setup(jest.fn().mockResolvedValue({ ...settings, isEnabled: true }), []);
  expect(await screen.findByText(/denies every request/)).toBeVisible();
});

it('leaves a concurrently changed default decision intact', async () => {
  const { getSettings, updateSettings } = setup();
  fireEvent.click(await screen.findByLabelText('Enable IP filtering'));
  fireEvent.click(screen.getByRole('button', { name: 'Save IP policy' }));
  getSettings.mockResolvedValue({ ...settings, defaultAllow: true });
  fireEvent.click(await screen.findByRole('button', { name: 'Apply IP policy' }));
  await waitFor(() => expect(getSettings).toHaveBeenCalledTimes(3));
  expect(updateSettings).not.toHaveBeenCalled();
});

it('warns when per-key rules are inactive and avoids empty rules after a read failure', async () => {
  const listByVirtualKey = jest.fn().mockResolvedValueOnce([rule]).mockRejectedValue(new Error('offline'));
  jest.mocked(withAdminClient).mockImplementation(callback => callback({
    ipFilters: { getSettings: async () => settings, listByVirtualKey },
  } as never));
  const { unmount } = render(<MantineProvider env="test"><VirtualKeyIpFiltersPage /></MantineProvider>);
  expect(await screen.findByText(/Per-key rules are inactive/)).toBeVisible();
  expect(screen.getByRole('link', { name: 'Review the global policy' })).toHaveAttribute('href', '/ip-filtering');
  expect(listByVirtualKey).toHaveBeenCalledWith(7);
  unmount();
  render(<MantineProvider env="test"><VirtualKeyIpFiltersPage /></MantineProvider>);
  expect(await screen.findByText('IP policy unavailable')).toBeVisible();
  expect(screen.queryByText('No per-key IP filters configured.')).toBeNull();
});

it('shows unavailable policy and blocks changes if settings cannot be loaded', async () => {
  setup(jest.fn().mockRejectedValue(new Error('unavailable')));
  expect(await screen.findByText('IP policy unavailable')).toBeVisible();
  expect(screen.queryByRole('button', { name: 'Save IP policy' })).toBeNull();
  expect(screen.queryByRole('button', { name: 'Add Rule' })).toBeNull();
});

it('does not label an unavailable IP test as allowed or blocked', async () => {
  setup();
  fireEvent.click(await screen.findByRole('button', { name: 'Test IP' }));
  fireEvent.change(await screen.findByPlaceholderText('e.g., 192.168.1.100'), { target: { value: '192.0.2.2' } });
  fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Test IP' }));
  expect(await screen.findByText(/IP check unavailable/)).toBeVisible();
  expect(screen.queryByText(/^(ALLOWED|BLOCKED)$/)).toBeNull();
});
